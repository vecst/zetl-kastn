using System.Reflection;
using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Chordl;
using ZETL.Contracts;

namespace ZETL;

internal sealed class ZetlAvaloniaHost : IZetlDispatcher, IDisposable
{
    private const string AllowInjectedInputArgument = "--allow-injected-input-for-testing";
    private const int MaxUndoActions = 100;
    // A key event slower than this is logged on its own, not just summarized.
    private const double SlowKeyEventMs = 2;
    private static readonly TimeSpan LatencySummaryInterval = TimeSpan.FromMinutes(10);

    // The released guide, so it matches what people installed.
    private static readonly Uri LinuxSetupGuide = new("https://github.com/vecst/zetl-kastn/blob/release-candidate/docs/linux-setup.md");

    private readonly IClassicDesktopStyleApplicationLifetime desktop;
    private readonly ZetlStateStore store;
    private readonly ZetlProjectService projectService;
    private readonly ZetlIpcServer ipcServer;
    private readonly ZetlAppSettingsStore settingsStore;
    private readonly ZetlStartAtLogin startAtLogin = ZetlStartAtLogin.ForThisProcess();
    private readonly ZetlThemeStore themeStore;
    private readonly ZetlTemplateStore templateStore;
    private readonly ZetlActivityLogBuffer activityLog = new();
    private readonly AvaloniaNotificationService notifications;
    private readonly ZetlUndoStack undoStack = new(MaxUndoActions);
    private readonly DispatcherTimer logFlushTimer;
    // Ends pass-through flips that have gone quiet, so the tray stops showing them.
    private readonly DispatcherTimer passThroughTimer;
    // Baseline timings for the key path and the hold path, summarized into the
    // diagnostics log (see docs/hold-routing-discussion.md, Latency).
    private readonly ZetlLatencyStats keyEventLatency = new("key event");
    private readonly ZetlLatencyStats holdLatency = new("hold to popup");
    private readonly DispatcherTimer latencySummaryTimer;
    private readonly IZetlGestureSource gestures;
    private readonly IClipboard clipboard;
    private readonly IImageUrlResolver imageUrlResolver;
    private readonly ZetlShortcutCoordinator coordinator;
    // Between Chordl and Zetl: turns each press, tap, and hold into an action.
    private readonly ZetlGestureRouter router;
    private readonly ZetlHoldIndicator holdIndicator = new();
    private readonly HashSet<int> configuredKeyCodes = [];
    // While the hold lab is open Zetl stands down and Ctrl+C presses are timed.
    // Written on the UI thread, read on the keyboard hook thread.
    // Set while the hold lab or the tutorial is measuring the user's presses:
    // Zetl stands down and each plain Ctrl+C press is timed for it instead.
    private volatile IZetlPressMeasurer? measurer;
    private ZetlHoldLabWindow? holdLab;
    private ZetlTutorialWindow? tutorial;
    // The combo in progress, stamped on the hook thread when it starts.
    private long comboStartedAt;
    private ChordlEventContext? comboContext;
    private readonly ZetlTrayController tray;
    private readonly ZetlThemeManager themeManager;
    private readonly ICaptureOriginProvider captureOriginProvider;
    private readonly ZetlControlServer controlServer;
    private ZetlMenuWindow? menuWindow;
    // Set when the keyboard couldn't be taken at startup; the tour then skips
    // hold practice instead of waiting for holds that can't happen.
    private bool shortcutsOff;
    private bool helperWasConnected, reconnecting;
    private readonly object shortcutTargetsGate = new();
    private readonly Dictionary<int, object?> shortcutTargets = [];
    private readonly ZetlDiagnosticLog diagnostics = new();
    private readonly string? kastnPath;
    private readonly string? ipcPipeName;
    private readonly ZetlPopupCoordinator popups;
    private bool disposed;

    public ZetlAvaloniaHost(
        Application application,
        IClassicDesktopStyleApplicationLifetime desktop,
        string? dataDirectory = null,
        IZetlGestureSource? gestureSource = null)
    {
        this.desktop = desktop;
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        store = dataDirectory is null
            ? new ZetlStateStore(log: Log)
            : new ZetlStateStore(Path.Combine(dataDirectory, "state.json"), log: Log);
        projectService = new ZetlProjectService(store, log: Log);
        var pipeName = Program.StartupArgs
            .FirstOrDefault(arg => arg.StartsWith(
                "--ipc-pipe=",
                StringComparison.OrdinalIgnoreCase))
            ?["--ipc-pipe=".Length..];
        ipcPipeName = pipeName;
        ipcServer = new ZetlIpcServer(projectService, pipeName, Log);
        kastnPath = Program.StartupArgs
            .FirstOrDefault(arg => arg.StartsWith(
                "--kastn-path=",
                StringComparison.OrdinalIgnoreCase))
            ?["--kastn-path=".Length..];
        settingsStore = new ZetlAppSettingsStore(
            dataDirectory is null
                ? null
                : Path.Combine(dataDirectory, "settings.json"),
            Log);
        themeStore = new ZetlThemeStore(dataDirectory is null
            ? null
            : Path.Combine(dataDirectory, "themes"));
        templateStore = new ZetlTemplateStore(
            dataDirectory is null ? null : Path.Combine(dataDirectory, "templates"),
            Log);
        var diagnosticLogPath = Path.Combine(
            dataDirectory
                ?? Path.Combine(
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.ApplicationData),
                    "Zetl"),
            "diagnostics.log");
        ZetlTrace.EnableIfFlagged(Path.GetDirectoryName(diagnosticLogPath)!);
        diagnostics.Start(diagnosticLogPath);
        popups = new ZetlPopupCoordinator(Log);
        captureOriginProvider = new WindowsCaptureOriginProvider();

