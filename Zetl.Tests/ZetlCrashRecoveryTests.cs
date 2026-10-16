using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using ZETL.Contracts;

using Xunit;
using Xunit.Abstractions;

namespace ZETL.Tests;

/// <summary>
/// Kills a real Zetl process (the headless IPC host over the real store) at
/// random moments while a client mutates projects, buckets, and slips, then
/// restarts it on the same data and checks that nothing acknowledged was lost:
/// every project reads back exactly as it was after the last acknowledged
/// mutation, or with the one in-flight mutation applied on top.
///
/// A few rounds run with the suite. For a long soak:
/// <c>ZETL_CRASH_ROUNDS=500 ZETL_CRASH_SEED=7 dotnet test --filter ZetlCrashRecoveryTests</c>.
/// </summary>
[Collection(RealTimeCollection.Name)]
public sealed class ZetlCrashRecoveryTests(ITestOutputHelper output)
{
    [Fact] public async Task AcknowledgedMutationsSurviveKillsMidWrite()
    {
        var rounds = int.TryParse(Environment.GetEnvironmentVariable("ZETL_CRASH_ROUNDS"), out var r) ? r : 6;
        var seed = int.TryParse(Environment.GetEnvironmentVariable("ZETL_CRASH_SEED"), out var s) ? s : Environment.TickCount;
        var directory = Path.Combine(Path.GetTempPath(), "ZetlCrashRecoveryTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var probe = new CrashProbe(directory, seed);
        try
        {
            await probe.RunAsync(rounds);
        }
        catch (Exception ex)
        {
            throw new Exception($"Crash recovery failed (seed {seed}, data kept at {directory}). {probe.Summary}", ex);
        }

        output.WriteLine($"Seed {seed}, {rounds} kills: {probe.Summary}");
        TryDelete(directory);
    }

    /// <summary>
    /// Runs a real Zetl host on a small filesystem until saves fail for lack of
    /// space: failed commands must come back as failures with the host still
    /// serving, a restart must show exactly what was acknowledged, and saving
    /// must work again once space is freed. Needs its own small filesystem; on
    /// Linux without root:
    /// <c>unshare -rm sh -c 'mount -t tmpfs -o size=2m tmpfs /tmp/zetl-full &amp;&amp; ZETL_FULL_DISK_DIR=/tmp/zetl-full dotnet test --filter DiskFull'</c>.
    /// </summary>
    [Fact] public async Task DiskFullFailsCleanlyAndKeepsWhatWasAcknowledged()
    {
        var root = Environment.GetEnvironmentVariable("ZETL_FULL_DISK_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            output.WriteLine("Skipped: set ZETL_FULL_DISK_DIR to a small, dedicated filesystem.");
            return;
        }

        var directory = Path.Combine(root, "data");
        var filler = Path.Combine(root, "filler");
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(filler);
        var acknowledged = new List<string>();
        var failures = new Dictionary<ZetlResponseStatus, int>();
        string projectId;
        string bucketId;

        await using (var host = await Host.StartAsync(directory))
        await using (var client = new ZetlIpcClient("disk-full", host.PipeName))
        {
            await client.ConnectAsync(TimeSpan.FromSeconds(10));
            var project = (await ReadProjectsAsync(client)).Single();
            projectId = project.Id;
            bucketId = project.Buckets[0].Id;

            // Fill the rest of the filesystem in small pieces that can be freed one by one.
            var chunk = new byte[16 * 1024];
            for (var i = 0; ; i++)
            {
                try
                {
                    await File.WriteAllBytesAsync(Path.Combine(filler, $"{i:D5}"), chunk);
                }
                catch (IOException)
                {
                    File.Delete(Path.Combine(filler, $"{i:D5}"));
                    break;
                }
            }

            // Leave a little room, then keep saving until saves fail repeatedly.
            foreach (var file in Directory.EnumerateFiles(filler).Take(8).ToList())
            {
                File.Delete(file);
            }

            var consecutiveFailures = 0;
            for (var i = 0; consecutiveFailures < 25 && i < 5_000; i++)
            {
                var text = $"full-disk slip {i} {new string('y', 1500)}";
                var response = await client.ExecuteAsync(ZetlCommandEnvelope.Create(
                    $"full-{i}", ZetlCommandKind.AddSlip,
                    new AddSlipCommand { BucketId = bucketId, Text = text, Source = "copy" }, projectId));
                if (response.Status == ZetlResponseStatus.Success)
                {
                    acknowledged.Add(text);
                    consecutiveFailures = 0;
                }
                else
                {
                    failures[response.Status] = failures.GetValueOrDefault(response.Status) + 1;
                    consecutiveFailures++;
                }
            }

            Assert.True(failures.Count > 0, "The filesystem never filled; use a smaller one.");
            Assert.True(acknowledged.Count > 0, "Nothing was saved before the disk filled; leave more room.");

            // Still serving, and what it serves matches what it acknowledged.
            var live = (await ReadProjectsAsync(client)).Single();
            Assert.Equal(acknowledged, live.Slips.Select(slip => slip.Text).Where(text => text.StartsWith("full-disk", StringComparison.Ordinal)).ToList());
            host.Stop();
        }

        // A restart, still full, reads back exactly the acknowledged slips.
        await using (var host = await Host.StartAsync(directory))
        await using (var client = new ZetlIpcClient("disk-full-restart", host.PipeName))
        {
            await client.ConnectAsync(TimeSpan.FromSeconds(10));
            var reloaded = (await ReadProjectsAsync(client)).Single();
            Assert.Equal(acknowledged, reloaded.Slips.Select(slip => slip.Text).Where(text => text.StartsWith("full-disk", StringComparison.Ordinal)).ToList());

            // Free space, and saving works again on the same running host.
            Directory.Delete(filler, recursive: true);
            var after = await client.ExecuteAsync(ZetlCommandEnvelope.Create(
                "after-space", ZetlCommandKind.AddSlip,
                new AddSlipCommand { BucketId = bucketId, Text = "after space was freed", Source = "copy" }, projectId));
            Assert.Equal(ZetlResponseStatus.Success, after.Status);
            host.Stop();
        }

        var leftovers = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || path.Contains(".corrupt-", StringComparison.Ordinal))
            .ToList();
        output.WriteLine($"{acknowledged.Count} slips saved before the disk filled; refused: "
            + string.Join(", ", failures.Select(pair => $"{pair.Value} {pair.Key}")) + $"; leftover temp/corrupt files: {leftovers.Count}.");
        Assert.DoesNotContain(leftovers, path => path.Contains(".corrupt-", StringComparison.Ordinal));
        TryDelete(directory);
    }

