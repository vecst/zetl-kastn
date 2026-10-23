namespace ZETL;

/// <summary>
/// Owns pending copy/cut gestures by chord lane. Claiming is atomic with
/// cancellation so the delayed auto-capture path cannot commit the same gesture.
/// </summary>
internal sealed class ZetlPendingShortcutRegistry
{
    private readonly object gate = new();
    private readonly Dictionary<(int KeyCode, bool Shifted, uint ComboId), ZetlPendingShortcut> pending = new();

    public ZetlPendingShortcut Register(
        int keyCode,
        bool shifted,
        uint clipboardSequenceNumber,
        ZetlCaptureOrigin? captureOrigin = null) =>
        Register(
            keyCode,
            shifted,
            clipboardSequenceNumber,
            deferredCaptureOrigin: new Lazy<ZetlCaptureOrigin?>(() => captureOrigin));

    public ZetlPendingShortcut Register(
        int keyCode,
        bool shifted,
        uint clipboardSequenceNumber,
        Lazy<ZetlCaptureOrigin?> deferredCaptureOrigin,
        uint comboId = 0,
        bool requireTapConfirmation = false)
    {
        var shortcut = new ZetlPendingShortcut(
            keyCode,
            shifted,
            clipboardSequenceNumber,
            deferredCaptureOrigin: deferredCaptureOrigin)
        {
            RequiresTapConfirmation = requireTapConfirmation
        };
        lock (gate)
        {
            pending[(keyCode, shifted, comboId)] = shortcut;
            if (pending.Count > 64)
            {
                var oldest = pending.First();
                pending.Remove(oldest.Key);
                oldest.Value.Cancel();
            }
        }

        return shortcut;
    }

    // The key's combo ended without a hold, so its pending copy is a tap. Both
    // lanes: Shift can change while the key is down.
    public void ConfirmTap(int keyCode, uint comboId = 0)
    {
        lock (gate)
        {
            foreach (var key in pending.Keys.Where(key => key.KeyCode == keyCode
                && (comboId == 0 || key.ComboId == comboId)).ToArray())
            {
                pending[key].ConfirmTap();
                pending.Remove(key);
            }
        }
    }

    public ZetlPendingShortcut? Claim(int keyCode, bool shifted, uint comboId = 0)
    {
        lock (gate)
        {
            ZetlPendingShortcut? result = null;
            foreach (var key in pending.Keys.Where(key => key.KeyCode == keyCode
                && (comboId == 0 ? key.Shifted == shifted && key.ComboId == 0 : key.ComboId == comboId)).ToArray())
            {
                var shortcut = pending[key];
                pending.Remove(key);
                shortcut.Cancel();
                result ??= shortcut;
            }
            return result;
        }
    }
}

internal sealed class ZetlPendingShortcut
{
    private readonly object gate = new();
    private ZetlClipboardCaptureSnapshot? observedClipboardContent;
    private bool cancelled;
    private readonly Lazy<ZetlCaptureOrigin?> captureOrigin;
    private readonly TaskCompletionSource tapConfirmed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource observationSettled = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ZetlPendingShortcut(
        int keyCode,
        bool shiftLane,
        uint clipboardSequenceNumber,
        ZetlCaptureOrigin? captureOrigin = null)
        : this(
            keyCode,
            shiftLane,
            clipboardSequenceNumber,
            deferredCaptureOrigin: new Lazy<ZetlCaptureOrigin?>(() => captureOrigin))
    {
    }

    // The origin is resolved on first use, off the keyboard hook thread.
    public ZetlPendingShortcut(
        int keyCode,
        bool shiftLane,
        uint clipboardSequenceNumber,
        Lazy<ZetlCaptureOrigin?> deferredCaptureOrigin)
    {
        KeyCode = keyCode;
        ShiftLane = shiftLane;
        ClipboardSequenceNumber = clipboardSequenceNumber;
        captureOrigin = deferredCaptureOrigin;
    }

    public int KeyCode { get; }
    public bool RequiresTapConfirmation { get; init; }

    public bool ShiftLane { get; }

    public uint ClipboardSequenceNumber { get; }

    public ZetlCaptureOrigin? CaptureOrigin => captureOrigin.Value;

    public string? ObservedClipboardText
    {
        get
        {
            lock (gate)
            {
                return observedClipboardContent?.Text;
            }
        }
    }

    public ZetlClipboardImage? ObservedClipboardImage
    {
        get
        {
            lock (gate)
            {
                return observedClipboardContent?.Image;
            }
        }
    }

    public string? ObservedClipboardHtml
    {
        get
        {
            lock (gate)
            {
                return observedClipboardContent?.Html;
            }
        }
    }

    public IReadOnlyList<ZetlClipboardFormatData>? ObservedReplayFormats
    {
        get
        {
            lock (gate)
            {
                return observedClipboardContent?.ReplayFormats;
            }
        }
    }

    public bool Cancelled
    {
        get
        {
            lock (gate)
            {
                return cancelled;
            }
        }
    }

    /// <summary>Completes when the key came up before the hold threshold.</summary>
    public Task TapConfirmed => tapConfirmed.Task;

    public void ConfirmTap() => tapConfirmed.TrySetResult();

    /// <summary>Completes when the press's clipboard read found the copy or gave up.</summary>
    public Task ObservationSettled => observationSettled.Task;

    public void SettleObservation() => observationSettled.TrySetResult();

    public void Cancel()
    {
        lock (gate)
        {
            cancelled = true;
        }
        tapConfirmed.TrySetResult();
    }

    public ZetlClipboardCaptureSnapshot? GetObservedClipboardContent()
    {
        lock (gate)
        {
            return observedClipboardContent;
        }
    }

    public void SetObservedClipboardContent(ZetlClipboardCaptureSnapshot content)
    {
        lock (gate)
        {
            observedClipboardContent = content;
        }
    }

    public void SetObservedClipboardContent(
        string? text,
        ZetlClipboardImage? image,
        string? html = null,
        IReadOnlyList<ZetlClipboardFormatData>? replayFormats = null)
    {
        lock (gate)
        {
            observedClipboardContent = new ZetlClipboardCaptureSnapshot(
                ClipboardSequenceNumber,
                text,
                html,
                replayFormats,
                image);
        }
    }
}