        themeManager = new ZetlThemeManager(application);
        themeManager.Apply(
            themeStore.Resolve(settingsStore.Settings.ThemeId),
            settingsStore.Settings.ThemeVariant);

        var requestedInjectedInputForTesting = Program.StartupArgs.Contains(
            AllowInjectedInputArgument,
            StringComparer.OrdinalIgnoreCase);
        var allowInjectedInputForTesting = requestedInjectedInputForTesting
            && !string.IsNullOrWhiteSpace(dataDirectory);

        notifications = new AvaloniaNotificationService(activityLog, Log);
        controlServer = new ZetlControlServer(OnControlRequest, Log);
        clipboard = ZetlPlatformServices.CreateClipboard(Log);
        imageUrlResolver = new ZetlImageUrlResolver(Log,
            () => TimeSpan.FromSeconds(settingsStore.Settings.DownloadTimeoutSeconds));
        var config = LoadChordlConfiguration(out var configMessage);
        configuredKeyCodes.UnionWith(config.ConfiguredKeyCodes);
        if (gestureSource is null)
        {
            gestureSource = ZetlPlatformServices.CreateGestures(config, clipboard, Log, allowInjectedInputForTesting,
                handle => (key, down, up, repeat) => TimedHandleKeyEvent(handle, key, down, up, repeat));
        }
        gestures = gestureSource;
        coordinator = new ZetlShortcutCoordinator(
            store,
            gestures,
            clipboard,
            this,
            new SystemZetlDelay(),
            notifications,
            undoStack,
            () => settingsStore.Settings,
            Log,
            imageUrlResolver);
        router = new ZetlGestureRouter(
            ZetlGestureRules.Defaults,
            ZetlShellFileView.HasFocus,
            () => (ZetlOwnWindow)ZetlWindowTag.ReadForeground());
        coordinator.RegisterActions(router);
        gestures.SetContextProvider(CaptureHelperPolicy);
        coordinator.CaptureCompleted += (_, capture) =>
        {
            if (Dispatcher.UIThread.CheckAccess()) popups.RecordCapture(capture);
            else Dispatcher.UIThread.Post(() => popups.RecordCapture(capture));
        };

        ApplySettings();
        try
        {
            if (startAtLogin.RepairIfMoved())
            {
                Log("Start at login now points at this copy of Zetl; the previous one is gone.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or System.Security.SecurityException)
        {
            Log($"Start at login could not be checked: {ex.Message}");
        }

        store.ConsolidateDefaultProject();
        store.ConsolidateDefaultProject(shifted: true);
        store.ClearActiveProject();
        store.ClearActiveProject(shifted: true);

        tray = new ZetlTrayController(store, coordinator, MenuCommands(),
            () => ShowBoard(shifted: false), Log);
        passThroughTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        passThroughTimer.Tick += (_, _) => coordinator.ExpirePassThroughFlips();
        passThroughTimer.Start();
        // Announce projects created through the project service — notably a template
        // used in Kastn, which creates and activates the project in Zetl over IPC —
        // so the user sees Zetl is now armed with it (ready to capture or replay).
        projectService.ProjectChanged += OnProjectServiceProjectChanged;
        logFlushTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(settingsStore.Settings.EffectiveLogFlushIntervalMs)
        };
        logFlushTimer.Tick += (_, _) => FlushLogNotes();
        logFlushTimer.Start();
        latencySummaryTimer = new DispatcherTimer { Interval = LatencySummaryInterval };
        latencySummaryTimer.Tick += (_, _) => LogLatencySummaries();
        latencySummaryTimer.Start();
        ipcServer.Start();
        controlServer.Start();

        // The log's per-line stamps carry no date, so mark each start with one.
        // The build's version, with its commit, so a log or crash report names
        // exactly which build it came from.
        var version = typeof(ZetlAvaloniaHost).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "unknown";
        Log($"Zetl {version} started {DateTime.Now:yyyy-MM-dd HH:mm:ss}.");
        Log(configMessage);
        if (allowInjectedInputForTesting)
        {
            Log(
                "Injected keyboard events are enabled for testing; "
                + "Zetl replay events remain ignored.");
        }
        else if (requestedInjectedInputForTesting)
        {
            Log(
                "Ignoring --allow-injected-input-for-testing because it requires "
                + "--data-dir.");
        }

        if (!gestures.Start(new(OnComboStarted, OnPhysicalShortcutPassedThrough,
            context => measurer is null && router.OnTap(context), OnHoldDetected, OnComboEnded,
            context =>
            {
                if (measurer is null && router.Resolve(ZetlGestureKind.Tap, context.KeyCode) == ZetlGestureActions.PasteQueue)
                    coordinator.ObserveNativePaste(context);
            }, context =>
            {
                coordinator.CancelPending(context.KeyCode, context.ShiftLane, context.ComboId);
                Dispatcher.UIThread.Post(() => holdIndicator.End(false));
            }, (_, held) => Dispatcher.UIThread.Post(() => holdIndicator.End(held)), OnHelperDisconnected, OnHelperRestored)))
        {
            shortcutsOff = true;
            var problem = gestures.SetupProblem ?? (OperatingSystem.IsWindows()
                ? "Zetl couldn't install its keyboard hook. Restarting Zetl usually fixes this."
                : "Zetl couldn't take the keyboard. The diagnostics log names the keyboard and what access is missing.");
            Log($"Shortcuts are off: {problem}");
            // Without shortcuts Zetl can do nothing, so it says why and quits;
            // the tour waits for a launch where its holds can land.
            Dispatcher.UIThread.Post(() => ZetlAsync.RunLogged(async () =>
            {
                await ShowUntilClosedAsync(new ZetlMessageWindow(
                    "Zetl's shortcuts are off",
                    problem,
                    OperatingSystem.IsLinux() ? ("Open setup guide", LinuxSetupGuide) : null));
                RequestQuit();
            }, "shortcuts-off notice", Log));
        }
        else
        {
            helperWasConnected = true;
            Log($"Loaded {config.Actions.Count} Chordl definitions.");
        }

        Dispatcher.UIThread.Post(ShowFirstRunIfNeeded);
        Dispatcher.UIThread.Post(tray.PrepareMenu, DispatcherPriority.Background);
    }

    public void Post(Action action)
    {
        Dispatcher.UIThread.Post(action);
    }

    public void Log(string message)
    {
        diagnostics.Log(message);
    }

    public void OpenBoard()
    {
        ShowBoard(shifted: false);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        ipcServer.Dispose();
        controlServer.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(1));
        popups.StopWatching();
        logFlushTimer.Stop();
        passThroughTimer.Stop();
        latencySummaryTimer.Stop();
        LogLatencySummaries();
        FlushLogNotes();
        popups.Dispose();

        tray.Dispose();
        notifications.Dispose();
        gestures.Dispose();
        (clipboard as IDisposable)?.Dispose();
        diagnostics.Dispose();
    }