    private static async Task<List<ZetlProjectSnapshot>> ReadProjectsAsync(ZetlIpcClient client)
    {
        var list = await client.ExecuteAsync(new ZetlCommandEnvelope { CommandId = $"list-{Guid.NewGuid():N}", Kind = ZetlCommandKind.ListProjects });
        var result = new List<ZetlProjectSnapshot>();
        foreach (var summary in list.Payload?.Deserialize<List<ZetlProjectSummary>>(ZetlProtocolJson.Options) ?? [])
        {
            var response = await client.ExecuteAsync(new ZetlCommandEnvelope { CommandId = $"get-{Guid.NewGuid():N}", Kind = ZetlCommandKind.GetProject, ProjectId = summary.Id });
            result.Add(response.Payload!.Value.Deserialize<ZetlProjectSnapshot>(ZetlProtocolJson.Options)!);
        }

        return result;
    }

    private static void TryDelete(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>One mutation, and what it may change if it was in flight at the kill.</summary>
    private sealed record Operation(
        string Description,
        ZetlCommandEnvelope Command,
        string? ProjectId,
        IReadOnlySet<string> TouchedIds,
        Func<ProjectState?, bool>? AppliedCheck,
        string? CreatesProjectNamed = null);

    /// <summary>The durable facts compared after a restart (no timestamps).</summary>
    private sealed record ProjectState(
        string Id,
        string Name,
        long ChangeSequence,
        long MetadataRevision,
        IReadOnlyDictionary<string, string> Buckets,
        IReadOnlyDictionary<string, string> Slips,
        IReadOnlyDictionary<string, long> Revisions)
    {
        public long RevisionOf(string id) => Revisions[id];

        public string Describe(string id) =>
            Buckets.TryGetValue(id, out var bucket) ? bucket
            : Slips.TryGetValue(id, out var slip) ? slip
            : "(absent)";
    }

    private sealed class CrashProbe(string directory, int seed)
    {
        private const int MaxSlipsPerProject = 40;
        private const int MaxProjects = 4;
        private readonly Random random = new(seed);
        private readonly StringBuilder log = new();
        private Dictionary<string, ProjectState> expected = [];
        private Operation? inFlight;
        private long? acknowledgedSequence;
        private int counter;
        private int acknowledged;
        private int killsMidMutation;
        private int inFlightApplied;
        private string? followedProject;
        private ZetlProjectSnapshot? followedSnapshot;
        private ZetlProjectCursor? followedCursor;
        private int followerReads;

        public string Summary =>
            $"{acknowledged} acknowledged mutations, {killsMidMutation} kills mid-mutation "
            + $"({inFlightApplied} of those had already landed), {followerReads} delta follower checks. Last steps:\n{Tail()}";

        public async Task RunAsync(int rounds)
        {
            for (var round = 0; round < rounds; round++)
            {
                await using var host = await Host.StartAsync(directory);
                await using var client = new ZetlIpcClient($"crash-probe-{round}", host.PipeName);
                await client.ConnectAsync(TimeSpan.FromSeconds(10));
                await using var follower = new ZetlIpcClient($"crash-follower-{round}", host.PipeName);
                await follower.ConnectAsync(TimeSpan.FromSeconds(10));

                var actual = await ReadAllAsync(client);
                if (round > 0)
                {
                    Verify(actual);
                }

                expected = actual;
                inFlight = null;
                acknowledgedSequence = null;
                await FollowAsync(follower, firstReadAfterRestart: true);

                // Mutate until the kill lands, at a random point after the
                // first few commands (so writes are in progress, not idle).
                var killAfter = TimeSpan.FromMilliseconds(random.Next(15, 900));
                var started = Stopwatch.StartNew();
                using var killer = new CancellationTokenSource();
                var killTask = Task.Run(async () =>
                {
                    await Task.Delay(killAfter, killer.Token);
                    host.Kill();
                }, killer.Token);

                try
                {
                    while (started.Elapsed < TimeSpan.FromSeconds(20))
                    {
                        await StepAsync(client);
                        if (inFlight is null && random.Next(4) == 0)
                        {
                            await FollowAsync(follower, firstReadAfterRestart: false);
                        }
                    }

                    throw new InvalidOperationException("The kill never landed.");
                }
                catch (Exception ex) when (host.Killed && ex is not InvalidOperationException { Message: "The kill never landed." })
                {
                    if (inFlight is not null)
                    {
                        killsMidMutation++;
                    }

                    Note($"round {round}: killed after {started.ElapsedMilliseconds} ms"
                        + (inFlight is null ? "" : $" during '{inFlight.Description}'"));
                }

                await killTask.ContinueWith(_ => { });
            }

            // One last restart verifies the final kill.
            await using (var host = await Host.StartAsync(directory))
            await using (var client = new ZetlIpcClient("crash-probe-final", host.PipeName))
            {
                await client.ConnectAsync(TimeSpan.FromSeconds(10));
                Verify(await ReadAllAsync(client));
                host.Stop();
            }

            var quarantined = Directory.EnumerateFiles(directory, "*.corrupt-*", SearchOption.AllDirectories).ToList();
            Assert.True(quarantined.Count == 0, $"Startup quarantined damaged files: {string.Join(", ", quarantined)}");
        }

        private async Task StepAsync(ZetlIpcClient client)
        {
            var operation = NextOperation();
            inFlight = operation;
            acknowledgedSequence = null;
            var response = await client.ExecuteAsync(operation.Command);
            if (response.Status != ZetlResponseStatus.Success)
            {
                // A rejected command changes nothing; it is not in flight any more.
                Note($"rejected {response.Status}: {operation.Description} {response.Error?.Message}");
                inFlight = null;
                return;
            }

            // Acknowledged: from here on, losing it is a failure. Until the
            // read below lands, it stays "in flight" but must have applied.
            acknowledged++;
            acknowledgedSequence = response.ProjectChangeSequence ?? -1;
            Note($"ok: {operation.Description}");
            expected = await ReadAllAsync(client);
            inFlight = null;
            acknowledgedSequence = null;
        }

        private void Verify(Dictionary<string, ProjectState> actual)
        {
            var mustHaveApplied = acknowledgedSequence is not null;
            var touchedProject = inFlight?.ProjectId;
            var applied = false;

            foreach (var id in expected.Keys.Union(actual.Keys))
            {
                expected.TryGetValue(id, out var before);
                actual.TryGetValue(id, out var after);
                if (Same(before, after))
                {
                    continue;
                }

                if (before is null && after is not null && inFlight?.CreatesProjectNamed == after.Name)
                {
                    applied = true;
                    continue;
                }

                if (inFlight is null || (id != touchedProject && !inFlight.TouchedIds.Contains(id)))
                {
                    Fail($"project {id} changed with no mutation in flight", before, after);
                }

                if (before is not null && after is not null)
                {
                    // Only the in-flight command's own entities may differ, and
                    // the sequence only moves forward (a command can write more
                    // than once: the first delete also creates Deleted).
                    if (after.ChangeSequence <= before.ChangeSequence)
                    {
                        Fail($"project {id} changed but its sequence went {before.ChangeSequence} -> {after.ChangeSequence}", before, after);
                    }

                    if (mustHaveApplied && id == touchedProject && after.ChangeSequence < acknowledgedSequence)
                    {
                        Fail($"project {id} is at sequence {after.ChangeSequence}, before the acknowledged {acknowledgedSequence}", before, after);
                    }

                    foreach (var entity in before.Buckets.Keys.Union(after.Buckets.Keys)
                                 .Concat(before.Slips.Keys.Union(after.Slips.Keys)))
                    {
                        var isNew = !before.Buckets.ContainsKey(entity) && !before.Slips.ContainsKey(entity);
                        if (before.Describe(entity) != after.Describe(entity)
                            && !inFlight.TouchedIds.Contains(entity) && !isNew)
                        {
                            Fail($"entity {entity} changed outside '{inFlight.Description}': "
                                + $"{before.Describe(entity)} -> {after.Describe(entity)}", before, after);
                        }
                    }
                }

                applied = true;
            }

            if (inFlight?.AppliedCheck is { } check && touchedProject is not null)
            {
                // The command's own check decides whether it landed. Anything
                // else that changed was already limited above to its target
                // and to new entities (such as Deleted, made by a first delete).
                actual.TryGetValue(touchedProject, out var project);
                var before = expected.GetValueOrDefault(touchedProject);
                applied = check(project);
                if (!applied && before is not null && project is not null
                    && inFlight.TouchedIds.Any(entity => before.Describe(entity) != project.Describe(entity)))
                {
                    Fail($"'{inFlight.Description}' changed its target but not as asked", before, project);
                }
            }

            if (mustHaveApplied && !applied)
            {
                Fail($"acknowledged '{inFlight!.Description}' (sequence {acknowledgedSequence}) was lost",
                    touchedProject is null ? null : expected.GetValueOrDefault(touchedProject),
                    touchedProject is null ? null : actual.GetValueOrDefault(touchedProject));
            }

            if (applied)
            {
                inFlightApplied++;
            }
        }

        private static bool Same(ProjectState? a, ProjectState? b) =>
            a is null || b is null
                ? a is null && b is null
                : a.Name == b.Name
                  && a.ChangeSequence == b.ChangeSequence
                  && a.MetadataRevision == b.MetadataRevision
                  && a.Buckets.Count == b.Buckets.Count
                  && a.Slips.Count == b.Slips.Count
                  && a.Buckets.All(pair => b.Buckets.TryGetValue(pair.Key, out var value) && value == pair.Value)
                  && a.Slips.All(pair => b.Slips.TryGetValue(pair.Key, out var value) && value == pair.Value);

        [DoesNotReturn]
        private static void Fail(string message, ProjectState? before, ProjectState? after)
        {
            throw new Xunit.Sdk.XunitException(
                $"{message}\n  expected: {Show(before)}\n  actual:   {Show(after)}");
        }

        private static string Show(ProjectState? state) =>
            state is null
                ? "(none)"
                : $"'{state.Name}' seq {state.ChangeSequence} meta {state.MetadataRevision}, "
                  + $"{state.Buckets.Count} buckets, {state.Slips.Count} slips";

        private Operation NextOperation()
        {
            var id = $"c{++counter}";
            var projects = expected.Values.OrderBy(project => project.Id, StringComparer.Ordinal).ToList();
            var project = projects[random.Next(projects.Count)];
            var buckets = project.Buckets.Keys.Order(StringComparer.Ordinal).ToList();
            var liveSlips = project.Slips
                .Where(pair => !pair.Value.Contains("|deleted|", StringComparison.Ordinal))
                .Select(pair => pair.Key)
                .Order(StringComparer.Ordinal)
                .ToList();
            var text = $"text {id} {new string('x', random.Next(0, 400))}".Trim();
            var roll = random.Next(100);

            if (roll < 4 && projects.Count < MaxProjects)
            {
                var name = $"Project {id}";
                return new Operation($"create project {name}", ZetlCommandEnvelope.Create(id, ZetlCommandKind.CreateProject,
                        new CreateProjectCommand { Name = name, Buckets = [new CreateBucketDefinition { Name = "Inbox" }] }),
                    null, new HashSet<string>(), null, CreatesProjectNamed: name);
            }

            if (roll < 7 && projects.Count > 1)
            {
                return new Operation($"delete project {project.Id}", ZetlCommandEnvelope.Create(id, ZetlCommandKind.DeleteProject,
                        new DeleteProjectCommand(), project.Id),
                    project.Id, new HashSet<string> { project.Id }, after => after is null);
            }

            if (roll < 11)
            {
                var name = $"Renamed {id}";
                return new Operation($"rename project {project.Id} to {name}", ZetlCommandEnvelope.Create(id, ZetlCommandKind.RenameProject,
                        new RenameProjectCommand { Name = name }, project.Id),
                    project.Id, new HashSet<string> { project.Id }, after => after?.Name == name);
            }

            if (roll < 17 || buckets.Count == 0)
            {
                var name = $"Bucket {id}";
                string? parent = buckets.Count > 0 && random.Next(3) == 0 ? buckets[random.Next(buckets.Count)] : null;
                return new Operation($"add bucket {name}", ZetlCommandEnvelope.Create(id, ZetlCommandKind.AddBucket,
                        new AddBucketCommand { Name = name, ParentBucketId = parent }, project.Id),
                    project.Id, new HashSet<string>(),
                    after => after?.Buckets.Values.Any(bucket => bucket.StartsWith(name + "|", StringComparison.Ordinal)) == true);
            }

            // Scratch and Deleted keep their names by design.
            var renamable = buckets
                .Where(bucket => !project.Buckets[bucket].StartsWith("Scratch|", StringComparison.OrdinalIgnoreCase)
                    && !project.Buckets[bucket].StartsWith("Deleted|", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (roll < 21 && renamable.Count > 0)
            {
                var bucket = renamable[random.Next(renamable.Count)];
                var parent = project.Buckets[bucket].Split('|')[1];
                var name = $"Bucket {id}";
                return new Operation($"rename bucket {bucket} to {name}", ZetlCommandEnvelope.Create(id, ZetlCommandKind.UpdateBucket,
                        new UpdateBucketCommand { Name = name, ParentBucketId = parent.Length == 0 ? null : parent }, project.Id, bucket, project.RevisionOf(bucket)),
                    project.Id, new HashSet<string> { bucket },
                    after => after?.Buckets.GetValueOrDefault(bucket)?.StartsWith(name + "|", StringComparison.Ordinal) == true);
            }

            if (roll < 55 || liveSlips.Count == 0)
            {
                if (liveSlips.Count < MaxSlipsPerProject)
                {
                    var bucket = buckets[random.Next(buckets.Count)];
                    return new Operation($"add slip {id} to {bucket}", ZetlCommandEnvelope.Create(id, ZetlCommandKind.AddSlip,
                            new AddSlipCommand { BucketId = bucket, Text = text, Source = "copy" }, project.Id),
                        project.Id, new HashSet<string>(),
                        after => after?.Slips.Values.Any(slip => slip.Contains(text, StringComparison.Ordinal)) == true);
                }
            }

            var slip = liveSlips[random.Next(liveSlips.Count)];
            if (roll < 75)
            {
                return new Operation($"update slip {slip}", ZetlCommandEnvelope.Create(id, ZetlCommandKind.UpdateSlip,
                        new UpdateSlipCommand { Text = text }, project.Id, slip, project.RevisionOf(slip)),
                    project.Id, new HashSet<string> { slip },
                    after => after?.Slips.GetValueOrDefault(slip)?.Contains(text, StringComparison.Ordinal) == true);
            }

            if (roll < 88)
            {
                var destination = buckets[random.Next(buckets.Count)];
                return new Operation($"move slip {slip} to {destination}", ZetlCommandEnvelope.Create(id, ZetlCommandKind.MoveSlip,
                        new MoveSlipCommand { DestinationBucketId = destination }, project.Id, slip, project.RevisionOf(slip)),
                    project.Id, new HashSet<string> { slip },
                    after => after?.Slips.GetValueOrDefault(slip)?.StartsWith(destination + "|", StringComparison.Ordinal) == true);
            }

            return new Operation($"delete slip {slip}", ZetlCommandEnvelope.Create(id, ZetlCommandKind.DeleteSlip,
                    new DeleteSlipCommand(), project.Id, slip, project.RevisionOf(slip)),
                project.Id, new HashSet<string> { slip },
                after => after?.Slips.GetValueOrDefault(slip)?.Contains("|deleted|", StringComparison.Ordinal) != false);
        }

        private static async Task<Dictionary<string, ProjectState>> ReadAllAsync(ZetlIpcClient client)
        {
            var list = await client.ExecuteAsync(new ZetlCommandEnvelope
            {
                CommandId = $"list-{Guid.NewGuid():N}",
                Kind = ZetlCommandKind.ListProjects
            });
            var summaries = list.Payload?.Deserialize<List<ZetlProjectSummary>>(ZetlProtocolJson.Options) ?? [];
            var result = new Dictionary<string, ProjectState>();
            foreach (var summary in summaries)
            {
                var response = await client.ExecuteAsync(new ZetlCommandEnvelope
                {
                    CommandId = $"get-{Guid.NewGuid():N}",
                    Kind = ZetlCommandKind.GetProject,
                    ProjectId = summary.Id
                });
                var snapshot = response.Payload?.Deserialize<ZetlProjectSnapshot>(ZetlProtocolJson.Options)
                    ?? throw new InvalidOperationException($"Project {summary.Id} did not read back.");
                result[snapshot.Id] = ToState(snapshot);
            }

            return result;
        }

        private static ProjectState ToState(ZetlProjectSnapshot snapshot) =>
            new(
                snapshot.Id,
                snapshot.Name,
                snapshot.ChangeSequence,
                snapshot.MetadataRevision,
                snapshot.Buckets.ToDictionary(
                    bucket => bucket.Id,
                    bucket => $"{bucket.Name}|{bucket.ParentBucketId}|r{bucket.Revision}"),
                snapshot.Slips.ToDictionary(
                    slip => slip.Id,
                    slip => $"{slip.BucketId}|{(slip.DeletedAtUtc is null ? "" : "|deleted|")}r{slip.Revision}|{slip.Text}"),
                snapshot.Buckets.Select(bucket => (bucket.Id, bucket.Revision))
                    .Concat(snapshot.Slips.Select(slip => (slip.Id, slip.Revision)))
                    .ToDictionary(pair => pair.Id, pair => pair.Revision));

        /// <summary>
        /// Follows one project the way Kastn does, by cursor deltas over its own
        /// connection, and checks the reduced snapshot against a full read. Its
        /// cursor outlives each kill, so the restarted host must answer it with
        /// an explicit reset rather than a delta.
        /// </summary>
        private async Task FollowAsync(ZetlIpcClient follower, bool firstReadAfterRestart)
        {
            if (followedProject is null || !expected.ContainsKey(followedProject))
            {
                followedProject = expected.Keys.Order(StringComparer.Ordinal).First();
                followedSnapshot = null;
                followedCursor = null;
            }

            var response = await follower.ExecuteAsync(ZetlCommandEnvelope.Create(
                $"follow-{Guid.NewGuid():N}",
                ZetlCommandKind.GetProjectChanges,
                new GetProjectChangesCommand { Cursor = followedCursor },
                followedProject));
            var changes = response.Payload?.Deserialize<ZetlProjectChanges>(ZetlProtocolJson.Options)
                ?? throw new InvalidOperationException($"No changes for {followedProject}: {response.Status} {response.Error?.Message}");
            if (firstReadAfterRestart && followedCursor is not null && changes.Snapshot is null)
            {
                Assert.Fail($"A restarted host answered a cursor from before the kill with a delta ({changes.ResetReason}).");
            }

            followedSnapshot = ZetlProjectChangesReducer.Apply(followedSnapshot, followedCursor, changes);
            followedCursor = changes.Cursor;
            followerReads++;
            var followed = ToState(followedSnapshot);
            var full = expected[followedProject];
            if (!Same(followed, full))
            {
                Fail($"the delta follower drifted from a full read of {followedProject}", full, followed);
            }
        }

        private void Note(string line)
        {
            log.AppendLine(line);
            if (log.Length > 20_000)
            {
                log.Remove(0, log.Length - 10_000);
            }
        }

        private string Tail() =>
            string.Join("\n", log.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(12));
    }

    /// <summary>The real Zetl host process, headless, over one data directory.</summary>
    private sealed class Host : IAsyncDisposable
    {
        private readonly Process process;
        private readonly string stopFile;

        private Host(Process process, string pipeName, string stopFile)
        {
            this.process = process;
            PipeName = pipeName;
            this.stopFile = stopFile;
        }

        public string PipeName { get; }

        public bool Killed { get; private set; }

        public static async Task<Host> StartAsync(string directory)
        {
            var appPath = Path.Combine(AppContext.BaseDirectory, "Zetl.dll");
            var pipeName = $"zetl-crash-{Guid.NewGuid():N}";
            var readyFile = Path.Combine(directory, $"ready-{pipeName}");
            var stopFile = Path.Combine(directory, $"stop-{pipeName}");
            var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            process.StartInfo.ArgumentList.Add(appPath);
            process.StartInfo.ArgumentList.Add($"--ipc-smoke-server={directory}");
            process.StartInfo.ArgumentList.Add($"--ipc-pipe={pipeName}");
            process.StartInfo.ArgumentList.Add($"--ipc-ready-file={readyFile}");
            process.StartInfo.ArgumentList.Add($"--ipc-stop-file={stopFile}");
            var errors = new StringBuilder();
            // The host logs to stderr; drain it so a full pipe never blocks it.
            process.ErrorDataReceived += (_, e) =>
            {
                lock (errors)
                {
                    if (errors.Length < 50_000) errors.AppendLine(e.Data);
                }
            };
            process.OutputDataReceived += (_, _) => { };
            process.Start();
            process.BeginErrorReadLine();
            process.BeginOutputReadLine();

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
            while (!File.Exists(readyFile))
            {
                if (process.HasExited)
                {
                    process.WaitForExit();
                    string text;
                    lock (errors) text = errors.ToString();
                    throw new InvalidOperationException($"Zetl host exited with {process.ExitCode}: {text}");
                }

                if (DateTime.UtcNow >= deadline)
                {
                    process.Kill(entireProcessTree: true);
                    throw new TimeoutException("Timed out waiting for the Zetl host.");
                }

                await Task.Delay(10);
            }

            return new Host(process, pipeName, stopFile);
        }

        public void Kill()
        {
            Killed = true;
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
        }

        public void Stop() => File.WriteAllText(stopFile, "stop");

        public async ValueTask DisposeAsync()
        {
            if (!process.HasExited)
            {
                Stop();
                try
                {
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch (TimeoutException)
                {
                    Kill();
                }
            }

            await process.WaitForExitAsync();
            File.Delete(stopFile);
            process.Dispose();
        }
    }
}
