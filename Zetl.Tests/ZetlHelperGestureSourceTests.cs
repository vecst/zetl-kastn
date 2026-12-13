using System.Collections.Concurrent;
using System.Diagnostics;
using Chordl;
using ZETL.KeyHelper;
using Xunit;

namespace ZETL.Tests;

[Collection(RealTimeCollection.Name)]
public sealed class ZetlHelperGestureSourceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AuthenticatedPauseNoticeCancelsActiveGesturesAndAllowsRecovery(bool sleeping)
    {
        using var fixture = new Fixture();
        fixture.Press('B');
        fixture.Transport.Pump();
        fixture.Transport.Deliver(new(sleeping ? KeyHelperMessageKind.SessionSleeping : KeyHelperMessageKind.SessionLocked));
        Assert.Equal(!sleeping, fixture.Source.ResumeAfterUnlock);
        Assert.Equal(sleeping, fixture.Source.ResumeAfterSleep);
        Assert.True(fixture.Transport.Disposed);
        Assert.Contains(sleeping ? "sleeps" : "locked", fixture.Source.SetupProblem);
        Assert.Empty(fixture.HoldIds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MalformedPauseNoticeCannotAuthorizeAutomaticRecovery(bool sleeping)
    {
        using var fixture = new Fixture();
        fixture.Transport.Deliver(new(sleeping ? KeyHelperMessageKind.SessionSleeping : KeyHelperMessageKind.SessionLocked, Value: 1));
        Assert.True(fixture.Transport.Disposed);
        Assert.False(fixture.Source.ResumeAfterUnlock);
        Assert.False(fixture.Source.ResumeAfterSleep);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PauseNoticeBeforeTheHandshakeCompletesCannotAuthorizeRecovery(bool sleeping)
    {
        var transport = new Loopback { LockOnHello = !sleeping, SleepOnHello = sleeping };
        using var source = new ZetlHelperGestureSource(transport,
            KeyHelperGestureEngine.CreateConfiguration(100, 33), _ => { });
        source.SetContextProvider(() => new(new(1), 0));
        Assert.False(source.Start(EmptyCallbacks()));
        Assert.False(source.ResumeAfterUnlock);
        Assert.False(source.ResumeAfterSleep);
        Assert.True(transport.Disposed);
    }

    [Theory]
    [InlineData(300)]
    [InlineData(1024)]
    public void TimingStillReceivesGesturesAfterContextHistoryRollsOver(int refreshes)
    {
        using var fixture = new Fixture();
        fixture.Measuring = true;
        for (var i = 0; i < refreshes; i++) fixture.Source.RefreshContext();
        fixture.Tap('C');
        Assert.Null(fixture.Source.SetupProblem);
        Assert.False(fixture.Transport.Disposed);
        Assert.NotNull(fixture.LastDuration);
        Assert.Empty(fixture.Presses);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DelayedCopyAndCutKeepThePreGestureClipboardAndOrigin(bool cut, bool shifted)
    {
        using var fixture = new Fixture();
        fixture.Press(cut ? 'X' : 'C', shifted);
        fixture.Clipboard.SetText("copied before notification");
        fixture.Target = "later foreground";
        fixture.Source.RefreshContext(); // This post-key-down token must not replace the baseline.
        fixture.Transport.Pump();
        await fixture.ReleaseAfterHold(cut ? 'X' : 'C', shifted);
        var capture = Assert.IsType<ZetlNoteCaptureRequest>(await fixture.LastHold.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal("copied before notification", capture.Text);
        Assert.Equal(cut ? "cut" : "copy", capture.Source);
        Assert.Equal(shifted, capture.Shifted);
        Assert.Equal("original foreground", fixture.HoldTarget);
        Assert.Equal("original foreground", capture.CaptureOrigin!.ApplicationName);
        Assert.Empty(fixture.Bucket.Slips);
        fixture.Coordinator.CompleteNoteCapture(capture, new(true, capture.Text, true, false, "",
            fixture.Bucket.Name, fixture.Bucket, fixture.Project));
        Assert.Equal(capture.Text, Assert.Single(fixture.Bucket.Slips).Text);
    }

    [Theory]
    [InlineData("file")]
    [InlineData("own")]
    [InlineData("measuring")]
    public void StaleInterceptionFallsBackToExactlyOneNativePaste(string focus)
    {
        using var fixture = new Fixture();
        fixture.EnableReplay();
        Assert.Equal(3, fixture.Transport.LatestContext.Value);
        fixture.Transport.FreezeContext = true;
        fixture.FileView = focus == "file";
        fixture.OwnWindow = focus == "own";
        fixture.Measuring = focus == "measuring";
        fixture.Tap('V');
        Assert.Equal(2, fixture.Bucket.Slips.Count);
        Assert.Equal(new[] { ((int)'V', false) }, fixture.Transport.Injections.ToArray());
    }

    [Fact]
    public void ALocallyReplayedTapCannotConsumeANewlyActivatedReplayQueue()
    {
        using var fixture = new Fixture();
        fixture.Press('V');
        fixture.Release('V'); // The helper's cached policy is native.
        fixture.EnableReplay();
        fixture.Transport.Pump();
        fixture.Dispatcher.RunAll();
        Assert.Equal(2, fixture.Bucket.Slips.Count);
        Assert.Single(fixture.Transport.Injections);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReplayConsumesOnlyAfterSuccessfulInjection(bool shifted, bool accepted)
    {
        using var fixture = new Fixture();
        fixture.EnableReplay();
        fixture.Transport.InjectionAccepted = accepted;
        fixture.Tap('V', shifted);
        await Until(() =>
        {
            fixture.Dispatcher.RunAll();
            return accepted ? fixture.Bucket.Slips.Count == 1 : fixture.Notifications.Messages.Count > 0;
        });
        Assert.Equal(accepted ? 1 : 2, fixture.Bucket.Slips.Count);
        Assert.Single(fixture.Transport.Injections);
    }

    [Fact]
    public async Task InjectionWaitsForItsOwnAcknowledgementAndFailureIsPreserved()
    {
        using var fixture = new Fixture();
        fixture.Transport.DeferInjection = true;
        var first = fixture.Source.SendPaste();
        Assert.False(first.IsCompleted);
        fixture.Transport.ReplyInjection(false);
        Assert.False(await first);
        var second = fixture.Source.SendPaste();
        Assert.False(second.IsCompleted);
        fixture.Transport.ReplyInjection(true);
        Assert.True(await second);
        Assert.False(await fixture.Source.SendChord('D', false, false, false));
        Assert.Equal(2, fixture.Transport.Injections.Count);
    }

    [Fact]
    public async Task MissingAcknowledgementDisconnectsAndStopsTheHelperSession()
    {
        using var fixture = new Fixture(timeout: TimeSpan.FromMilliseconds(60));
        fixture.Transport.DeferInjection = true;
        Assert.False(await fixture.Source.SendPaste());
        Assert.True(fixture.Transport.Disposed);
        Assert.Contains("disconnected", fixture.Source.SetupProblem!, StringComparison.OrdinalIgnoreCase);
        Assert.False(await fixture.Source.SendPaste());
    }

    [Fact]
    public async Task PrivateCopiesAreStillExcluded()
    {
        using var fixture = new Fixture();
        fixture.Press('C');
        fixture.Clipboard.SetText("private content");
        fixture.Clipboard.MarkedPrivate = true;
        fixture.Transport.Pump();
        await fixture.ReleaseAfterHold('C');
        Assert.Null(await fixture.LastHold.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Empty(fixture.Bucket.Slips);
        Assert.Contains(fixture.Notifications.Messages, message => message.Contains("private", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task DelayedHoldCannotBeAutoCapturedByTheDesktopTimeout()
    {
        using var fixture = new Fixture();
        fixture.Press('C');
        fixture.Clipboard.SetText("one capture only");
        fixture.Transport.Pump();
        await Task.Delay(220); // The helper's Hold is queued but not yet delivered.
        fixture.Dispatcher.RunAll();
        Assert.Empty(fixture.Bucket.Slips);
        fixture.Release('C');
        fixture.Transport.Pump();
        var capture = Assert.IsType<ZetlNoteCaptureRequest>(await fixture.LastHold.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal("one capture only", capture.Text);
        Assert.Empty(fixture.Bucket.Slips);
    }

    [Fact]
    public async Task AddingShiftDuringCopyKeepsTheCopyAndUsesTheNewLane()
    {
        using var fixture = new Fixture();
        fixture.Press('C');
        fixture.Clipboard.SetText("redirected copy");
        fixture.Source.RefreshContext();
        fixture.Transport.Engine!.HandleKeyEvent(ChordlKeys.VK_LSHIFT, true, false, false);
        fixture.Transport.Pump();
        await fixture.ReleaseAfterHold('C', shift: true);
        var capture = Assert.IsType<ZetlNoteCaptureRequest>(await fixture.LastHold.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.True(capture.Shifted);
        Assert.Equal("redirected copy", capture.Text);
        Assert.Empty(fixture.Bucket.Slips);
    }

    [Fact]
    public async Task NativePasteStillAppliesPassThroughAfterAnAutomaticCopy()
    {
        using var fixture = new Fixture();
        fixture.Settings.PassThrough = true;
        fixture.Press('C');
        fixture.Clipboard.SetText("temporary copy");
        fixture.Release('C');
        fixture.Transport.Pump();
        await Until(() => { fixture.Dispatcher.RunAll(); return fixture.Bucket.Slips.Count == 1; });
        fixture.Tap('V');
        await Until(() => { fixture.Dispatcher.RunAll(); return fixture.Bucket.Slips.Count == 0; });
        Assert.Single(fixture.Transport.Injections);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ComposeUsesTheAcknowledgedPastePath(bool accepted)
    {
        using var fixture = new Fixture();
        fixture.Transport.InjectionAccepted = accepted;
        Assert.Equal(ZetlCompileOutcome.PasteNow, fixture.Coordinator.CompleteCompile(new(false, fixture.Project, null),
            new(true, "composed", false, fixture.Project, "Inbox", true, ["composed"], true)));
        await fixture.Coordinator.PasteCompiledTextAsync();
        fixture.Dispatcher.RunAll();
        Assert.Equal("composed", fixture.Clipboard.Text);
        Assert.Single(fixture.Transport.Injections);
        Assert.Contains(fixture.Notifications.Messages, message => accepted
            ? message.Contains("Pasted", StringComparison.OrdinalIgnoreCase)
            : message.Contains("failed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task HoldsInsideAnOwnPopupRemainNative()
    {
        using var fixture = new Fixture();
        fixture.Popup = true;
        fixture.Press('B');
        fixture.Transport.Pump();
        await fixture.ReleaseAfterHold('B');
        Assert.Null(await fixture.LastHold.Task.WaitAsync(TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task MeasurementReportsDurationWithoutCaptureOrReplay()
    {
        using var fixture = new Fixture();
        fixture.Measuring = true;
        fixture.Source.RefreshContext();
        fixture.Press('C');
        fixture.Clipboard.SetText("measurement copy");
        fixture.Transport.Pump();
        await fixture.ReleaseAfterHold('C');
        Assert.False(fixture.LastHold.Task.IsCompleted);
        Assert.True(fixture.LastDuration >= TimeSpan.FromMilliseconds(100));
        Assert.Empty(fixture.Presses);
        Assert.Empty(fixture.Bucket.Slips);
    }

    [Fact]
    public void TimingUpdatesAndUnsupportedBindingsAreExplicit()
    {
        using var fixture = new Fixture();
        fixture.Source.UpdateTiming(500, 20);
        Assert.Contains(fixture.Transport.Commands, message => message.Kind == KeyHelperMessageKind.SetTiming && message.Value == 500);
        var config = KeyHelperGestureEngine.CreateConfiguration(100, 33);
        config.Actions.Remove(new('C', true, false));
        using var source = new ZetlHelperGestureSource(new Loopback(), config, _ => { });
        source.SetContextProvider(() => new(new(1), 0));
        Assert.False(source.Start(EmptyCallbacks()));
        Assert.Contains("hotkeys.json", source.SetupProblem);
    }

    [Fact]
    public void EndBeforeHoldRetainsItsGestureIdentityAcrossAnotherCopy()
    {
        using var fixture = new Fixture();
        var sample = fixture.Transport.LatestContext;
        var stamp = Stopwatch.GetTimestamp();
        uint id = 0;
        void Send(KeyHelperMessageKind kind, uint gesture, bool held = false)
            => fixture.Transport.Deliver(new(kind, ++id, 'C', kind == KeyHelperMessageKind.ComboStarted ? 100 : 0,
                held ? 2u : 0u, gesture, sample.ContextId, stamp));
        Send(KeyHelperMessageKind.ComboStarted, 10);
        Send(KeyHelperMessageKind.Press, 10);
        Send(KeyHelperMessageKind.ComboEnded, 10, held: true);
        Send(KeyHelperMessageKind.ComboStarted, 11);
        Send(KeyHelperMessageKind.Press, 11);
        Send(KeyHelperMessageKind.Hold, 10);
        Assert.Equal(10u, fixture.HoldIds.Single());
        Assert.NotNull(fixture.Coordinator.CancelPending('C', false, 11));
    }

    [Theory]
    [InlineData("gap")]
    [InlineData("context")]
    [InlineData("future")]
    [InlineData("direction")]
    public void InvalidOrRetiredConnectionsCannotDispatchGestures(string problem)
    {
        using var fixture = new Fixture();
        var message = new KeyHelperMessage(KeyHelperMessageKind.ComboStarted, problem == "gap" ? 2u : 1u,
            'C', 100, GestureId: 1, ContextId: fixture.Transport.LatestContext.ContextId,
            Timestamp: Stopwatch.GetTimestamp());
        message = problem switch
        {
            "context" => message with { ContextId = uint.MaxValue },
            "future" => message with { Timestamp = long.MaxValue },
            "direction" => new(KeyHelperMessageKind.SendChord, 1, 'C'),
            _ => message
        };
        fixture.Transport.Deliver(message);
        Assert.True(fixture.Transport.Disposed);
        fixture.Transport.Deliver(message with { Id = 1 });
        Assert.Empty(fixture.Presses);
    }

    private static ZetlGestureCallbacks EmptyCallbacks() => new((_, _) => { }, (_, _) => { }, _ => false,
        (_, _) => { }, (_, _, _) => { }, _ => { });

    private static async Task Until(Func<bool> done)
    {
        var elapsed = Stopwatch.StartNew();
        while (!done() && elapsed.Elapsed < TimeSpan.FromSeconds(3)) await Task.Delay(5);
        Assert.True(done());
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TempStateFile temp = new();
        public ZetlStateStore Store { get; }
        public ZetlProject Project { get; }
        public ZetlBucket Bucket { get; }
        public FakeClipboard Clipboard { get; } = new("old clipboard", 1);
        public FakeNotificationSink Notifications { get; } = new();
        public QueuingDispatcher Dispatcher { get; } = new();
        public Loopback Transport { get; } = new();
        public ZetlHelperGestureSource Source { get; }
        public ZetlShortcutCoordinator Coordinator { get; }
        public bool FileView, OwnWindow, Measuring, Popup;
        public ZetlAppSettings Settings { get; } = new() { HoldDelayMs = 100, ClipboardObservationTimeoutMs = 100, AutoCaptureClipboardTimeoutMs = 100 };
        public string Target = "original foreground";
        public object? HoldTarget;
        public TimeSpan? LastDuration;
        public List<uint> HoldIds { get; } = [];
        public List<Task> Presses { get; } = [];
        public TaskCompletionSource<ZetlShortcutRequest?> LastHold { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Fixture(TimeSpan? timeout = null)
        {
            Store = new(temp.Path);
            Project = Store.CreateProject("Main", ["Inbox"], "Inbox");
            Store.SetActiveProject(Project.Id, shifted: true);
            Bucket = Project.Buckets.Single(bucket => bucket.Name == "Inbox");
            Source = new(Transport, KeyHelperGestureEngine.CreateConfiguration(100, 33), _ => { }, timeout);
            Coordinator = new(Store, Source, Clipboard, Dispatcher, new SystemZetlDelay(), Notifications,
                new ZetlUndoStack(20), () => Settings, _ => { });
            var router = new ZetlGestureRouter(ZetlGestureRules.Defaults, () => FileView,
                () => Popup ? ZetlOwnWindow.Popup : OwnWindow ? ZetlOwnWindow.Window : ZetlOwnWindow.None);
            Coordinator.RegisterActions(router);
            Source.SetContextProvider(() =>
            {
                var target = Target;
                var canIntercept = !Measuring && router.Resolve(ZetlGestureKind.Tap, 'V') == ZetlGestureActions.PasteQueue;
                return new(new(Clipboard.GetChangeToken(), new(() => ZetlCaptureOrigin.Create(target, "test", null,
                    ZetlCaptureOriginDetail.ApplicationOnly)), target),
                    canIntercept ? (Coordinator.NeedsPasteInterception(false) ? 1 : 0)
                        | (Coordinator.NeedsPasteInterception(true) ? 2 : 0) : 0, Measuring);
            });
            Assert.True(Source.Start(new((_, _) => { }, (context, capture) =>
            {
                if (!Measuring) Presses.Add(router.OnPressAsync(context, capture!.Origin));
            }, context => !Measuring && router.OnTap(context), (context, capture) =>
            {
                HoldTarget = capture!.ForegroundTarget;
                HoldIds.Add(context.ComboId);
                var pending = Coordinator.ClaimPendingForHold(context);
                _ = CompleteHold(router.OnHoldAsync(context, pending));
            }, (context, held, duration) =>
            {
                LastDuration = duration;
                if (!held) Coordinator.ConfirmTap(context!);
            }, context =>
            {
                if (!Measuring && router.Resolve(ZetlGestureKind.Tap, context.KeyCode) == ZetlGestureActions.PasteQueue)
                    Coordinator.ObserveNativePaste(context);
            }, context => Coordinator.CancelPending(context.KeyCode, context.ShiftLane, context.ComboId))));
        }

        private async Task CompleteHold(Task<ZetlShortcutRequest?> hold) => LastHold.TrySetResult(await hold);
        public void EnableReplay()
        {
            Store.AddSlip(Bucket, "first", "test");
            Store.AddSlip(Bucket, "second", "test");
            Store.SetBucketKind(Bucket, "Replay");
            Source.RefreshContext();
        }
        public void Press(char key, bool shift = false)
        {
            Transport.Engine!.HandleKeyEvent(ChordlKeys.VK_LCONTROL, true, false, false);
            if (shift) Transport.Engine.HandleKeyEvent(ChordlKeys.VK_LSHIFT, true, false, false);
            Transport.Engine.HandleKeyEvent(key, true, false, false);
        }
        public void Release(char key, bool shift = false)
        {
            Transport.Engine!.HandleKeyEvent(key, false, true, false);
            if (shift) Transport.Engine.HandleKeyEvent(ChordlKeys.VK_LSHIFT, false, true, false);
            Transport.Engine.HandleKeyEvent(ChordlKeys.VK_LCONTROL, false, true, false);
        }
        public void Tap(char key, bool shift = false) { Press(key, shift); Release(key, shift); Transport.Pump(); Dispatcher.RunAll(); }
        public async Task ReleaseAfterHold(char key, bool shift = false)
        {
            await Until(() => Transport.Events.Any(message => message.Kind == KeyHelperMessageKind.Hold));
            Release(key, shift);
            Transport.Pump();
            Dispatcher.RunAll();
        }
        public void Dispose() { Source.Dispose(); temp.Dispose(); }
    }

    private sealed class Loopback : IZetlKeyHelperTransport
    {
        private Action<KeyHelperMessage> received = null!;
        private readonly ConcurrentQueue<uint> pendingInjection = new();
        public ConcurrentQueue<KeyHelperMessage> Events { get; } = new();
        public ConcurrentQueue<KeyHelperMessage> Commands { get; } = new();
        public ConcurrentQueue<(int, bool)> Injections { get; } = new();
        public KeyHelperGestureEngine? Engine;
        public KeyHelperMessage LatestContext;
        public bool InjectionAccepted = true, DeferInjection, Disposed, FreezeContext, LockOnHello, SleepOnHello;
        public bool Start(Action<KeyHelperMessage> receiver, Action disconnected) { received = receiver; return true; }
        public bool TrySend(KeyHelperMessage message)
        {
            if (Disposed) return false;
            var packet = new byte[KeyHelperProtocol.PacketSize];
            KeyHelperProtocol.Write(packet, message);
            Assert.True(KeyHelperProtocol.TryRead(packet, out message));
            Commands.Enqueue(message);
            switch (message.Kind)
            {
                case KeyHelperMessageKind.Hello:
                    Engine = new(message.Value, message.Extra,
                        (key, shift) => { Injections.Enqueue((key, shift)); return true; },
                        gesture => { Events.Enqueue(gesture); return true; }, () => { });
                    received(LockOnHello ? new(KeyHelperMessageKind.SessionLocked)
                        : SleepOnHello ? new(KeyHelperMessageKind.SessionSleeping) : new(KeyHelperMessageKind.Ready, message.Id));
                    return true;
                case KeyHelperMessageKind.SetContext:
                    if (!FreezeContext) { LatestContext = message; Engine!.SetContext(message); }
                    break;
                case KeyHelperMessageKind.SetTiming: Engine!.UpdateTiming(message.Value, message.Extra); break;
                case KeyHelperMessageKind.SendChord:
                    Injections.Enqueue((message.Value, (message.Flags & 1) != 0));
                    if (DeferInjection) { pendingInjection.Enqueue(message.Id); return true; }
                    received(new(KeyHelperMessageKind.Result, message.Id, InjectionAccepted ? 1 : 0));
                    return true;
            }
            received(new(KeyHelperMessageKind.Result, message.Id, 1));
            return true;
        }
        public void ReplyInjection(bool accepted)
        {
            Assert.True(pendingInjection.TryDequeue(out var id));
            received(new(KeyHelperMessageKind.Result, id, accepted ? 1 : 0));
        }
        public void Pump() { while (Events.TryDequeue(out var message)) Deliver(message); }
        public void Deliver(KeyHelperMessage message) => received(message);
        public void Dispose() { Disposed = true; Engine?.Dispose(); }
    }
}
