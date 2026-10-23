using Chordl;

namespace ZETL;

// The existing Windows/in-process path, behind the same gesture contract as
// the remote helper. Raw events stay between this adapter and its backend.
internal sealed class ZetlLocalGestureSource(
    IKeyboardBackend keyboard, ChordlConfiguration config, Func<uint> clipboardToken, Action<string> log,
    Func<Func<int, bool, bool, bool, bool>, bool>? startBackend = null) : IZetlGestureSource
{
    private ChordlProcessor? processor;
    private int holdDelayMs = (int)config.HoldDelay.TotalMilliseconds;
    private int repeatDelayMs = (int)config.RepeatSuppressionDelay.TotalMilliseconds;
    public string? SetupProblem => keyboard.SetupProblem;

    public bool Start(ZetlGestureCallbacks callbacks)
    {
        if (processor is not null) return false;
        processor = new(config.Actions, config.ConfiguredKeyCodes,
            TimeSpan.FromMilliseconds(repeatDelayMs), TimeSpan.FromMilliseconds(holdDelayMs),
            (key, shift, ctrl, restoreShift) =>
            {
                var name = ChordlKeys.FormatComboName(key, shift);
                _ = keyboard.SendChord(key, shift, ctrl, restoreShift).ContinueWith(task =>
                    log(task.Status == TaskStatus.RanToCompletion && task.Result
                        ? $"Sent synthetic {name}." : $"Failed to send synthetic {name}."), TaskScheduler.Default);
            },
            context => callbacks.Press(context, null), callbacks.Tap,
            context => callbacks.Hold(context, null), log, clipboardToken,
            context => callbacks.Started(context, null), held => callbacks.Ended(null, held, null));
        return startBackend is null ? keyboard.Start(processor.HandleKeyEvent) : startBackend(processor.HandleKeyEvent);
    }

    public void UpdateTiming(int hold, int repeat)
    {
        holdDelayMs = hold;
        repeatDelayMs = repeat;
        if (processor is null) return;
        processor.HoldDelay = TimeSpan.FromMilliseconds(hold);
        processor.RepeatSuppressionDelay = TimeSpan.FromMilliseconds(repeat);
    }

    public Task<bool> SendChord(int key, bool shift, bool ctrl, bool restoreShift) => keyboard.SendChord(key, shift, ctrl, restoreShift);
    public Task<bool> SendPaste() => keyboard.SendPaste();
    public void Dispose() { processor?.Dispose(); keyboard.Dispose(); }
}
