using Avalonia.Controls;

namespace ZETL;

// UI-thread owner of popup registration/display and each lane's Board lifetime.
// Native placement/focus helpers and each workflow's completion policy stay explicit.
internal sealed class ZetlPopupCoordinator : IDisposable
{
    private sealed record Registration(string? LogName, Action? Closing, Action? Closed = null);

    private readonly Action<string> log;
    private readonly IZetlClickAwayWatcher watcher;
    private readonly Action<Window, object?> showWindow;
    private readonly Action<object?> restoreTarget;
    private readonly Dictionary<ZetlPopupWindow, Registration> popups = [];
    private readonly Dictionary<bool, BoardWindow> boards = [];
    private readonly Dictionary<bool, string?> lastBoardProjects = [];
    private readonly Dictionary<bool, ZetlBoardNavigation> boardNavigation = [];
    private bool watchingStopped;
    private bool disposed;

    public ZetlPopupCoordinator(
        Action<string> log,
        Func<Action, IZetlClickAwayWatcher>? createWatcher = null,
        Action<Window, object?>? showWindow = null,
        Action<object?>? restoreTarget = null)
    {
        this.log = log;
        watcher = (createWatcher ?? (onClickOutside => new ZetlClickAwayWatcher(onClickOutside)))(DismissPopups);
        this.showWindow = showWindow ?? PositionAndActivate;
        this.restoreTarget = restoreTarget ?? (target => ZetlForegroundService.RestoreTarget(target, log));
    }

    public void Show(ZetlPopupWindow window, object? target, string logName, Action onClosing)
    {
        if (disposed) return;
        Register(window, new(logName, onClosing));
        showWindow(window, target);
    }

    public void ShowBoard(bool shifted, object? target, Func<BoardWindow> createBoard)
    {
        if (disposed) return;
        if (!boards.TryGetValue(shifted, out var board))
        {
            board = createBoard();
            board.ShowInTaskbar = false;
            board.RememberedProjectId = lastBoardProjects.GetValueOrDefault(shifted);
            board.Navigation = Navigation(shifted);
            boards[shifted] = board;
            Register(board, new(null, () =>
            {
                lastBoardProjects[shifted] = board.ShownProjectId;
                if (!board.ClosedByDeactivate) restoreTarget(board.ForegroundTarget);
            }, () => boards.Remove(shifted)));
        }

        board.ForegroundTarget = target;
        board.DismissOnDeactivate = target is not null;
        board.ShowActiveProject();
        showWindow(board, target);
    }

    public void RecordCapture(ZetlCapturedSlip capture)
    {
        if (!disposed)
            Navigation(capture.Shifted).PendingCapture = new(capture.ProjectId, capture.BucketId, capture.SlipId);
    }

    private ZetlBoardNavigation Navigation(bool shifted)
    {
        if (!boardNavigation.TryGetValue(shifted, out var navigation))
            boardNavigation[shifted] = navigation = new();
        return navigation;
    }

    // Match host shutdown ordering: stop watching before final log flushes,
    // then close Boards while runtime services and diagnostics are still alive.
    public void StopWatching()
    {
        watchingStopped = true;
        watcher.Stop();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        StopWatching();
        foreach (var board in boards.Values.ToArray()) board.Close();
        // Other popups keep their Closing callbacks until their normal window
        // close. Stopping the watcher must not discard a pending capture result.
    }

    private void Register(ZetlPopupWindow window, Registration registration)
    {
        if (popups.TryAdd(window, registration))
        {
            window.Opened += OnOpened;
            window.Activated += OnActivated;
            window.Deactivated += OnDeactivated;
            window.Closing += OnClosing;
            window.Closed += OnClosed;
            if (!watchingStopped) watcher.Start();
        }
        else
        {
            popups[window] = registration;
        }
    }

    private void DismissPopups()
    {
        if (watchingStopped) return;
        // Dismissal can close/unregister windows while this loop runs.
        foreach (var window in popups.Keys.ToArray()) window.DismissFromClickAway();
    }

    private void OnOpened(object? sender, EventArgs args) => LogEvent(sender, "opened");
    private void OnActivated(object? sender, EventArgs args) => LogEvent(sender, "activated");
    private void OnDeactivated(object? sender, EventArgs args) => LogEvent(sender, "deactivated");

    private void LogEvent(object? sender, string name)
    {
        if (sender is ZetlPopupWindow window && popups.TryGetValue(window, out var registration)
            && registration.LogName is { } logName)
        {
            log($"{logName} popup {name}.");
        }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (sender is ZetlPopupWindow window && popups.TryGetValue(window, out var registration))
        {
            // Foreground handoff may pump callbacks. Retire retries before
            // completion, rather than waiting for a later Closing subscriber.
            ZetlWindowActivationSession.Cancel(window);
            // Completion and foreground handoff run before the popup vanishes.
            registration.Closing?.Invoke();
        }
    }

    private void OnClosed(object? sender, EventArgs args)
    {
        if (sender is not ZetlPopupWindow window || !popups.Remove(window, out var registration)) return;
        window.Opened -= OnOpened;
        window.Activated -= OnActivated;
        window.Deactivated -= OnDeactivated;
        window.Closing -= OnClosing;
        window.Closed -= OnClosed;
        registration.Closed?.Invoke();
        if (popups.Count == 0) watcher.Stop();
    }

    private void PositionAndActivate(Window window, object? target)
    {
        ZetlWindowPlacement.CaptureContext(window, ZetlForegroundService.GetWindowsHandle(target));
        ZetlWindowPlacement.FitToScreen(window);
        ZetlWindowActivation.Show(window, activationTarget: target, log: log);
    }
}
