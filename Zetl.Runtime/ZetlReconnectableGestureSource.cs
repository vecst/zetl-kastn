using ZETL.KeyHelper;

namespace ZETL;

// Only an authenticated lock/sleep notice allows automatic reconnect. Panic release
// and unclassified failures must never be undone by a background retry timer.
internal sealed class ZetlReconnectableGestureSource(Func<IZetlGestureSource> create,
    Func<KeyHelperSeat?>? readSeat = null, TimeSpan? unlockPollInterval = null) : IZetlGestureSource
{
    private readonly object gate = new(), configurationGate = new();
    private readonly SemaphoreSlim connecting = new(1);
    private IZetlGestureSource? current;
    private ZetlGestureCallbacks? callbacks;
    private Func<ZetlHelperPolicy>? policy;
    private Timing? timing;
    private bool started, disposed;
    private string? problem;
    private CancellationTokenSource? resumeStop;
    public string? SetupProblem => Volatile.Read(ref problem);
    public bool WaitingForUnlock { get { lock (gate) return resumeStop is not null; } }

    public static ZetlReconnectableGestureSource ForLinux(Func<IZetlGestureSource> create) =>
        new(create, () => LinuxKeyHelperIdentity.ReadSeat());

    public bool Start(ZetlGestureCallbacks handlers)
    {
        lock (gate)
        {
            if (started || disposed) return false;
            started = true; callbacks = handlers;
        }
        return Connect(1);
    }

    public Task<bool> ReconnectAsync()
    {
        lock (gate) CancelResume();
        return Task.Run(() => Connect(3));
    }

    private bool Connect(int attempts, CancellationToken cancellation = default)
    {
        connecting.Wait();
        try
        {
            for (var attempt = 0; attempt < attempts; attempt++)
            {
                if (cancellation.IsCancellationRequested) return false;
                var result = ConnectOnce();
                if (result.Connected) return true;
                // Retry only before Hello was accepted: a session that opened
                // devices could have encountered panic and must stay released.
                if (!result.Retry || attempt + 1 == attempts) return false;
                Thread.Sleep(150);
            }
            return false;
        }
        finally { connecting.Release(); }
    }

    private (bool Connected, bool Retry) ConnectOnce()
    {
        IZetlGestureSource? old;
        lock (gate)
        {
            if (!started || disposed) return (false, false);
            old = current; current = null;
        }
        old?.Dispose();
        var expectedSeat = ReadSeat();
        var candidate = create();
        lock (gate)
        {
            if (disposed) { candidate.Dispose(); return (false, false); }
            current = candidate;
        }
        candidate.SetContextProvider(() => Volatile.Read(ref policy)!());
        ApplyTiming(candidate);
        var connected = candidate.Start(callbacks! with
        {
            Disconnected = message =>
            {
                lock (gate)
                {
                    if (disposed || current != candidate) return;
                    Volatile.Write(ref problem, message);
                    if ((candidate.ResumeAfterUnlock || candidate.ResumeAfterSleep)
                        && expectedSeat is not null && readSeat is not null)
                    {
                        CancelResume();
                        var recovery = resumeStop = new CancellationTokenSource();
                        _ = Task.Run(() => ResumeAfterUnlockAsync(expectedSeat, recovery));
                    }
                }
                callbacks!.Disconnected?.Invoke(message);
            }
        });
        ApplyTiming(candidate);
        lock (gate)
        {
            if (disposed || current != candidate) return (false, false);
            Volatile.Write(ref problem, candidate.SetupProblem);
            return (connected && candidate.SetupProblem is null, candidate.CanRetryStartup);
        }
    }

    private KeyHelperSeat? ReadSeat()
    {
        try { return readSeat?.Invoke(); }
        catch { return null; }
    }

    private async Task ResumeAfterUnlockAsync(KeyHelperSeat expected, CancellationTokenSource recovery)
    {
        var token = recovery.Token;
        try
        {
            while (true)
            {
                await Task.Delay(unlockPollInterval ?? TimeSpan.FromMilliseconds(500), token).ConfigureAwait(false);
                var seat = ReadSeat();
                if (seat is not { Active: true, LocalDesktop: true, Unlocked: true, PreparingForSleep: false }
                    || seat.SessionId != expected.SessionId || seat.UserId != expected.UserId) continue;
                // The helper remains authoritative: use a new authenticated
                // Hello/context and its normal all-keys-up device-grab gate.
                var connected = Connect(3, token);
                lock (gate)
                {
                    if (disposed || token.IsCancellationRequested || resumeStop != recovery) return;
                    resumeStop = null;
                }
                if (connected) callbacks?.Restored?.Invoke();
                else callbacks?.Disconnected?.Invoke(SetupProblem ?? "The helper could not reconnect after unlock. Reconnect shortcuts from Zetl's menu.");
                return;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            lock (gate)
            {
                if (disposed || resumeStop != recovery) return;
                resumeStop = null;
                Volatile.Write(ref problem, "The helper could not reconnect after unlock. Reconnect shortcuts from Zetl's menu.");
            }
            callbacks?.Disconnected?.Invoke(SetupProblem!);
        }
        finally { recovery.Dispose(); }
    }

    // gate is held by the caller. The asynchronous worker owns disposal.
    private void CancelResume()
    {
        resumeStop?.Cancel();
        resumeStop = null;
    }

    public void SetContextProvider(Func<ZetlHelperPolicy> provider) => Volatile.Write(ref policy, provider);
    public void UpdateTiming(int holdDelayMs, int repeatDelayMs)
    {
        IZetlGestureSource? source;
        lock (gate) source = current;
        lock (configurationGate)
        {
            timing = new(holdDelayMs, repeatDelayMs);
            source?.UpdateTiming(holdDelayMs, repeatDelayMs);
        }
    }
    private void ApplyTiming(IZetlGestureSource source)
    {
        lock (configurationGate)
            if (timing is { } value) source.UpdateTiming(value.Hold, value.Repeat);
    }

    public void RefreshContext() => Source()?.RefreshContext();
    public Task<bool> SendChord(int key, bool shift, bool ctrl, bool restoreShift) =>
        Source()?.SendChord(key, shift, ctrl, restoreShift) ?? Task.FromResult(false);
    public Task<bool> SendPaste() => Source()?.SendPaste() ?? Task.FromResult(false);
    private IZetlGestureSource? Source() { lock (gate) return disposed ? null : current; }
    public void Dispose()
    {
        IZetlGestureSource? source;
        lock (gate) { if (disposed) return; disposed = true; CancelResume(); source = current; current = null; }
        source?.Dispose();
    }
    private sealed record Timing(int Hold, int Repeat);
}
