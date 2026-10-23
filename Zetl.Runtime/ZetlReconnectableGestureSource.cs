namespace ZETL;

// Reconnect is an explicit user action. In particular, a panic release must not
// be undone by a background retry timer after the user lets go of the keys.
internal sealed class ZetlReconnectableGestureSource(Func<IZetlGestureSource> create) : IZetlGestureSource
{
    private readonly object gate = new(), configurationGate = new();
    private readonly SemaphoreSlim connecting = new(1);
    private IZetlGestureSource? current;
    private ZetlGestureCallbacks? callbacks;
    private Func<ZetlHelperPolicy>? policy;
    private Timing? timing;
    private bool started, disposed;
    private string? problem;
    public string? SetupProblem => Volatile.Read(ref problem);

    public bool Start(ZetlGestureCallbacks handlers)
    {
        lock (gate)
        {
            if (started || disposed) return false;
            started = true; callbacks = handlers;
        }
        return Connect(1);
    }

    public Task<bool> ReconnectAsync() => Task.Run(() => Connect(3));

    private bool Connect(int attempts)
    {
        connecting.Wait();
        try
        {
            for (var attempt = 0; attempt < attempts; attempt++)
            {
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
        lock (gate) { if (disposed) return; disposed = true; source = current; current = null; }
        source?.Dispose();
    }
    private sealed record Timing(int Hold, int Repeat);
}
