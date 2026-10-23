using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;

namespace ZETL;

// Owns the native tray, its state subscriptions, icon cache and click handling.
// Commands stay shared with the fallback menu window through the host.
internal sealed class ZetlTrayController : IDisposable
{
    private readonly ZetlStateStore store;
    private readonly ZetlShortcutCoordinator coordinator;
    private readonly IReadOnlyList<ZetlMenuCommand> commands;
    private readonly Action openBoard;
    private readonly Action<string> log;
    private readonly TrayIcon trayIcon;
    private DateTime lastTrayClickUtc = DateTime.MinValue;
    private bool disposed;
    private bool shortcutsOff;

    internal TrayIcon Icon => trayIcon;

    public ZetlTrayController(
        ZetlStateStore store,
        ZetlShortcutCoordinator coordinator,
        IReadOnlyList<ZetlMenuCommand> commands,
        Action openBoard,
        Action<string> log)
    {
        this.store = store;
        this.coordinator = coordinator;
        this.commands = commands;
        this.openBoard = openBoard;
        this.log = log;
        trayIcon = CreateTrayIcon();
        store.Changed += OnStoreChanged;
        coordinator.PassThroughChanged += QueueRefresh;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        store.Changed -= OnStoreChanged;
        coordinator.PassThroughChanged -= QueueRefresh;
        trayIcon.IsVisible = false;
        trayIcon.Dispose();
    }

    private void OnStoreChanged(object? sender, EventArgs args) => QueueRefresh();

    // State changes can originate off the UI thread. A queued refresh also
    // checks disposal, so callbacks already posted at shutdown become harmless.
    private void QueueRefresh() => Dispatcher.UIThread.Post(Refresh);

    public void PrepareMenu()
    {
        if (disposed || !OperatingSystem.IsWindows() || trayIcon.Menu is not { } menu) return;
        var started = Stopwatch.GetTimestamp();
        try
        {
            ZetlTrayMenuWarmup.Prepare(menu);
            log($"Tray menu layout prepared in {Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms.");
        }
        catch (Exception ex)
        {
            // This is an optional optimization. Leave the normal tray menu
            // available if platform/theme initialization cannot be prepared.
            log($"Could not prepare tray menu layout: {ex.Message}");
        }
    }

    private TrayIcon CreateTrayIcon()
    {
        var menu = new NativeMenu();
        foreach (var command in commands)
        {
            menu.Items.Add(command.Run is { } run ? Item(command.Label!, run) : new NativeMenuItemSeparator());
        }

        currentTrayState = ComputeTrayState();
        var icon = new TrayIcon
        {
            Icon = TrayIconForState(currentTrayState),
            ToolTipText = TrayTooltip(currentTrayState),
            Menu = menu,
            IsVisible = true
        };
        icon.Clicked += (_, _) => OnTrayIconClicked();
        return icon;
    }

    // Tray icon state, ordered so the most attention-worthy mode wins when the
    // two lanes differ (Replay > PassThrough > Active > Idle).
    private enum TrayIconState
    {
        Idle = 0,
        Active = 1,
        PassThrough = 2,
        Replay = 3
    }

    // White Z over a left-to-right gradient. Idle is a muted grey-periwinkle
    // (solid). Active is solid green. Replay and a held Ctrl+P's pass-through
    // fade green into the status hue (purple for replay, orange for
    // pass-through), so "active" reads on the left while the mode shows on the
    // right.
    private const uint TrayIdleColor = 0x7B779C;
    private const uint TrayActiveColor = 0x2FA565;
    private const uint TrayReplayColor = 0x9B4FD6;
    private const uint TrayPassThroughColor = 0xEE8A2D;

    private readonly Dictionary<TrayIconState, WindowIcon> trayIcons = [];
    private TrayIconState currentTrayState;

    private TrayIconState ComputeTrayState()
    {
        if (shortcutsOff) return TrayIconState.Idle;
        var normal = (int)LaneTrayState(shifted: false);
        var shift = (int)LaneTrayState(shifted: true);
        return (TrayIconState)Math.Max(normal, shift);
    }

