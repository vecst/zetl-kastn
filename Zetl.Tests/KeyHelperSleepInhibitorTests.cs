using System.Collections.Concurrent;
using ZETL.KeyHelper;
using Xunit;

namespace ZETL.Tests;

[Collection(RealTimeCollection.Name)]
public sealed class KeyHelperSleepInhibitorTests
{
    [Fact]
    public async Task SleepWaitsForDeviceReleaseThenReacquiresOnlyAfterWake()
    {
        var awake = new KeyHelperSeat("desktop", 1000, true, true, true);
        var seat = awake;
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inhibitors = new ConcurrentQueue<Inhibitor>();
        var monitor = new KeyHelperSleepInhibitor(() => Volatile.Read(ref seat), () => released.Task,
            () => { var value = new Inhibitor(); inhibitors.Enqueue(value); return value; }, _ => { });
        using var stop = new CancellationTokenSource();
        var running = monitor.RunAsync(stop.Token);
        try
        {
            await monitor.InitialAttempt.WaitAsync(TimeSpan.FromSeconds(2));
            var first = Assert.Single(inhibitors);
            Volatile.Write(ref seat, awake with { PreparingForSleep = true });
            await Task.Delay(100);
            Assert.False(first.Disposed);
            released.SetResult();
            await Until(() => first.Disposed);
            await Task.Delay(60);
            Assert.Single(inhibitors);
            Volatile.Write(ref seat, awake);
            await Until(() => inhibitors.Count == 2);
        }
        finally { stop.Cancel(); await running; }
        Assert.All(inhibitors, value => Assert.True(value.Disposed));
    }

    [Fact]
    public async Task ShutdownReleasesInhibitorEvenWhileWaitingForDeviceCleanup()
    {
        var seat = new KeyHelperSeat("desktop", 1000, true, true, true);
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inhibitor = new Inhibitor();
        var monitor = new KeyHelperSleepInhibitor(() => Volatile.Read(ref seat), () => never.Task,
            () => inhibitor, _ => { });
        using var stop = new CancellationTokenSource();
        var running = monitor.RunAsync(stop.Token);
        await monitor.InitialAttempt.WaitAsync(TimeSpan.FromSeconds(2));
        Volatile.Write(ref seat, seat with { PreparingForSleep = true });
        await Task.Delay(60);
        stop.Cancel();
        await running.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(inhibitor.Disposed);
    }

    [Fact]
    public async Task UnavailableInhibitorDoesNotBusyRetryOrCreateAnAuthorization()
    {
        var attempts = 0;
        var seat = new KeyHelperSeat("desktop", 1000, true, true, true);
        using var stop = new CancellationTokenSource();
        var monitor = new KeyHelperSleepInhibitor(() => seat, () => Task.CompletedTask,
            () => { Interlocked.Increment(ref attempts); return null; }, _ => { });
        var running = monitor.RunAsync(stop.Token);
        try
        {
            await monitor.InitialAttempt.WaitAsync(TimeSpan.FromSeconds(2));
            await Task.Delay(100);
            Assert.Equal(1, attempts);
        }
        finally { stop.Cancel(); await running; }
    }

    private static async Task Until(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (!predicate()) await Task.Delay(10, timeout.Token);
    }

    private sealed class Inhibitor : IDisposable
    {
        public volatile bool Disposed;
        public void Dispose() => Disposed = true;
    }
}
