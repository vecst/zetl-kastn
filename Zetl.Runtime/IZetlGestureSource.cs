using Chordl;

namespace ZETL;

// Clipboard and foreground data stay in the desktop process. The helper sees
// only an opaque context id and a bounded policy lease.
internal sealed record ZetlGestureCaptureContext(uint ClipboardToken,
    Lazy<ZetlCaptureOrigin?>? Origin = null, object? ForegroundTarget = null);

internal sealed record ZetlGestureCallbacks(
    Action<ChordlEventContext, TimeSpan?> Started,
    Action<ChordlEventContext, ZetlGestureCaptureContext?> Press,
    Func<ChordlEventContext, bool> Tap,
    Action<ChordlEventContext, ZetlGestureCaptureContext?> Hold,
    Action<ChordlEventContext?, bool, TimeSpan?> Ended,
    Action<ChordlEventContext> NativeTap,
    Action<ChordlEventContext>? Cancelled = null,
    Action<ChordlEventContext, bool>? HoldCounterStopped = null,
    Action<string>? Disconnected = null,
    Action? Restored = null);

internal interface IZetlGestureSource : IZetlChordSender, IDisposable
{
    string? SetupProblem { get; }
    bool CanRetryStartup => false;
    bool ResumeAfterUnlock => false;
    bool ResumeAfterSleep => false;
    bool Start(ZetlGestureCallbacks callbacks);
    void UpdateTiming(int holdDelayMs, int repeatDelayMs);
    void RefreshContext() { }
    void SetContextProvider(Func<ZetlHelperPolicy> provider) { }
}

// Implementations serialize writes on a
// bounded queue; TrySend never performs socket I/O or waits for an app reply.
// Dispose closes/cancels without joining the thread invoking a callback.
internal interface IZetlKeyHelperTransport : IDisposable
{
    string? SetupProblem => null;
    bool Start(Action<ZETL.KeyHelper.KeyHelperMessage> received, Action disconnected);
    bool TrySend(ZETL.KeyHelper.KeyHelperMessage message);
}

internal sealed record ZetlHelperPolicy(ZetlGestureCaptureContext Capture, int PasteLanes, bool Measuring = false);
