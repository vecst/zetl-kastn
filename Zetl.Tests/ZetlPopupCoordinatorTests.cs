extern alias ZetlApp;

using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Xunit;
using BoardWindow = ZetlApp::ZETL.BoardWindow;
using BoardNoteItem = ZetlApp::ZETL.BoardNoteItem;
using CompileWindow = ZetlApp::ZETL.CompileWindow;
using IZetlClickAwayWatcher = ZetlApp::ZETL.IZetlClickAwayWatcher;
using NoteCaptureWindow = ZetlApp::ZETL.NoteCaptureWindow;
using ZetlPopupCoordinator = ZetlApp::ZETL.ZetlPopupCoordinator;
using ZetlPopupWindow = ZetlApp::ZETL.ZetlPopupWindow;

namespace ZETL.Tests;

public sealed class ZetlPopupCoordinatorTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void BoardReturnsToViewedSlipUntilANewCaptureSupersedesIt(bool shifted)
    {
        using var fixture = new Fixture();
        fixture.Store.SetActiveProject(fixture.Project.Id, shifted);
        var bucket = fixture.Project.Buckets.First();
        var first = fixture.Store.AddSlip(bucket, "first", "copy");
        fixture.Store.AddSlip(bucket, "second", "copy");
        BoardWindow Open()
        {
            BoardWindow? opened = null;
            fixture.Owner.ShowBoard(shifted, null, () => opened = fixture.Board(shifted));
            return opened!;
        }
        var board = Open();
        SelectSlip(board, first.Id);
        board.Close();
        board = Open();
        Assert.Equal(first.Id, SelectedSlip(board));
        board.Close();

        var olderClock = fixture.Store.AddSlip(bucket, "captured later despite clock adjustment", "copy",
            createdAtUtc: DateTime.UtcNow.AddDays(-1));
        fixture.Owner.RecordCapture(new(shifted, fixture.Project.Id, bucket.Id, olderClock.Id));
        board = Open();
        Assert.Equal(olderClock.Id, SelectedSlip(board));
        SelectSlip(board, first.Id);
        board.Close();
        board = Open();
        Assert.Equal(first.Id, SelectedSlip(board));
    }

    [AvaloniaFact]
    public void CaptureCanOpenAnotherProjectWithoutChangingItsActivationAndKeepsLanesIndependent()
    {
        using var fixture = new Fixture();
        var other = fixture.Store.CreateProject("Other", ["Inbox", "Pictures"], "Inbox");
        fixture.Store.SetActiveProject(fixture.Project.Id);
        fixture.Store.SetActiveProject(fixture.Project.Id, shifted: true);
        var mainBucket = fixture.Project.Buckets.First();
        var original = fixture.Store.AddSlip(mainBucket, "viewed", "copy");
        var bucket = other.Buckets.Last();
        var first = fixture.Store.AddSlip(bucket, "new one", "copy");
        var latest = fixture.Store.AddSlip(bucket, "new two", "copy");
        fixture.Owner.RecordCapture(new(false, other.Id, bucket.Id, first.Id));
        fixture.Owner.RecordCapture(new(false, other.Id, bucket.Id, latest.Id));

        var normal = fixture.Board(false);
        fixture.Owner.ShowBoard(false, null, () => normal);
        Assert.Equal(other.Id, normal.ShownProjectId);
        Assert.Equal(latest.Id, SelectedSlip(normal));
        Assert.Equal(fixture.Project.Id, fixture.Store.GetActiveProject()!.Id);
        normal.Close();
        normal = fixture.Board(false);
        fixture.Owner.ShowBoard(false, null, () => normal);
        Assert.Equal(other.Id, normal.ShownProjectId);
        Assert.Equal(latest.Id, SelectedSlip(normal));

        var shift = fixture.Board(true);
        fixture.Owner.ShowBoard(true, null, () => shift);
        Assert.Equal(fixture.Project.Id, shift.ShownProjectId);
        Assert.Equal(original.Id, SelectedSlip(shift));
    }

    [AvaloniaFact]
    public void BackgroundCapturePreservesEditingUntilTheNextDeliberateBoardOpen()
    {
        using var fixture = new Fixture();
        var bucket = fixture.Project.Buckets.First();
        var original = fixture.Store.AddSlip(bucket, "original", "copy");
        var board = fixture.Board(false);
        fixture.Owner.ShowBoard(false, null, () => board);
        board.FindControl<TextBox>("noteEditor")!.Text = "unsaved edit";
        var captured = fixture.Store.AddSlip(bucket, "new capture", "copy");
        fixture.Owner.RecordCapture(new(false, fixture.Project.Id, bucket.Id, captured.Id));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(original.Id, SelectedSlip(board));
        Assert.Equal("unsaved edit", board.FindControl<TextBox>("noteEditor")!.Text);
        fixture.Owner.ShowBoard(false, null, () => throw new InvalidOperationException());
        Assert.Equal("unsaved edit", original.Text);
        Assert.Equal(captured.Id, SelectedSlip(board));
    }

    [AvaloniaFact]
    public void RemovedPendingCaptureFallsBackToTheRememberedView()
    {
        using var fixture = new Fixture();
        var bucket = fixture.Project.Buckets.First();
        var viewed = fixture.Store.AddSlip(bucket, "viewed", "copy");
        var board = fixture.Board(false);
        fixture.Owner.ShowBoard(false, null, () => board);
        board.Close();
        var captured = fixture.Store.AddSlip(bucket, "removed", "copy");
        fixture.Owner.RecordCapture(new(false, fixture.Project.Id, bucket.Id, captured.Id));
        fixture.Store.DeleteSlip(bucket, captured.Id);
        board = fixture.Board(false);
        fixture.Owner.ShowBoard(false, null, () => board);
        Assert.Equal(viewed.Id, SelectedSlip(board));
    }

    private static string SelectedSlip(BoardWindow board) =>
        Assert.IsType<BoardNoteItem>(board.FindControl<ListBox>("noteList")!.SelectedItem).Slip.Id;

    private static void SelectSlip(BoardWindow board, string id)
    {
        var notes = board.FindControl<ListBox>("noteList")!;
        notes.SelectedItem = notes.Items.Cast<BoardNoteItem>().Single(row => row.Slip.Id == id);
    }

    [AvaloniaFact]
    public void DeliberateViewingAfterCaptureWinsAndAChangedActiveProjectIsStillRespected()
    {
        using var fixture = new Fixture();
        var bucket = fixture.Project.Buckets.First();
        var viewed = fixture.Store.AddSlip(bucket, "viewed", "copy");
        fixture.Store.AddSlip(bucket, "other", "copy");
        var board = fixture.Board(false);
        fixture.Owner.ShowBoard(false, null, () => board);
        var captured = fixture.Store.AddSlip(bucket, "captured", "copy");
        fixture.Owner.RecordCapture(new(false, fixture.Project.Id, bucket.Id, captured.Id));
        SelectSlip(board, viewed.Id);
        board.Close();
        board = fixture.Board(false);
        fixture.Owner.ShowBoard(false, null, () => board);
        Assert.Equal(viewed.Id, SelectedSlip(board));
        board.Close();
        var other = fixture.Store.CreateProject("Other", ["Inbox"], "Inbox");
        var otherSlip = fixture.Store.AddSlip(other.Buckets.First(), "other project", "copy");
        board = fixture.Board(false);
        fixture.Owner.ShowBoard(false, null, () => board);
        Assert.Equal(other.Id, board.ShownProjectId);
        Assert.Equal(otherSlip.Id, SelectedSlip(board));
    }

    [AvaloniaFact]
    public void CapturedSlipIsRevealedInItsCurrentBucketAfterAMove()
    {
        using var fixture = new Fixture();
        var source = fixture.Project.Buckets.First();
        var destination = fixture.Store.AddBucket(fixture.Project, "Destination", setActive: false);
        for (var i = 0; i < 120; i++) fixture.Store.AddSlip(destination, $"older {i}", "copy");
        var captured = fixture.Store.AddSlip(source, "new capture", "copy");
        fixture.Owner.RecordCapture(new(false, fixture.Project.Id, source.Id, captured.Id));
        Assert.True(fixture.Store.MoveSlip(fixture.Project, captured, destination));
        var board = fixture.Board(false);
        fixture.Owner.ShowBoard(false, null, () => board);
        Dispatcher.UIThread.RunJobs();
        board.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(captured.Id, SelectedSlip(board));
        Assert.Contains(board.FindControl<ListBox>("noteList")!.GetRealizedContainers(),
            container => container.DataContext is BoardNoteItem row && row.Slip.Id == captured.Id);
    }

    [AvaloniaFact]
    public void RepeatedShowRegistersOnceAndCompletesWhileTheWindowIsVisible()
    {
        using var fixture = new Fixture();
        var window = new TestPopup();
        var oldCompletion = 0;
        var order = new List<string>();
        window.Closed += (_, _) => order.Add("closed");
        fixture.Owner.Show(window, "first", "Test", () => oldCompletion++);
        fixture.Owner.Show(window, "second", "Test", () =>
        {
            Assert.True(window.IsVisible);
            order.Add("closing");
        });
        window.Close();

        Assert.Equal(0, oldCompletion);
        Assert.Equal(new[] { "closing", "closed" }, order);
        Assert.Equal(1, fixture.Watcher.Starts);
        Assert.False(fixture.Watcher.Running);
        Assert.Equal(1, fixture.Logs.Count(line => line == "Test popup opened."));
        Assert.Equal("second", fixture.Displays[^1].Target);
    }

    [AvaloniaFact]
    public async Task ClickAwayCommitsCaptureAndCancelsComposeAfterTheSettleDelay()
    {
        using var fixture = new Fixture();
        var capture = fixture.Capture();
        var compose = new CompileWindow(fixture.Store, fixture.Project) { DismissOnDeactivate = true };
        var captureCompleted = false;
        var composeCompleted = false;
        fixture.Owner.Show(capture, "caller", "Capture", () =>
        {
            Assert.True(capture.IsVisible);
            Assert.True(capture.ClosedByDeactivate);
            captureCompleted = capture.Saved;
        });
        fixture.Owner.Show(compose, "caller", "Compose", () =>
        {
            Assert.True(compose.IsVisible);
            Assert.True(compose.ClosedByDeactivate);
            Assert.False(compose.Saved);
            composeCompleted = true;
        });
        fixture.Watcher.Emit();
        Assert.True(capture.IsVisible);
        Assert.True(compose.IsVisible);

        await Task.Delay(400);
        fixture.Watcher.Emit();

        Assert.True(captureCompleted);
        Assert.True(composeCompleted);
        Assert.False(capture.IsVisible);
        Assert.False(compose.IsVisible);
        Assert.False(fixture.Watcher.Running);
        Assert.Empty(fixture.Restores);
    }

    [AvaloniaFact]
    public void BoardsAreIndependentPerLaneAndRestoreTheMostRecentCallerBeforeClose()
    {
        using var fixture = new Fixture();
        var created = new List<BoardWindow>();
        BoardWindow Create(bool shifted)
        {
            var board = fixture.Board(shifted);
            created.Add(board);
            return board;
        }

        fixture.Owner.ShowBoard(false, "old caller", () => Create(false));
        fixture.Owner.ShowBoard(false, "current caller", () => Create(false));
        fixture.Owner.ShowBoard(true, null, () => Create(true));
        Assert.Equal(2, created.Count);
        Assert.Equal("current caller", created[0].ForegroundTarget);
        Assert.True(created[0].DismissOnDeactivate);
        Assert.False(created[1].DismissOnDeactivate);
        created[0].Closing += (_, _) => Assert.True(created[0].IsVisible);
        var remembered = created[0].ShownProjectId;
        created[0].Close();
        Assert.Equal("current caller", Assert.Single(fixture.Restores));
        Assert.True(created[1].IsVisible);

        fixture.Owner.ShowBoard(false, "new caller", () => Create(false));
        Assert.Equal(3, created.Count);
        Assert.Equal(remembered, created[2].RememberedProjectId);
        Assert.NotSame(created[0], created[2]);
    }

    [AvaloniaFact]
    public async Task BoardChildDialogSuppressesClickAwayAndTheDraftSavesWhenDismissed()
    {
        using var fixture = new Fixture();
        var board = fixture.Board(false);
        fixture.Owner.ShowBoard(false, "caller", () => board);
        await Task.Delay(400);

        // Await the real child-dialog workflow so dismissal is tested before
        // and after its suppression scope, without depending on async-void timing.
        var openChild = (Task)typeof(BoardWindow).GetMethod("ShowBucketSettingsAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(board, null)!;
        fixture.Watcher.Emit();
        Assert.True(board.IsVisible);
        Assert.Single(board.OwnedWindows).Close();
        await openChild.WaitAsync(TimeSpan.FromSeconds(5));

        board.FindControl<Button>("createNoteButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        board.FindControl<TextBox>("noteEditor")!.Text = "draft survives click-away";
        fixture.Watcher.Emit();

        Assert.False(board.IsVisible);
        Assert.True(board.ClosedByDeactivate);
        Assert.Contains(fixture.Project.Buckets.SelectMany(bucket => bucket.Slips),
            slip => slip.Text == "draft survives click-away");
        Assert.Empty(fixture.Restores);
    }

    [AvaloniaTheory]
    [InlineData(Key.Enter, true)]
    [InlineData(Key.Escape, false)]
    public void CaptureCompletesOnKeyUpAndConsumesTheClosingKeys(Key key, bool saved)
    {
        using var fixture = new Fixture();
        var window = fixture.Capture();
        var completed = 0;
        fixture.Owner.Show(window, "caller", "Capture", () => completed++);
        var down = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent, Key = key,
            KeyModifiers = key == Key.Enter ? KeyModifiers.Control : KeyModifiers.None
        };
        window.RaiseEvent(down);
        Assert.True(down.Handled);
        Assert.True(window.IsVisible);
        Assert.Equal(0, completed);

        var up = new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key };
        window.RaiseEvent(up);
        Assert.True(up.Handled);
        Assert.False(window.IsVisible);
        Assert.Equal(saved, window.Saved);
        Assert.False(window.ClosedByDeactivate);
        Assert.Equal(1, completed);
    }

    [AvaloniaFact]
    public void ShutdownStopsWatchingAndClosesBoardsWithoutDroppingPendingCaptureCompletion()
    {
        using var fixture = new Fixture();
        var capture = fixture.Capture();
        var completed = 0;
        fixture.Owner.Show(capture, "caller", "Capture", () => completed++);
        var board = fixture.Board(false);
        fixture.Owner.ShowBoard(false, "board caller", () => board);
        fixture.Owner.StopWatching();
        fixture.Watcher.Emit();
        fixture.Owner.Dispose();
        fixture.Owner.Dispose();

        Assert.False(fixture.Watcher.Running);
        Assert.False(board.IsVisible);
        Assert.True(capture.IsVisible);
        Assert.Equal(0, completed);
        capture.Close();
        Assert.Equal(1, completed);
        var displays = fixture.Displays.Count;
        fixture.Owner.Show(new TestPopup(), null, "Late", () => throw new InvalidOperationException());
        fixture.Owner.ShowBoard(false, null, () => throw new InvalidOperationException());
        Assert.Equal(displays, fixture.Displays.Count);
        Assert.False(fixture.Watcher.Running);
    }

    private sealed class TestPopup : ZetlPopupWindow
    {
        protected override bool IsDismissSuppressed => false;
        protected override void OnClickAwayDismiss() => Close();
    }

    private sealed class Watcher(Action dismiss) : IZetlClickAwayWatcher
    {
        public int Starts { get; private set; }
        public bool Running { get; private set; }
        public void Start() { Starts++; Running = true; }
        public void Stop() => Running = false;
        public void Emit() => dismiss();
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TempStateFile temp = new();
        private readonly ZetlTemplateStore templates;
        public ZetlStateStore Store { get; }
        public ZetlProject Project { get; }
        public ZetlPopupCoordinator Owner { get; }
        public Watcher Watcher { get; private set; } = null!;
        public List<(Window Window, object? Target)> Displays { get; } = [];
        public List<object?> Restores { get; } = [];
        public List<string> Logs { get; } = [];

        public Fixture()
        {
            Store = new ZetlStateStore(temp.Path);
            Project = Store.CreateProject("Main", ["Inbox"], "Inbox");
            templates = new ZetlTemplateStore(Path.Combine(Path.GetDirectoryName(temp.Path)!, "templates"));
            Owner = new ZetlPopupCoordinator(Logs.Add,
                createWatcher: dismiss => Watcher = new Watcher(dismiss),
                showWindow: (window, target) =>
                {
                    Displays.Add((window, target));
                    window.ShowActivated = false;
                    window.Show();
                },
                restoreTarget: target => { if (target is not null) Restores.Add(target); });
        }

        public NoteCaptureWindow Capture() => new(Store, Project, Store.GetActiveBucket(), "captured text")
        {
            DismissOnDeactivate = true
        };

        public BoardWindow Board(bool shifted) => new(Store, shifted, templates);

        public void Dispose()
        {
            Owner.Dispose();
            foreach (var window in Displays.Select(display => display.Window).Distinct())
            {
                if (window.IsVisible) window.Close();
            }
            Dispatcher.UIThread.RunJobs();
            temp.Dispose();
        }
    }
}