    // Zetl's menu, shared by the tray icon and the menu window that opening Zetl
    // again shows (the way in on desktops without tray icons).
    private IReadOnlyList<ZetlMenuCommand> MenuCommands() =>
    [
        new("Open Board", () => ShowBoard(shifted: false)),
        new("Open Shift Board", () => ShowBoard(shifted: true)),
        new("New Project", () => _ = ShowProjectSetupAsync()),
        new("Take the Tour", () => _ = ShowTutorialAsync()),
        new("Measure My Taps and Holds", () => _ = ShowHoldLabAsync()),
        new("Notification History", notifications.ShowHistory),
        new("Clear Notification History", notifications.ClearHistory),
        new("Pass-through On/Off for Now", () => coordinator.TogglePassThrough(shifted: false)),
        new("Settings", () => _ = ShowSettingsAsync()),
        .. gestures is ZetlReconnectableGestureSource
            ? new[] { new ZetlMenuCommand("Reconnect Shortcuts", () => _ = ReconnectShortcutsAsync()) } : [],
        ZetlMenuCommand.Separator,
        // Unified tray: launch Kastn when it is not running, or focus/restore it
        // when it is hidden after window close.
        new("Open Kastn", OpenKastn),
        ZetlMenuCommand.Separator,
        new("Quit", RequestQuit),
    ];

    private void OnHelperDisconnected(string problem) => Dispatcher.UIThread.Post(() =>
    {
        if (disposed || !helperWasConnected || gestures.SetupProblem is null) return;
        shortcutsOff = true;
        tray.SetShortcutsOff(true);
        holdIndicator.End(false);
        Log($"Shortcuts are off: {problem}");
        notifications.Show(gestures is ZetlReconnectableGestureSource { WaitingForUnlock: true }
            ? "Shortcuts paused. They'll return when the desktop is awake and unlocked."
            : "Shortcuts are off. Open Zetl's menu and choose Reconnect Shortcuts when you're ready.");
    });

    private void OnHelperRestored() => Dispatcher.UIThread.Post(() =>
    {
        if (disposed || gestures.SetupProblem is not null) return;
        shortcutsOff = false;
        helperWasConnected = true;
        tray.SetShortcutsOff(false);
        Log("Shortcuts restored after desktop wake/unlock.");
    });

    private async Task ReconnectShortcutsAsync()
    {
        if (reconnecting || gestures is not ZetlReconnectableGestureSource source) return;
        reconnecting = true;
        helperWasConnected = false;
        try
        {
            var connected = await source.ReconnectAsync();
            if (disposed) return;
            shortcutsOff = !connected;
            tray.SetShortcutsOff(!connected);
            helperWasConnected = connected;
            if (connected) notifications.Show("Shortcuts reconnected.");
            else await ShowUntilClosedAsync(new ZetlMessageWindow("Zetl's shortcuts are off",
                source.SetupProblem ?? "The helper is unavailable. Check the system helper, then reconnect shortcuts.",
                ("Open setup guide", LinuxSetupGuide)));
        }
        finally { reconnecting = false; }
    }

