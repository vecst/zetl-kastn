using System.Diagnostics;
using Chordl;
using ZETL.KeyHelper;

namespace ZETL;

// One instance per authenticated transport connection. No raw keyboard method
// exists here. The Unix transport checks the installed system socket's peer.
internal sealed class ZetlHelperGestureSource(
    IZetlKeyHelperTransport transport, ChordlConfiguration configuration,
    Action<string> log, TimeSpan? acknowledgementTimeout = null) : IZetlGestureSource
{
    private readonly object gate = new();
    private readonly Dictionary<uint, PendingReply> replies = [];
    private readonly Dictionary<uint, Sample> samples = [];
    private readonly Queue<uint> sampleOrder = [];
    private readonly Dictionary<uint, Gesture> active = [];
    private readonly TimeSpan timeout = acknowledgementTimeout ?? TimeSpan.FromSeconds(2);
    private Func<ZetlHelperPolicy>? capturePolicy;
    private ZetlGestureCallbacks? callbacks;
    private Timer? refresh;
    private uint nextRequest, nextSample, lastEvent;
    private int holdDelay = (int)configuration.HoldDelay.TotalMilliseconds;
    private int repeatDelay = (int)configuration.RepeatSuppressionDelay.TotalMilliseconds;
    private bool started, ready, closed;
    private bool acceptedHello;
    public string? SetupProblem { get; private set; }
    public bool ResumeAfterUnlock { get; private set; }
    public bool ResumeAfterSleep { get; private set; }
    public bool CanRetryStartup => callbacks is not null && !Volatile.Read(ref acceptedHello) && transport.SetupProblem is null;

    public void SetContextProvider(Func<ZetlHelperPolicy> provider) => capturePolicy = provider;

    public bool Start(ZetlGestureCallbacks handlers)
    {
        lock (gate)
        {
            if (started || closed) return false;
            started = true;
            if (!KeyHelperGestureEngine.Supports(configuration))
            {
                SetupProblem = "The key helper does not support this hotkeys.json. Restore the shipped shortcut bindings.";
                return false;
            }
            if (capturePolicy is null || !ValidTiming())
            {
                SetupProblem = "The key helper needs a desktop context and hold timing between 100 and 5000 ms.";
                return false;
            }
            callbacks = handlers;
        }
        ZetlHelperPolicy? initialPolicy = null;
        long initialStamp = 0;
        try
        {
            // X11 foreground/clipboard queries can block while the desktop
            // resumes. Do not start the helper's handshake deadline until a
            // fresh context is available; discard any slow/stale sample.
            for (var attempt = 0; attempt < 3; attempt++)
            {
                initialStamp = Stopwatch.GetTimestamp();
                var sample = capturePolicy!();
                if (Stopwatch.GetElapsedTime(initialStamp) < TimeSpan.FromMilliseconds(500))
                { initialPolicy = sample; break; }
            }
            if (initialPolicy is null)
            {
                SetupProblem = "The desktop context is not ready. Reconnect shortcuts when the desktop responds.";
                Disconnect(); return false;
            }
            lock (gate) { if (closed) return false; }
            if (!transport.Start(Receive, Disconnect))
            {
                SetupProblem = transport.SetupProblem ?? "Cannot connect to the trusted Linux key helper. Install the matching system helper, then reconnect shortcuts.";
                Disconnect(); return false;
            }
        }
        catch (Exception ex) { log($"Key helper connection failed: {ex.GetType().Name}."); Disconnect(); return false; }
        if (!Command(new(KeyHelperMessageKind.Hello, Value: holdDelay, Extra: repeatDelay)).GetAwaiter().GetResult())
        { Disconnect(); return false; }
        lock (gate) { if (closed) return false; Volatile.Write(ref acceptedHello, true); ready = true; }
        lock (gate)
        {
            if (Stopwatch.GetElapsedTime(initialStamp) >= TimeSpan.FromMilliseconds(500))
            { Disconnect(); return false; }
            SendContext(initialPolicy, initialStamp);
        }
        lock (gate)
        {
            if (closed) return false;
            refresh = new Timer(_ => RefreshContext(), null, 50, 50);
            return true;
        }
    }

    public void RefreshContext()
    {
        lock (gate)
        {
            if (!ready || closed || capturePolicy is null) return;
            try
            {
                var stamp = Stopwatch.GetTimestamp();
                var policy = capturePolicy();
                if (Stopwatch.GetElapsedTime(stamp) >= TimeSpan.FromMilliseconds(500))
                { Disconnect(); return; }
                SendContext(policy, stamp);
            }
            catch (Exception ex) { log($"Key helper context failed: {ex.GetType().Name}."); Disconnect(); }
        }
    }

    // gate is held; callers have checked that this is a fresh desktop sample.
    private void SendContext(ZetlHelperPolicy policy, long stamp)
    {
        if (++nextSample == 0) { Disconnect(); return; }
        samples.Add(nextSample, new(policy, stamp));
        sampleOrder.Enqueue(nextSample);
        if (sampleOrder.Count > 256) samples.Remove(sampleOrder.Dequeue());
        _ = Control(new(KeyHelperMessageKind.SetContext, Value: policy.PasteLanes,
            Extra: 250, Flags: policy.Measuring ? 8u : 0, ContextId: nextSample, Timestamp: stamp));
    }

    public void UpdateTiming(int hold, int repeat)
    {
        lock (gate)
        {
            holdDelay = hold;
            repeatDelay = repeat;
            if (!ValidTiming()) { SetupProblem = "The key helper does not support these hold/repeat timings."; if (started) Disconnect(); return; }
            if (ready && !closed) _ = Control(new(KeyHelperMessageKind.SetTiming, Value: hold, Extra: repeat));
        }
    }

    public Task<bool> SendChord(int key, bool shift, bool restoreCtrl, bool restoreShift) =>
        Command(new(KeyHelperMessageKind.SendChord, Value: key, Flags: shift ? 1u : 0));
    public Task<bool> SendPaste() => SendChord(ChordlKeys.VK_V, false, false, false);

    private bool ValidTiming() => KeyHelperProtocol.IsClientMessage(new(KeyHelperMessageKind.Hello, 1, holdDelay, repeatDelay));

    private async Task Control(KeyHelperMessage message)
    {
        if (!await Command(message).ConfigureAwait(false)) Disconnect();
    }

    private async Task<bool> Command(KeyHelperMessage message)
    {
        PendingReply pending;
        lock (gate)
        {
            if (closed || !started || (message.Kind != KeyHelperMessageKind.Hello && !ready)) return false;
            if (++nextRequest == 0 || replies.Count >= 32) { Disconnect(); return false; }
            message = message with { Id = nextRequest };
            if (!KeyHelperProtocol.IsClientMessage(message)) return false;
            pending = new(message.Kind == KeyHelperMessageKind.Hello ? KeyHelperMessageKind.Ready : KeyHelperMessageKind.Result);
            replies.Add(message.Id, pending);
            try { if (!transport.TrySend(message)) { Disconnect(); return false; } }
            catch (Exception ex) { log($"Key helper transport failed: {ex.GetType().Name}."); Disconnect(); return false; }
        }
        try { return await pending.Completion.Task.WaitAsync(timeout).ConfigureAwait(false); }
        catch (TimeoutException) { log("Key helper acknowledgement timed out; shortcuts are off."); Disconnect(); return false; }
        finally { lock (gate) replies.Remove(message.Id); }
    }

    private void Receive(KeyHelperMessage message)
    {
        lock (gate)
        {
            if (closed) return;
            if (!KeyHelperProtocol.IsServerMessage(message)) { Disconnect(); return; }
            if (message.Kind is KeyHelperMessageKind.SessionLocked or KeyHelperMessageKind.SessionSleeping)
            {
                if (ready)
                {
                    ResumeAfterSleep = message.Kind == KeyHelperMessageKind.SessionSleeping;
                    ResumeAfterUnlock = !ResumeAfterSleep;
                    SetupProblem = ResumeAfterSleep
                        ? "Shortcuts are paused while the computer sleeps."
                        : "Shortcuts are paused while the desktop is locked.";
                }
                Disconnect();
                return;
            }
            if (message.Kind is KeyHelperMessageKind.Ready or KeyHelperMessageKind.Result)
            {
                if (replies.TryGetValue(message.Id, out var pending))
                {
                    if (pending.Kind != message.Kind) { Disconnect(); return; }
                    pending.Completion.TrySetResult(message.Kind == KeyHelperMessageKind.Ready || message.Value == 1);
                }
                return;
            }
            var expected = lastEvent == uint.MaxValue ? 1 : lastEvent + 1;
            if (!ready || message.Id != expected || message.Timestamp > Stopwatch.GetTimestamp()) { Disconnect(); return; }
            lastEvent = message.Id;
            if (message.Kind == KeyHelperMessageKind.ComboStarted && !active.ContainsKey(message.GestureId))
            {
                foreach (var old in active.Where(pair => pair.Value.Ended && !pair.Value.AwaitingHold).Select(pair => pair.Key).ToArray())
                    active.Remove(old);
                if (!samples.TryGetValue(message.ContextId, out var sample) || sample.At > message.Timestamp || active.Count >= 64)
                { Disconnect(); return; }
                // A newer locally observed context may predate key-down even
                // if its update had not reached the helper yet. Never use a
                // post-key-down token just because delivery was delayed.
                sample = samples.Values.Where(item => item.At <= message.Timestamp).MaxBy(item => item.At)!;
                if (Stopwatch.GetElapsedTime(sample.At, message.Timestamp) > TimeSpan.FromMilliseconds(500))
                { Disconnect(); return; }
                active.Add(message.GestureId, new(sample.Policy.Capture, message.ContextId, sample.Policy.Measuring, message.Value));
            }
            if (!active.TryGetValue(message.GestureId, out var gesture) || gesture.ContextId != message.ContextId
                || gesture.Key != message.Value
                || (message.Kind != KeyHelperMessageKind.ComboStarted && message.Timestamp != gesture.StartedAt))
            { Disconnect(); return; }
            var shift = (message.Flags & 1) != 0;
            var action = configuration.Actions[new(message.Value, true, shift)];
            var context = new ChordlEventContext(message.Value, action.Name, action.Dispatch, action.ReplayShift,
                shift, gesture.Capture.ClipboardToken, message.GestureId, message.Timestamp, RequiresTapConfirmation: true);
            gesture.Context = context;
            var measuring = gesture.Measuring || (message.Flags & 8) != 0;
            switch (message.Kind)
            {
                case KeyHelperMessageKind.ComboStarted:
                    if (gesture.Ended || (gesture.StartedAt != 0 && (message.Timestamp < gesture.StartedAt || shift == gesture.Shift)))
                    { Disconnect(); return; }
                    gesture.StartedAt = message.Timestamp;
                    gesture.Shift = shift;
                    callbacks!.Started(context, TimeSpan.FromMilliseconds(message.Extra));
                    break;
                case KeyHelperMessageKind.Press:
                    if (gesture.Pressed || gesture.Ended) { Disconnect(); return; }
                    gesture.Pressed = true;
                    if (!measuring) callbacks!.Press(context, gesture.Capture);
                    break;
                case KeyHelperMessageKind.Tap:
                    if (gesture.Tapped || gesture.Held || gesture.Ended) { Disconnect(); return; }
                    gesture.Tapped = true;
                    if ((message.Flags & 4) != 0)
                    {
                        if (measuring || !callbacks!.Tap(context)) _ = SendChord(context.KeyCode, context.ReplayShift, false, false);
                    }
                    else if (!measuring) callbacks!.NativeTap(context);
                    break;
                case KeyHelperMessageKind.Hold:
                    if (gesture.Held || gesture.Tapped || (gesture.Ended && !gesture.AwaitingHold)) { Disconnect(); return; }
                    gesture.Held = true;
                    gesture.AwaitingHold = false;
                    if (!measuring) callbacks!.Hold(context, gesture.Capture);
                    break;
                case KeyHelperMessageKind.ComboEnded:
                    if (gesture.Ended) { Disconnect(); return; }
                    gesture.Ended = true;
                    var held = (message.Flags & 2) != 0;
                    if (!held && gesture.Held) { Disconnect(); return; }
                    gesture.AwaitingHold = held && !gesture.Held;
                    callbacks!.Ended(context, held, TimeSpan.FromMilliseconds(message.Extra));
                    break;
                case KeyHelperMessageKind.HoldCounterStopped:
                    if (gesture.CounterStopped || gesture.Ended) { Disconnect(); return; }
                    gesture.CounterStopped = true;
                    callbacks!.HoldCounterStopped?.Invoke(context, (message.Flags & 2) != 0);
                    break;
            }
        }
    }

    private void Disconnect()
    {
        lock (gate)
        {
            if (closed) return;
            closed = true;
            ready = false;
            SetupProblem ??= transport.SetupProblem ?? "The key helper disconnected or denied this session. Unlock the active desktop, check that the app and helper versions match, then reconnect shortcuts from Zetl's menu.";
            refresh?.Dispose();
            foreach (var reply in replies.Values) reply.Completion.TrySetResult(false);
            foreach (var gesture in active.Values)
                if (gesture.Context is { } context && (!gesture.Ended || gesture.AwaitingHold)) callbacks?.Cancelled?.Invoke(context);
            active.Clear();
            samples.Clear();
            sampleOrder.Clear();
            transport.Dispose();
            callbacks?.Disconnected?.Invoke(SetupProblem);
        }
    }

    public void Dispose() => Disconnect();

    private sealed record Sample(ZetlHelperPolicy Policy, long At);
    private sealed class PendingReply(KeyHelperMessageKind kind)
    {
        public KeyHelperMessageKind Kind { get; } = kind;
        public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private sealed class Gesture(ZetlGestureCaptureContext capture, uint contextId, bool measuring, int key)
    {
        public ZetlGestureCaptureContext Capture { get; } = capture;
        public uint ContextId { get; } = contextId;
        public bool Measuring { get; } = measuring;
        public int Key { get; } = key;
        public long StartedAt;
        public bool Shift;
        public ChordlEventContext? Context;
        public bool Pressed, Tapped, Held, Ended, AwaitingHold, CounterStopped;
    }
}
