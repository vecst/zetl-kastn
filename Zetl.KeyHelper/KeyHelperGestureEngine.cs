using System.Threading.Channels;
using System.Diagnostics;
using Chordl;

namespace ZETL.KeyHelper;

// A bounded, nonblocking handoff: a stalled client must never stall typing.
// The service must end the connection and release devices if TryPublish fails.
internal sealed class KeyHelperEventQueue(int capacity = 64)
{
    private readonly Channel<KeyHelperMessage> queue = Channel.CreateBounded<KeyHelperMessage>(
        new BoundedChannelOptions(capacity) { FullMode = BoundedChannelFullMode.Wait });
    public bool TryPublish(KeyHelperMessage message) =>
        KeyHelperProtocol.IsServerMessage(message) && queue.Writer.TryWrite(message);
    public bool TryRead(out KeyHelperMessage message) => queue.Reader.TryRead(out message);
    public void Complete() => queue.Writer.TryComplete();
}

internal sealed class KeyHelperGestureEngine : IDisposable
{
    private readonly ChordlProcessor processor;
    private readonly Func<KeyHelperMessage, bool> publish;
    private readonly Action requestRelease;
    private readonly object publicationGate = new();
    private readonly Dictionary<uint, GestureState> gestures = [];
    private readonly Func<long> timestamp;
    private ControlState? control;
    private uint activeGesture;
    private int stopped;
    private uint nextEventId;

    public KeyHelperGestureEngine(int holdDelayMs, int repeatDelayMs,
        Func<int, bool, bool> injectChord, Func<KeyHelperMessage, bool> publish, Action requestRelease,
        Func<long>? timestamp = null)
    {
        if (!KeyHelperProtocol.IsClientMessage(new(KeyHelperMessageKind.Hello, 1, holdDelayMs, repeatDelayMs)))
            throw new ArgumentOutOfRangeException(nameof(holdDelayMs));
        this.publish = publish;
        this.requestRelease = requestRelease;
        this.timestamp = timestamp ?? Stopwatch.GetTimestamp;
        var config = CreateConfiguration(holdDelayMs, repeatDelayMs);
        processor = new ChordlProcessor(config.Actions, config.ConfiguredKeyCodes,
            config.RepeatSuppressionDelay, config.HoldDelay,
            (key, shift, _, _) =>
            {
                lock (publicationGate)
                {
                    if (stopped == 0 && !injectChord(key, shift)) Stop();
                }
            },
            context => Emit(KeyHelperMessageKind.Press, context),
            context =>
            {
                lock (publicationGate)
                {
                    var intercepted = stopped == 0 && context.KeyCode == ChordlKeys.VK_V
                        && gestures.TryGetValue(context.ComboId, out var state) && !state.Control.Measuring
                        && IsFresh(control ?? state.Control) && (state.Control.PasteLanes & (context.ShiftLane ? 2 : 1)) != 0;
                    Emit(KeyHelperMessageKind.Tap, context, intercepted: intercepted);
                    return stopped == 0 && intercepted;
                }
            },
            context => Emit(KeyHelperMessageKind.Hold, context),
            _ => { }, () => 0,
            context =>
            {
                lock (publicationGate)
                {
                    if (!gestures.ContainsKey(context.ComboId))
                    {
                        foreach (var old in gestures.Where(pair => pair.Value.Completed && !pair.Value.AwaitingHold).Select(pair => pair.Key).ToArray())
                            gestures.Remove(old);
                        if (control is null || !IsFresh(control) || gestures.Count >= 64) { Stop(); return; }
                        gestures.Add(context.ComboId, new(control));
                    }
                    activeGesture = context.ComboId;
                    Emit(KeyHelperMessageKind.ComboStarted, context);
                }
            },
            comboCompleted: (context, held, elapsed) =>
            {
                lock (publicationGate)
                {
                    if (gestures.TryGetValue(context.ComboId, out var state))
                    {
                        state.Completed = true;
                        state.AwaitingHold = held && !state.HoldSent;
                    }
                    Emit(KeyHelperMessageKind.ComboEnded, context, held, elapsed: elapsed);
                    activeGesture = 0;
                }
            },
            holdCounterStopped: (context, held) => Emit(KeyHelperMessageKind.HoldCounterStopped, context, held));
    }

    // This method is INTERNAL to the privileged process, never a socket command.
    public bool HandleKeyEvent(int key, bool down, bool up, bool repeat)
    {
        if (Volatile.Read(ref stopped) != 0) return false;
        lock (publicationGate)
        {
            if (KeyHelperProtocol.IsAllowedKey(key) && activeGesture == 0 && (control is null || !IsFresh(control)))
            {
                if (control is not null) Stop(); // Re-arm only through the owner's all-keys-up path.
                return false;
            }
        }
        return processor.HandleKeyEvent(key, down, up, repeat);
    }