    private void OnControlRequest(string command)
    {
        if (command == ZetlControlChannel.ShowMenuCommand)
        {
            Log("Zetl was opened again; showing its menu.");
            Dispatcher.UIThread.Post(ShowMenuWindow);
        }
    }

    private void ShowMenuWindow()
    {
        if (menuWindow is { } open)
        {
            ZetlWindowActivation.Show(open, log: Log);
            return;
        }

        var window = new ZetlMenuWindow(MenuCommands()) { DismissOnDeactivate = true };
        menuWindow = window;
        popups.Show(window, target: null, "Menu", () => menuWindow = null);
    }

    // Open Kastn from the tray: focus/restore a connected Kastn, including one
    // hidden after window close, over the control pipe, or launch it when none is
    // running.
    private async void OpenKastn()
    {
        if (ipcServer.HasClient("Kastn"))
        {
            // Before any await: the tray click gave Zetl the foreground right.
            ZetlForegroundHandoff.AllowProcessesNamed("Kastn");
            try
            {
                await KastnControlChannel.ActivateAsync(null);
                return;
            }
            catch (Exception ex)
            {
                // Kastn may have vanished between the check and the signal; fall
                // through to launching a fresh instance.
                Log($"Show Kastn failed ({ex.GetType().Name}): {ex.Message}");
            }
        }

        try
        {
            ZetlKastnLauncher.Launch(explicitPath: kastnPath, pipeName: ipcPipeName);
            Log("Launched Kastn from the tray.");
        }
        catch (Exception ex)
        {
            Log($"Open Kastn failed ({ex.GetType().Name}): {ex.Message}");
            notifications.Show($"Could not open Kastn: {ex.Message}");
        }
    }

    // Coordinated quit. With no Kastn connected, Zetl just shuts down. With Kastn
    // connected, Zetl asks it to close too. Kastn raises itself for confirmation,
    // and a cancel there aborts Zetl's quit, so closing Zetl no longer silently
    // relaunches because Kastn was still open. A Quit while Kastn is still
    // deciding waits on that same decision (see ZetlQuitCoordinator).
    private void RequestQuit()
    {
        if (disposed)
        {
            return;
        }

        quitCoordinator ??= new ZetlQuitCoordinator(
            () => ipcServer.HasClient("Kastn"),
            () => KastnControlChannel.RequestShutdownAsync(),
            () => desktop.Shutdown(),
            Log);
        if (quitCoordinator.IsWaitingOnKastn)
        {
            notifications.Show("Kastn is asking about unsaved changes. Answer it there to finish quitting.");
        }

        // Kastn raises its confirmation for this quit; let it take the focus
        // that the tray click gave Zetl.
        ZetlForegroundHandoff.AllowProcessesNamed("Kastn");

        ZetlAsync.RunLogged(quitCoordinator.RequestAsync, "quit", Log);
    }

    private ZetlQuitCoordinator? quitCoordinator;

    // The keyboard hook's call into Chordl, timed. This is the path that must
    // stay instant, so recording is a few interlocked operations and only an
    // unusually slow event is logged individually.
    private bool TimedHandleKeyEvent(Func<int, bool, bool, bool, bool> handle,
        int virtualKey, bool keyDown, bool keyUp, bool isRepeat)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            // Trace only the keys Chordl handles plus the modifiers, so ordinary
            // typing is neither slowed nor written down.
            if (ZetlTrace.Enabled
                && (configuredKeyCodes.Contains(virtualKey)
                    || ChordlKeys.IsControlKey(virtualKey)
                    || ChordlKeys.IsShiftKey(virtualKey)))
            {
                ZetlTrace.Write($"key vk=0x{virtualKey:X2} {(keyDown ? "down" : "up")}{(isRepeat ? " repeat" : "")} begin");
                var handled = handle(virtualKey, keyDown, keyUp, isRepeat);
                ZetlTrace.Write($"key vk=0x{virtualKey:X2} end handled={handled}");
                return handled;
            }

