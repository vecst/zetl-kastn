using System.Diagnostics;

namespace ZETL.KeyHelper;

// The input thread only reads an immutable, short-lived snapshot. A blocked
// logind query cannot renew its authorization or stall keyboard forwarding.
internal sealed class KeyHelperSeatMonitor(Func<KeyHelperSeat?> readSeat)
{
    private Snapshot? current;
    private readonly TaskCompletionSource initialSample = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task InitialSample => initialSample.Task;
    public KeyHelperSeat? Current
    {
        get
        {
            var sample = Volatile.Read(ref current);
            return sample is not null && Stopwatch.GetElapsedTime(sample.At) < TimeSpan.FromMilliseconds(350)
                ? sample.Seat : null;
        }
    }

    public async Task RunAsync(CancellationToken cancellation)
    {
        KeyHelperSeat? previous = null;
        long previousAt = 0, generation = 0;
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                // Timestamp before the query: slow reads must not extend a lease.
                var at = Stopwatch.GetTimestamp();
                KeyHelperSeat? seat;
                try { seat = readSeat(); }
                catch { seat = null; }
                seat = seat is null ? null : seat with { Generation = 0 };
                // Preserve observed revocations across a later unlock/recovery,
                // even if the connection watchdog missed that intermediate sample.
                if (seat != previous || previousAt == 0
                    || Stopwatch.GetElapsedTime(previousAt, at) >= TimeSpan.FromMilliseconds(350)
                    || Stopwatch.GetElapsedTime(at) >= TimeSpan.FromMilliseconds(350)) generation = checked(generation + 1);
                previous = seat;
                previousAt = at;
                Volatile.Write(ref current, new(seat is null ? null : seat with { Generation = generation }, at));
                initialSample.TrySetResult();
                await Task.Delay(50, cancellation).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally { Volatile.Write(ref current, null); initialSample.TrySetResult(); }
    }

    private sealed record Snapshot(KeyHelperSeat? Seat, long At);
}
