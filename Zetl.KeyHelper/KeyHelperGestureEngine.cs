using System.Threading.Channels;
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
    private ChordlEventContext? combo;
    private int pastePolicy;
    private int stopped;
    private uint nextEventId;

    public KeyHelperGestureEngine(int holdDelayMs, int repeatDelayMs,
        Func<int, bool, bool> injectChord, Func<KeyHelperMessage, bool> publish, Action requestRelease)
    {
        if (!KeyHelperProtocol.IsClientMessage(new(KeyHelperMessageKind.Hello, 1, holdDelayMs, repeatDelayMs)))
            throw new ArgumentOutOfRangeException(nameof(holdDelayMs));
        this.publish = publish;
        this.requestRelease = requestRelease;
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
                Emit(KeyHelperMessageKind.Tap, context);
                // The app sends policy ahead of time; never ask it synchronously.
                return Volatile.Read(ref stopped) == 0 && context.KeyCode == ChordlKeys.VK_V
                    && (Volatile.Read(ref pastePolicy) & (context.ShiftLane ? 2 : 1)) != 0;
            },
            context => Emit(KeyHelperMessageKind.Hold, context),
            _ => { }, () => 0,
            context => { combo = context; Emit(KeyHelperMessageKind.ComboStarted, context); },
            held => { if (combo is { } context) Emit(KeyHelperMessageKind.ComboEnded, context, held); });
    }

    // This method is INTERNAL to the privileged process, never a socket command.
    public bool HandleKeyEvent(int key, bool down, bool up, bool repeat) =>
        Volatile.Read(ref stopped) == 0
        && processor.HandleKeyEvent(key, down, up, repeat);

    public void SetPastePolicy(int lanes)
    {
        if (lanes is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(lanes));
        Volatile.Write(ref pastePolicy, lanes);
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

    private void Emit(KeyHelperMessageKind kind, ChordlEventContext context, bool held = false)
    {
        lock (publicationGate)
        {
            if (stopped != 0) return;
            // Hold callbacks run on a timer thread. Serialize assignment and
            // enqueue so packet ids follow publication order, including wrap.
            if (++nextEventId == 0) ++nextEventId;
            if (!publish(new(kind, nextEventId, context.KeyCode,
                Flags: (context.ShiftLane ? 1u : 0u) | (held ? 2u : 0u)))) Stop();
        }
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
