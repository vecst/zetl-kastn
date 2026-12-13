namespace ZETL.KeyHelper;

// Delay sleep only until the connection has released keyboards and delivered
// its terminal notice. logind bounds delay inhibitors even if a client hangs.
internal sealed class KeyHelperSleepInhibitor(Func<KeyHelperSeat?> readSeat,
    Func<Task> released, Func<IDisposable?> acquire, Action<string> log)
{
    private readonly TaskCompletionSource initialAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task InitialAttempt => initialAttempt.Task;

    public async Task RunAsync(CancellationToken cancellation)
    {
        IDisposable? inhibitor = null;
        var attempted = false;
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                var seat = readSeat();
                if (seat is { PreparingForSleep: true })
                {
                    await released().WaitAsync(cancellation).ConfigureAwait(false);
                    inhibitor?.Dispose();
                    inhibitor = null;
                    attempted = false;
                }
                else if (seat is { PreparingForSleep: false } && !attempted)
                {
                    attempted = true;
                    inhibitor = acquire();
                    if (inhibitor is null)
                        log("Sleep delay inhibitor unavailable; unclassified disconnects will still require manual reconnect.");
                }
                initialAttempt.TrySetResult();
                await Task.Delay(25, cancellation).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally { inhibitor?.Dispose(); initialAttempt.TrySetResult(); }
    }
}