            return handle(virtualKey, keyDown, keyUp, isRepeat);
        }
        finally
        {
            var elapsed = Stopwatch.GetTimestamp() - started;
            keyEventLatency.Record(elapsed);
            var milliseconds = ZetlLatencyStats.ToMilliseconds(elapsed);
            if (milliseconds >= SlowKeyEventMs)
            {
                Log($"Slow key event: {milliseconds:0.00} ms (vk=0x{virtualKey:X2}, {(keyDown ? "down" : "up")}).");
            }
        }
    }

    private void LogLatencySummaries()
    {
        foreach (var stats in new[] { keyEventLatency, holdLatency })
        {
            if (stats.TakeSummary() is { } summary)
            {
                Log($"Latency {DateTime.Now:yyyy-MM-dd} {summary}.");
            }
        }
    }

    // Chordl's combo lifetime, for the hold indicator. These run on the keyboard
    // hook thread under Chordl's lock, so they only stamp the time and post.
    private void OnComboStarted(ChordlEventContext context, TimeSpan? holdDelay = null)
    {
        var started = context.StartedAt > 0 ? context.StartedAt : Stopwatch.GetTimestamp();
        comboStartedAt = started;
        comboContext = context;
        if (measurer is not null)
        {
            // The indicator would nudge measured holds toward the threshold.
            return;
        }

        Dispatcher.UIThread.Post(() => holdIndicator.Start(
            context.Name,
            started,
            holdDelay ?? TimeSpan.FromMilliseconds(settingsStore.Settings.HoldDelayMs),
            HoldActionLabel(context)));
    }

    private void OnComboEnded(ChordlEventContext? endedContext, bool held, TimeSpan? duration)
    {
        if (endedContext is not null) comboContext = endedContext;
        if (!held && comboContext is { } ended)
        {
            coordinator.ConfirmTap(ended);
        }

        if (measurer is { } timing)
        {
            // Time plain Ctrl+C presses, key down to release, for the measurer.
            if (comboContext is { KeyCode: ChordlKeys.VK_C, ShiftLane: false })
            {
                var pressed = (duration ?? Stopwatch.GetElapsedTime(comboStartedAt)).TotalMilliseconds;
                Dispatcher.UIThread.Post(() => timing.RecordPress(pressed));
            }

            return;
        }

        Dispatcher.UIThread.Post(() => holdIndicator.End(held));
    }

    // The hold lab: Zetl's actions pause while it is open so the user's own
    // taps and holds can be measured, then it can apply a new hold delay.
    private async Task ShowHoldLabAsync()
    {
        if (holdLab is { } open)
        {
            ZetlWindowActivation.Show(open);
            return;
        }

        var lab = new ZetlHoldLabWindow(settingsStore.Settings.HoldDelayMs, ApplyHoldDelay, Log);
        holdLab = lab;
        SetMeasurer(lab.Panel);
        try
        {
            await ShowUntilClosedAsync(lab);
        }
        finally
        {
            holdLab = null;
            if (measurer == lab.Panel)
            {
                SetMeasurer(null);
            }
        }
    }

    private void ApplyHoldDelay(int milliseconds)
    {
        settingsStore.Settings.HoldDelayMs = milliseconds;
        settingsStore.Save();
        ApplySettings();
        notifications.Show($"Hold threshold set to {milliseconds} ms.");
    }

    // The guided tour. It measures through the same stand-down as the lab and
    // hears about saved notes, pasted-back cuts, and the like from TellTutorial.
    private async Task ShowTutorialAsync()
    {
        if (tutorial is { } open)
        {
            ZetlWindowActivation.Show(open);
            return;
        }

        var window = new ZetlTutorialWindow(new ZetlTutorialHost(
            settingsStore.Settings.HoldDelayMs,
            settingsStore.Settings.HoldIndicatorStyle,
            ApplyHoldDelay,
            style =>
            {
                settingsStore.Settings.HoldIndicatorStyle = style;
                settingsStore.Save();
                ApplySettings();
            },
            SetMeasurer,
            () =>
            {
                settingsStore.Settings.TutorialState = ZetlTutorialState.Completed;
                settingsStore.Save();
            },
            Log));
        tutorial = window;
        try
        {
            await ShowUntilClosedAsync(window);
        }
        finally
        {
            tutorial = null;
            SetMeasurer(null);
            // Closing before the last hold counts as skipping, unless an
            // earlier run already completed it. Either way first run is over.
            if (settingsStore.Settings.TutorialState != ZetlTutorialState.Completed)
            {
                settingsStore.Settings.TutorialState = ZetlTutorialState.Skipped;
            }

            Log($"Tutorial closed: {settingsStore.Settings.TutorialState}.");
            settingsStore.MarkFirstRunSeen();
        }
    }

    private void TellTutorial(ZetlTutorialSignal signal) =>
        Dispatcher.UIThread.Post(() => tutorial?.OnSignal(signal));

    // What holding this chord would do, or null when it would do nothing.
    private string? HoldActionLabel(ChordlEventContext context)
    {
        var actionId = router.Resolve(ZetlGestureKind.Hold, context.KeyCode);
        return actionId == ZetlGestureActions.Native
            ? null
            : ZetlGestureActions.ChoicesFor(ZetlGestureKind.Hold)
                .FirstOrDefault(choice => choice.Id == actionId)?.Label;
    }

    private void SetMeasurer(IZetlPressMeasurer? value)
    {
        measurer = value;
        gestures.RefreshContext();
    }

    private ZetlHelperPolicy CaptureHelperPolicy()
    {
        var detail = settingsStore.Settings.CaptureOriginDetail;
        var originTarget = captureOriginProvider.CaptureTarget(detail);
        var origin = new Lazy<ZetlCaptureOrigin?>(() => originTarget is null ? null
            : captureOriginProvider.Describe(originTarget, detail));
        var canIntercept = measurer is null
            && router.Resolve(ZetlGestureKind.Tap, ChordlKeys.VK_V) == ZetlGestureActions.PasteQueue;
        var lanes = canIntercept ? (coordinator.NeedsPasteInterception(false) ? 1 : 0)
            | (coordinator.NeedsPasteInterception(true) ? 2 : 0) : 0;
        return new(new(clipboard.GetChangeToken(), origin, ZetlForegroundService.CaptureTarget()), lanes, measurer is not null);
    }

    private void OnHoldDetected(ChordlEventContext context, ZetlGestureCaptureContext? capture = null)
    {
        if (measurer is not null)
        {
            // Measuring: cancel the copy's pending auto-capture, open nothing.
            coordinator.ClaimPendingForHold(context);
            return;
        }

        var holdStarted = Stopwatch.GetTimestamp();
        Dispatcher.UIThread.Post(holdIndicator.Complete);
        var pending = coordinator.ClaimPendingForHold(context);
        var target = capture is not null ? capture.ForegroundTarget
            : TakeShortcutTarget(context.KeyCode) ?? ZetlForegroundService.CaptureTarget();
        Log($"{context.Name} hold target: {ZetlForegroundService.DescribeTarget(target)}.");
        Dispatcher.UIThread.Post(() => ZetlAsync.RunLogged(
            () => HandleHoldAsync(context, target, pending, holdStarted),
            "hold action",
            Log));
    }

    private void OnPhysicalShortcutPassedThrough(ChordlEventContext context, ZetlGestureCaptureContext? capture = null)
    {
        if (measurer is not null)
        {
            // Measuring: the copy goes through natively and is never captured.
            return;
        }

        if (context.KeyCode is ChordlKeys.VK_C or ChordlKeys.VK_X)
        {
            // Only cheap facts are read here on the hook thread; the origin's
            // application name resolves later, when a capture first needs it.
            var detail = settingsStore.Settings.CaptureOriginDetail;
            ZetlTrace.Write("press: capture target begin");
            var originTarget = capture is null ? captureOriginProvider.CaptureTarget(detail) : null;
            ZetlTrace.Write("press: capture target end");
            var captureOrigin = capture?.Origin ?? new Lazy<ZetlCaptureOrigin?>(() => originTarget is null
                ? null
                : captureOriginProvider.Describe(originTarget, detail));
            var target = capture is null ? ZetlForegroundService.CaptureTarget() : capture.ForegroundTarget;
            if (capture is null)
            {
                lock (shortcutTargetsGate) shortcutTargets[context.KeyCode] = target;
            }

            Log($"{context.Name} keydown target: {ZetlForegroundService.DescribeTarget(target)}.");
            ZetlTrace.Write("press: router begin");
            ZetlAsync.RunLogged(
                () => router.OnPressAsync(context, captureOrigin),
                "physical shortcut pass-through",
                Log);
            return;
        }

        ZetlAsync.RunLogged(
            () => router.OnPressAsync(context),
            "physical shortcut pass-through",
            Log);
    }

    private object? TakeShortcutTarget(int keyCode)
    {
        lock (shortcutTargetsGate)
        {
            if (!shortcutTargets.Remove(keyCode, out var target))
            {
                return null;
            }

            return target;
        }
    }

    private async Task HandleHoldAsync(
        ChordlEventContext context,
        object? target,
        ZetlPendingShortcut? pending,
        long holdStarted)
    {
        var request = await router.OnHoldAsync(context, pending);
        switch (request)
        {
            case ZetlBoardRequest board:
                ShowBoard(board.Shifted, target);
                break;
            case ZetlNoteCaptureRequest note:
                ShowNoteCapture(note, target);
                break;
            case ZetlCompileRequest compile:
                ShowCompile(compile, target);
                break;
            case ZetlTemplatePickerRequest picker:
                ShowTemplatePicker(picker, target);
                break;
        }

        holdLatency.Record(Stopwatch.GetTimestamp() - holdStarted);
    }

    // Zetl's quick template access: a held Ctrl+T lets the user start a fresh
    // project from a template, opening on capture templates with a switcher for
    // consumable ones.
    private void ShowTemplatePicker(ZetlTemplatePickerRequest request, object? target)
    {
        var templates = templateStore.LoadAll();
        if (templates.Count == 0)
        {
            // Built-ins always ship some, so this is rare.
            notifications.Show("No templates yet. Create one in Kastn.");
            return;
        }

        var window = new TemplatePickerWindow(templates, settingsStore.Settings.LastTemplateId)
        {
            ShowInTaskbar = false,
            DismissOnDeactivate = target is not null
        };
        popups.Show(window, target, "Template picker", () =>
        {
            if (window.SelectedTemplate is { } template)
            {
                CreateProjectFromTemplate(
                    template,
                    $"{template.Name} {DateTime.Now:yyyy-MM-dd HH:mm}",
                    request.Shifted);
            }
        });
    }

    private void ShowBoard(bool shifted, object? target = null)
    {
        popups.ShowBoard(shifted, target, () => new BoardWindow(
            store, shifted, templateStore, OpenInKastn, CreateProjectFromTemplate));
        TellTutorial(ZetlTutorialSignal.BoardOpened);
    }

    private void OpenInKastn(string projectId)
    {
        try
        {
            ZetlKastnLauncher.Launch(projectId, kastnPath, ipcPipeName);
            Log($"Opened project {projectId} in Kastn.");
        }
        catch (Exception ex)
        {
            Log($"Open in Kastn failed ({ex.GetType().Name}): {ex.Message}");
            notifications.Show($"Could not open Kastn: {ex.Message}");
        }
    }

    private void ShowNoteCapture(
        ZetlNoteCaptureRequest request,
        object? target)
    {
        var window = new NoteCaptureWindow(
            store,
            request.Project,
            request.PreferredBucket,
            request.Text,
            projectWasActive: request.ProjectWasActive,
            activateByDefault: request.StartProjectDefault,
            image: request.Image)
        {
            ShowInTaskbar = false,
            DismissOnDeactivate = target is not null
        };
        popups.Show(window, target, "Capture", () =>
        {
            Log(
                "Capture popup closed: "
                + $"saved={window.Saved}, "
                + $"deactivate={window.ClosedByDeactivate}.");
            var outcome = coordinator.CompleteNoteCapture(
                request,
                new ZetlNoteCaptureResult(
                    window.Saved,
                    window.NoteText,
                    window.StartProject,
                    window.CreateNewProject,
                    window.ProjectName,
                    window.SelectedBucketName,
                    window.SelectedBucket,
                    window.SelectedProject,
                    window.NewProjectBuckets));
            if (window.Saved)
            {
                TellTutorial(string.Equals(request.Source, "cut", StringComparison.OrdinalIgnoreCase)
                    ? ZetlTutorialSignal.QuickNoteSaved
                    : ZetlTutorialSignal.CaptureSaved);
            }

            if (!window.ClosedByDeactivate)
            {
                ZetlForegroundService.RestoreTarget(target, Log);
                if (outcome == ZetlNoteCaptureOutcome.PasteCutBack)
                {
                    ZetlAsync.RunLogged(
                        async () =>
                        {
                            await coordinator.PasteCutBackAsync();
                            TellTutorial(ZetlTutorialSignal.CutPastedBack);
                        },
                        "paste cut back",
                        Log);
                }
            }
        });
    }

    private void ShowCompile(
        ZetlCompileRequest request,
        object? target)
    {
        var window = new CompileWindow(
            store,
            request.Project,
            request.BucketScope,
            settingsStore.Settings.ComposeCtrlEnterPastes,
            settingsStore.Settings.ComposeHeadings)
        {
            ShowInTaskbar = false,
            DismissOnDeactivate = target is not null
        };
        popups.Show(window, target, "Compose", () =>
        {
            if (window.Headings != settingsStore.Settings.ComposeHeadings)
            {
                settingsStore.Settings.ComposeHeadings = window.Headings;
                settingsStore.Save();
            }

            Log(
                "Compose popup closed: "
                + $"saved={window.Saved}, "
                + $"deactivate={window.ClosedByDeactivate}.");
            var outcome = coordinator.CompleteCompile(request, window.Result);
            if (outcome == ZetlCompileOutcome.PasteNow)
            {
                ZetlForegroundService.RestoreTarget(target, Log);
                ZetlAsync.RunLogged(
                    async () =>
                    {
                        await coordinator.PasteCompiledTextAsync();
                        TellTutorial(ZetlTutorialSignal.CompilePasted);
                    },
                    "paste compiled text",
                    Log);
            }
            else if (!window.ClosedByDeactivate)
            {
                ZetlForegroundService.RestoreTarget(target, Log);
            }
        });
    }

    private async Task ShowProjectSetupAsync()
    {
        var window = new ProjectSetupWindow(store.Defaults.ProjectBuckets, templateStore.LoadAll());
        await ShowUntilClosedAsync(window);
        if (!window.Saved)
        {
            return;
        }

        if (window.SelectedTemplate is { } template)
        {
            CreateProjectFromTemplate(template, window.ProjectName);
        }
        else
        {
            store.CreateProject(
                window.ProjectName,
                window.BucketNames,
                window.ActiveBucketName);
        }

        ShowBoard(shifted: false);
    }

    private void OnProjectServiceProjectChanged(object? sender, ZetlProjectChangedEvent change)
    {
        if (change.ChangeKind != ZetlChangeKind.Created || change.EntityKind != ZetlEntityKind.Project)
        {
            return;
        }

        var name = store.State.Projects
            .FirstOrDefault(project => project.Id == change.ProjectId)?.Name;
        if (string.IsNullOrEmpty(name)
            || string.Equals(name, ZetlStateRules.LogProjectName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Dispatcher.UIThread.Post(() => notifications.Show($"Activated '{name}' in Zetl."));
    }

    // Both apps use the same seed payloads through the sole writer. The local
    // host retains its synchronous creation, notification and settings policy.
    private ZetlProject? CreateProjectFromTemplate(
        ZetlTemplateDocument template,
        string name,
        bool shifted = false)
    {
        var lane = shifted ? ZetlStateRules.ShiftLane : ZetlStateRules.NormalLane;
        var response = projectService.Execute(ZetlCommandEnvelope.Create(
            Guid.NewGuid().ToString("N"),
            ZetlCommandKind.CreateProject,
            template.ToCreateProjectCommand(name, lane) with { ActivateShifted = shifted }));
        if (response.Status != ZetlResponseStatus.Success)
        {
            notifications.Show($"Could not create '{name}' from the {template.Name} template.");
            return null;
        }

        var snapshot = response.Payload?.Deserialize<ZetlProjectSnapshot>(ZetlProtocolJson.Options);
        if (snapshot is null)
        {
            return null;
        }

        foreach (var seed in ZetlTemplateSeedPlan.Create(template, snapshot, StringComparer.Ordinal))
        {
            if (seed.Command is null) continue;
            projectService.Execute(ZetlCommandEnvelope.Create(
                Guid.NewGuid().ToString("N"), ZetlCommandKind.AddSlip, seed.Command, snapshot.Id));
        }

        settingsStore.Settings.LastTemplateId = template.Id;
        settingsStore.Save();
        return store.State.Projects.FirstOrDefault(project => project.Id == snapshot.Id);
    }

    private async Task ShowSettingsAsync()
    {
        var window = new ZetlSettingsWindow(
            settingsStore.Settings,
            themeManager,
            themeStore,
            settingsStore);
        window.ShowStartAtLogin(startAtLogin.IsAvailable, startAtLogin.IsEnabled);
        await ShowUntilClosedAsync(window);
        if (!window.Saved)
        {
            return;
        }

        ApplyStartAtLogin(window.StartAtLogin);

        window.ApplyTo(settingsStore.Settings);

        settingsStore.Save();
        ApplySettings();
        // The idle tooltip names the idle-copy setting, which may have just changed.
        tray.Refresh();
        notifications.Show("Settings saved.");
    }

    // Startup opens the tour until it has been finished or skipped, including for
    // someone upgrading from RC 1's old help window. It stays in the tray menu.
    private void ShowFirstRunIfNeeded()
    {
        if (!shortcutsOff && ZetlTutorialState.ShouldOffer(settingsStore.Settings))
        {
            ZetlAsync.RunLogged(ShowTutorialAsync, "first-run tour", Log);
        }
    }

    private Task ShowUntilClosedAsync(Window window)
    {
        var completion = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => completion.TrySetResult();
        ZetlWindowReveal.WhenReady(
            window,
            elapsed => Log($"{window.Title} ready in {elapsed.TotalMilliseconds:0} ms."));
        ZetlWindowPlacement.FitToScreen(window);
        ZetlWindowActivation.Show(window);
        return completion.Task;
    }

    private void ApplySettings()
    {
        notifications.DisplayMilliseconds = settingsStore.Settings.ToastDisplayMs;
        ZetlRuntimeSettings.ApplyTo(store, settingsStore.Settings);
        router.SetRules(ZetlGestureRules.Apply(settingsStore.Settings.HoldActionRules));
        ZetlWindowPlacement.PopupPosition = ZetlScreenAnchor.Normalize(settingsStore.Settings.PopupPosition);
        ZetlWindowPlacement.PopupOpacityPercent = ZetlPopupOpacity.Clamp(settingsStore.Settings.PopupOpacityPercent);
        var indicatorStyle = ZetlHoldIndicatorStyle.Normalize(settingsStore.Settings.HoldIndicatorStyle);
        holdIndicator.Enabled = indicatorStyle != ZetlHoldIndicatorStyle.Off;
        holdIndicator.Detailed = indicatorStyle == ZetlHoldIndicatorStyle.Detailed;
        holdIndicator.Anchor = ZetlHoldIndicatorPosition.Resolve(
            settingsStore.Settings.HoldIndicatorPosition,
            settingsStore.Settings.PopupPosition);
        if (logFlushTimer is not null)
        {
            logFlushTimer.Interval = TimeSpan.FromMilliseconds(settingsStore.Settings.EffectiveLogFlushIntervalMs);
        }
        if (undoStack is not null)
        {
            undoStack.Capacity = settingsStore.Settings.MaxUndoActions;
            undoStack.Truncate();
        }
        gestures.UpdateTiming(settingsStore.Settings.HoldDelayMs, settingsStore.Settings.RepeatSuppressionDelayMs);
        gestures.RefreshContext();
    }

    private void ApplyStartAtLogin(bool wanted)
    {
        if (!startAtLogin.IsAvailable || wanted == startAtLogin.IsEnabled)
        {
            return;
        }

        try
        {
            startAtLogin.Set(wanted);
            Log(wanted ? "Start at login: on." : "Start at login: off.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or System.Security.SecurityException or InvalidOperationException)
        {
            Log($"Start at login could not be changed: {ex.Message}");
            notifications.Show("Zetl could not change starting at login.");
        }
    }

    private void FlushLogNotes()
    {
        var batch = activityLog.Drain();
        if (batch.Count == 0)
        {
            return;
        }

        try
        {
            store.AppendLogSlips(
                batch,
                settingsStore.Settings.EffectiveLogRetentionDays,
                settingsStore.Settings.EffectiveLogMaxNotesPerDay);
        }
        catch (Exception ex)
        {
            Log($"Log note flush failed: {ex.Message}");
        }
    }

    private static ChordlConfiguration LoadChordlConfiguration(
        out string source)
    {
        if (ChordlConfigLoader.TryFindConfigFile(out var path))
        {
            source = $"Loaded Chordl config from {path}.";
            return ChordlConfigLoader.LoadFromFile(path);
        }

        source = "hotkeys.json not found; using embedded default Chordl config.";
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream("hotkeys.json")
            ?? throw new InvalidOperationException(
                "Embedded default hotkeys.json is missing.");
        using var reader = new StreamReader(stream);
        return ChordlConfigLoader.LoadFromJson(reader.ReadToEnd());
    }
}