    public void SetContext(KeyHelperMessage message)
    {
        if (message.Kind != KeyHelperMessageKind.SetContext || !KeyHelperProtocol.IsClientMessage(message))
            throw new ArgumentException("Invalid helper context.");
        lock (publicationGate)
            control = new(message.ContextId, message.Value, (message.Flags & 8) != 0,
                timestamp() + message.Extra * Stopwatch.Frequency / 1000);
    }

    public void UpdateTiming(int hold, int repeat)
    {
        if (!KeyHelperProtocol.IsClientMessage(new(KeyHelperMessageKind.SetTiming, 1, hold, repeat)))
            throw new ArgumentOutOfRangeException(nameof(hold));
        processor.HoldDelay = TimeSpan.FromMilliseconds(hold);
        processor.RepeatSuppressionDelay = TimeSpan.FromMilliseconds(repeat);
    }

    // A suspension changes interception state: the future service must stop and
    // recreate this engine at an all-keys-up boundary, not switch mid-chord.
    public void Stop()
    {
        lock (publicationGate)
        {
            if (Interlocked.Exchange(ref stopped, 1) != 0) return;
            processor.Dispose();
            // Signal the device owner. Disposing/joining its input thread from
            // a Chordl callback could deadlock; release runs on the owner loop.
            requestRelease();
        }
    }

    public void Dispose() => Stop();

    private bool IsFresh(ControlState state) => timestamp() < state.ExpiresAt;

    private void Emit(KeyHelperMessageKind kind, ChordlEventContext context, bool held = false,
        bool intercepted = false, TimeSpan? elapsed = null)
    {
        lock (publicationGate)
        {
            if (stopped != 0 || !gestures.TryGetValue(context.ComboId, out var state)) return;
            if (kind == KeyHelperMessageKind.Hold)
            {
                if (!IsFresh(control ?? state.Control)) { Stop(); return; }
                state.HoldSent = true;
                state.AwaitingHold = false;
            }
            // Hold callbacks run on a timer thread. Serialize assignment and
            // enqueue so packet ids follow publication order, including wrap.
            if (++nextEventId == 0) ++nextEventId;
            var extra = kind == KeyHelperMessageKind.ComboStarted ? (int)processor.HoldDelay.TotalMilliseconds
                : kind == KeyHelperMessageKind.ComboEnded ? (int)Math.Clamp(elapsed!.Value.TotalMilliseconds, 0, 60000) : 0;
            if (!publish(new(kind, nextEventId, context.KeyCode, extra,
                Flags: (context.ShiftLane ? 1u : 0u) | (held ? 2u : 0u)
                    | (intercepted ? 4u : 0u) | (state.Control.Measuring ? 8u : 0u),
                GestureId: context.ComboId, ContextId: state.Control.Id, Timestamp: context.StartedAt))) Stop();
        }
    }

    private sealed record ControlState(uint Id, int PasteLanes, bool Measuring, long ExpiresAt);
    private sealed class GestureState(ControlState control)
    {
        public ControlState Control { get; } = control;
        public bool Completed, AwaitingHold, HoldSent;
    }

    public static bool Supports(ChordlConfiguration config)
    {
        var expected = CreateConfiguration(353, 33);
        return config.Actions.Count == expected.Actions.Count && expected.Actions.All(pair =>
            config.Actions.TryGetValue(pair.Key, out var action) && action == pair.Value)
            && config.ConfiguredKeyCodes.SetEquals(expected.ConfiguredKeyCodes);
    }

    public static ChordlConfiguration CreateConfiguration(int holdDelayMs, int repeatDelayMs)
    {
        var actions = new Dictionary<ChordlChord, ChordlAction>();
        foreach (var key in new[] { 'A', 'B', 'C', 'J', 'P', 'R', 'T', 'V', 'X', 'Z' })
        foreach (var shift in new[] { false, true })
        {
            var mode = key == 'A' || (!shift && key is 'C' or 'X') ? ChordlDispatchMode.None
                : key is 'C' or 'X' ? ChordlDispatchMode.Immediate : ChordlDispatchMode.TapOnly;
            actions[new(key, true, shift)] = new(ChordlKeys.FormatComboName(key, shift), mode,
                ReplayShift: shift && mode == ChordlDispatchMode.TapOnly);
        }
        return new(actions, actions.Keys.Select(chord => chord.KeyCode).ToHashSet(),
            TimeSpan.FromMilliseconds(repeatDelayMs), TimeSpan.FromMilliseconds(holdDelayMs));
    }
}
