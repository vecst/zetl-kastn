using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ZETL.Contracts;

using Xunit;
using Xunit.Abstractions;

namespace ZETL.Tests;

// Opt-in: what Kastn's reads cost over a real pipe, full against delta, on
// large-text, many-bucket, long-slip, and picture-heavy projects (the delta
// IPC handoff's measurement item). Run alone to keep timing noise down:
//   ZETL_DELTA_PROBE=1 dotnet test --filter DeltaIpcProbe --logger "console;verbosity=detailed"
public class DeltaIpcProbe(ITestOutputHelper output)
{
    private const int Rounds = 7;

    [DeltaProbeFact]
    public async Task MeasureFullAndDeltaReads()
    {
        output.WriteLine($"{System.Runtime.InteropServices.RuntimeInformation.OSDescription}, {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        output.WriteLine("| Project | Read | Median ms | Payload KiB | Allocated KiB |");
        output.WriteLine("| --- | --- | ---: | ---: | ---: |");
        await MeasureAsync("20,000 slips, 10 buckets", (store, project) =>
        {
            var buckets = Enumerable.Range(0, 9).Select(i => store.AddBucket(project, $"Bucket {i}", setActive: false)).Prepend(project.Buckets[0]).ToList();
            foreach (var (bucket, index) in buckets.Select((bucket, index) => (bucket, index)))
            {
                store.AddSlips(bucket, Enumerable.Range(0, 2000).Select(i => $"note {index}-{i}\nsecond line of note {i}\nthird line with some more text {i}"), "probe");
            }
        });
        await MeasureAsync("3,000 slips, 1,000 buckets", (store, project) =>
        {
            var buckets = Enumerable.Range(0, 999).Select(i => store.AddBucket(project, $"Bucket {i}", setActive: false)).Prepend(project.Buckets[0]).ToList();
            foreach (var (bucket, index) in buckets.Select((bucket, index) => (bucket, index)))
            {
                store.AddSlips(bucket, Enumerable.Range(0, 3).Select(i => $"note {index}-{i}\nsecond line"), "probe");
            }
        });
        await MeasureAsync("2,000 slips of 8 KiB", (store, project) =>
            store.AddSlips(project.Buckets[0], Enumerable.Range(0, 2000).Select(i => $"note {i}: " + new string('x', 8 * 1024)), "probe"));
        await MeasureAsync("400 pictures + 1,000 text slips", (store, project) =>
        {
            store.AddSlips(project.Buckets[0], Enumerable.Range(0, 1000).Select(i => $"note {i}\nsecond line"), "probe");
            for (var i = 0; i < 400; i++)
            {
                var bytes = new byte[16 * 1024];
                new Random(i).NextBytes(bytes);
                store.AddImageSlip(project, project.Buckets[0], new(bytes, 64, 64), "probe");
            }
        });
    }

    private async Task MeasureAsync(string label, Action<ZetlStateStore, ZetlProject> fill)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ZetlDeltaProbe", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var store = new ZetlStateStore(Path.Combine(directory, "state.json"), "delta-probe");
            var project = store.CreateProject("Probe", ["Inbox"], "Inbox");
            fill(store, project);
            var pipeName = $"zetl-delta-probe-{Guid.NewGuid():N}";
            var service = new ZetlProjectService(store);
            using var server = new ZetlIpcServer(service, pipeName);
            server.Start();
            await using var client = new ZetlIpcClient("delta-probe", pipeName);
            await client.ConnectAsync(TimeSpan.FromSeconds(10));

            ZetlProjectChanges Changes(ZetlResponseEnvelope response) =>
                response.Payload!.Value.Deserialize<ZetlProjectChanges>(ZetlProtocolJson.Options)!;
            Task<ZetlResponseEnvelope> Read(ZetlProjectCursor? cursor) => client.ExecuteAsync(ZetlCommandEnvelope.Create(
                Guid.NewGuid().ToString("N"), ZetlCommandKind.GetProjectChanges, new GetProjectChangesCommand { Cursor = cursor }, project.Id));

            await TimeAsync(label, "full GetProject", () => client.ExecuteAsync(new ZetlCommandEnvelope
            {
                CommandId = Guid.NewGuid().ToString("N"),
                Kind = ZetlCommandKind.GetProject,
                ProjectId = project.Id
            }));
            var bootstrap = Changes(await TimeAsync(label, "delta bootstrap", () => Read(null)));
            var idle = Changes(await TimeAsync(label, "idle delta", () => Read(bootstrap.Cursor)));

            // One edit per round: the durable write, then the read from the
            // cursor before it, then Kastn's reduce, each timed on its own.
            var slip = project.Buckets.SelectMany(bucket => bucket.Slips).First(item => item.Image is null);
            var cursor = idle.Cursor;
            var snapshot = bootstrap.Snapshot!;
            var writeTimes = new List<double>();
            var readTimes = new List<double>();
            var reduceTimes = new List<double>();
            var deltaPayload = 0;
            for (var round = 0; round <= Rounds; round++)
            {
                var watch = Stopwatch.StartNew();
                store.UpdateSlip(slip, $"edited {Guid.NewGuid():N}");
                var write = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                var response = await Read(cursor);
                var read = watch.Elapsed.TotalMilliseconds;
                var changes = Changes(response);
                watch.Restart();
                snapshot = ZetlProjectChangesReducer.Apply(snapshot, cursor, changes);
                var reduce = watch.Elapsed.TotalMilliseconds;
                cursor = changes.Cursor;
                deltaPayload = Encoding.UTF8.GetByteCount(response.Payload!.Value.GetRawText());
                if (round == 0) continue; // warm-up
                writeTimes.Add(write);
                readTimes.Add(read);
                reduceTimes.Add(reduce);
            }

            output.WriteLine($"| {label} | one-slip edit, durable write | {Median(writeTimes):F1} | | |");
            output.WriteLine($"| {label} | one-edit delta read | {Median(readTimes):F1} | {deltaPayload / 1024d:F1} | |");
            output.WriteLine($"| {label} | Kastn reduce of one edit | {Median(reduceTimes):F1} | | |");

            // A restarted Zetl answers an old cursor with a reset carrying the snapshot.
            var restarted = new ZetlProjectService(store);
            var restartPipe = $"zetl-delta-probe-{Guid.NewGuid():N}";
            using var restartServer = new ZetlIpcServer(restarted, restartPipe);
            restartServer.Start();
            await using var restartClient = new ZetlIpcClient("delta-probe-restart", restartPipe);
            await restartClient.ConnectAsync(TimeSpan.FromSeconds(10));
            var reset = await TimeAsync(label, "reset after restart", () => restartClient.ExecuteAsync(ZetlCommandEnvelope.Create(
                Guid.NewGuid().ToString("N"), ZetlCommandKind.GetProjectChanges, new GetProjectChangesCommand { Cursor = cursor }, project.Id)));
            Assert.NotNull(Changes(reset).Snapshot);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private async Task<ZetlResponseEnvelope> TimeAsync(string project, string read, Func<Task<ZetlResponseEnvelope>> action)
    {
        await action(); // warm-up
        var times = new List<double>();
        var allocations = new List<long>();
        ZetlResponseEnvelope? last = null;
        for (var i = 0; i < Rounds; i++)
        {
            var allocated = GC.GetTotalAllocatedBytes(precise: true);
            var watch = Stopwatch.StartNew();
            last = await action();
            times.Add(watch.Elapsed.TotalMilliseconds);
            allocations.Add(GC.GetTotalAllocatedBytes(precise: true) - allocated);
        }

        Assert.Equal(ZetlResponseStatus.Success, last!.Status);
        var payload = last.Payload is { } element ? Encoding.UTF8.GetByteCount(element.GetRawText()) : 0;
        output.WriteLine($"| {project} | {read} | {Median(times):F1} | {payload / 1024d:F1} | {allocations.Order().ElementAt(allocations.Count / 2) / 1024d:F0} |");
        return last;
    }

    private static double Median(List<double> values) => values.Order().ElementAt(values.Count / 2);
}

public sealed class DeltaProbeFactAttribute : FactAttribute
{
    public DeltaProbeFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("ZETL_DELTA_PROBE") != "1")
            Skip = "Delta IPC measurement — set ZETL_DELTA_PROBE=1 to run manually.";
    }
}