    private TrayIconState LaneTrayState(bool shifted)
    {
        if (store.GetActiveProject(shifted) is null)
        {
            return TrayIconState.Idle;
        }

        var bucket = store.GetActiveBucket(shifted);
        if (bucket is null)
        {
            return TrayIconState.Active;
        }

        if (ZetlStateRules.IsReplayBucket(bucket))
        {
            return TrayIconState.Replay;
        }

        // Orange only for pass-through switched on for now; the setting itself
        // is the normal state and doesn't tint the icon.
        return coordinator.IsPassThroughFlipped(shifted) && coordinator.IsPassThroughOn(shifted)
            ? TrayIconState.PassThrough
            : TrayIconState.Active;
    }

    public void Refresh()
    {
        if (disposed)
        {
            return;
        }

        var state = ComputeTrayState();
        var tooltip = TrayTooltip(state);
        if (state == currentTrayState && tooltip == trayIcon.ToolTipText)
        {
            return;
        }

        currentTrayState = state;
        trayIcon.Icon = TrayIconForState(state);
        trayIcon.ToolTipText = tooltip;
    }

    public void SetShortcutsOff(bool value) { shortcutsOff = value; Refresh(); }

    private WindowIcon TrayIconForState(TrayIconState state)
    {
        if (!trayIcons.TryGetValue(state, out var icon))
        {
            icon = state switch
            {
                TrayIconState.Active => CreateTrayWindowIcon(TrayActiveColor, TrayActiveColor),
                TrayIconState.Replay => CreateTrayWindowIcon(TrayActiveColor, TrayReplayColor),
                TrayIconState.PassThrough => CreateTrayWindowIcon(TrayActiveColor, TrayPassThroughColor),
                _ => CreateTrayWindowIcon(TrayIdleColor, TrayIdleColor)
            };
            trayIcons[state] = icon;
        }

        return icon;
    }

    // Grey means no project is armed; the idle-copy setting says whether tapped
    // copies are still being captured (to the Journal) or left alone.
    private string TrayTooltip(TrayIconState state)
    {
        if (shortcutsOff) return "Zetl — shortcuts off; reconnect from the menu";
        return state switch
        {
            TrayIconState.Active => "Zetl — project active",
            TrayIconState.Replay => "Zetl — replay mode",
            TrayIconState.PassThrough => "Zetl — pass-through on for now",
            _ => ZetlIdleCopyCapture.CapturesToJournal(store.Defaults.IdleCopyCapture)
                ? "Zetl — capturing copies to the Journal"
                : "Zetl — not capturing copies"
        };
    }

    // Avalonia's TrayIcon exposes only a single Clicked event, so we time two
    // clicks ourselves: a lone click does nothing (the icon is easy to hit by
    // accident), and a double-click opens the Board. Right-click still shows the
    // menu, which has its own Open Board item.
    private void OnTrayIconClicked()
    {
        HandleClick(DateTime.UtcNow, OperatingSystem.IsWindows()
            ? (int)Win32Interop.GetDoubleClickTime()
            : 500);
    }

    internal void HandleClick(DateTime now, int doubleClickMs)
    {
        if (disposed) return;
        if ((now - lastTrayClickUtc).TotalMilliseconds <= doubleClickMs)
        {
            // Consume the pair so a triple-click isn't read as two double-clicks.
            lastTrayClickUtc = DateTime.MinValue;
            openBoard();
            return;
        }

        lastTrayClickUtc = now;
    }

    private static NativeMenuItem Item(string label, Action action)
    {
        var item = new NativeMenuItem(label);
        item.Click += (_, _) => action();
        return item;
    }

    // Builds the 16x16 tray icon: a white "Z" over a left-to-right gradient from
    // leftColor to rightColor (both 0xRRGGBB). Solid states pass the same color
    // for both ends; mode states fade green into the status hue.
    private static WindowIcon CreateTrayWindowIcon(uint leftColor, uint rightColor) =>
        ZetlGlyphIcon.Create(size: 16, leftColor, rightColor, IsTrayGlyph);

    // A 16px "Z": two horizontal bars joined by a diagonal.
    private static bool IsTrayGlyph(int x, int y) =>
        y is 3 or 12
            ? x is >= 3 and <= 12
            : x + y is >= 14 and <= 16 && y is > 3 and < 12;
}
