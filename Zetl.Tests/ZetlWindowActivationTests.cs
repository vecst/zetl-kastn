extern alias ZetlApp;

using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Xunit;
using Xunit.Abstractions;
using Session = ZetlApp::ZETL.ZetlWindowActivationSession;
using Activation = ZetlApp::ZETL.ZetlWindowActivation;
using Popup = ZetlApp::ZETL.ZetlPopupWindow;
using Coordinator = ZetlApp::ZETL.ZetlPopupCoordinator;
using Watcher = ZetlApp::ZETL.IZetlClickAwayWatcher;

namespace ZETL.Tests;

public sealed class ZetlWindowActivationTests(ITestOutputHelper output)
{
    [AvaloniaFact]
    public void RepeatedStartsKeepOneTimerAndOnlyTheLatestTargetCanRetry()
    {
        using var fixture = new Fixture();
        var retiredTicks = new List<Func<bool>>();
        for (var i = 0; i < 20; i++)
        {
            fixture.Start(i);
            retiredTicks.Add(fixture.Clock.Timers[^1].Tick!);
            Assert.Equal(1, fixture.Clock.ActiveCount);
        }
        foreach (var tick in retiredTicks.Take(19)) Assert.False(tick());
        Assert.Empty(fixture.Retries);
        fixture.Clock.Pulse();
        Assert.Equal(new[] { 19 }, fixture.Retries);
        fixture.Foreground = true;
        fixture.Clock.Pulse();
        Assert.False(fixture.Window.Topmost);
        Assert.Equal(new[] { (2, true) }, fixture.Settled);
        output.WriteLine($"20 activation starts: timers created={fixture.Clock.Timers.Count}, peak active={fixture.Clock.PeakActive}, active after settling={fixture.Clock.ActiveCount}, disposed={fixture.Clock.Timers.Count(timer => timer.Disposed)}");
        Assert.Equal(1, fixture.Clock.PeakActive);
        Assert.Equal(0, fixture.Clock.ActiveCount);
        Assert.All(fixture.Clock.Intervals, interval => Assert.Equal(TimeSpan.FromMilliseconds(60), interval));
    }

    [AvaloniaFact]
    public void ContestedActivationStopsAfterSixPollsAndFiveRetries()
    {
        using var fixture = new Fixture();
        fixture.Start();
        for (var i = 0; i < 10; i++) fixture.Clock.Pulse();
        Assert.Single(fixture.Begins);
        Assert.Equal(5, fixture.Retries.Count);
        Assert.Equal(6, fixture.Probes);
        Assert.Equal(new[] { (6, false) }, fixture.Settled);
        Assert.False(fixture.Window.Topmost);
        Assert.Equal(0, fixture.Clock.ActiveCount);
    }

    [AvaloniaFact]
    public void AlreadyForegroundStillSettlesAtTheFirstPollAfterCleanup()
    {
        using var fixture = new Fixture();
        fixture.Foreground = true;
        fixture.Start(settled: (polls, active) =>
        {
            Assert.False(fixture.Window.Topmost);
            Assert.Equal(0, fixture.Clock.ActiveCount);
            fixture.Settled.Add((polls, active));
        });
        Assert.Empty(fixture.Settled);
        Assert.True(fixture.Window.Topmost);
        fixture.Clock.Pulse();
        Assert.Equal(new[] { (1, true) }, fixture.Settled);
        Assert.Empty(fixture.Retries);
    }

    [AvaloniaTheory]
    [InlineData("close")]
    [InlineData("hide")]
    [InlineData("cancel")]
    [InlineData("cancelled-close")]
    public void RetiredAttemptsCannotQueryOrReassertFocus(string reason)
    {
        using var fixture = new Fixture();
        fixture.Start();
        var stale = fixture.Clock.Timers[^1].Tick!;
        if (reason == "hide") fixture.Window.Hide();
        else if (reason == "cancel") Session.Cancel(fixture.Window);
        else if (reason == "cancelled-close")
        {
            EventHandler<WindowClosingEventArgs> cancel = (_, args) => args.Cancel = true;
            fixture.Window.Closing += cancel;
            fixture.Window.Close();
            fixture.Window.Closing -= cancel;
            Assert.True(fixture.Window.IsVisible);
        }
        else fixture.Window.Close();
        Assert.False(stale());
        Assert.False(fixture.Window.Topmost);
        Assert.Equal(0, fixture.Clock.ActiveCount);
        Assert.Empty(fixture.Retries);
        Assert.Empty(fixture.Settled);
        Assert.Equal(0, fixture.Probes);
    }

    [AvaloniaFact]
    public void EachWindowHasAnIndependentAttempt()
    {
        using var first = new Fixture();
        using var second = new Fixture();
        first.Start();
        second.Start();
        first.Window.Close();
        Assert.Equal(0, first.Clock.ActiveCount);
        Assert.Equal(1, second.Clock.ActiveCount);
        Assert.True(second.Window.Topmost);
        second.Clock.Pulse();
        Assert.Single(second.Retries);
    }

    [AvaloniaFact]
    public void FailedInitialRequestDoesNotStartATimerOrReportSettled()
    {
        using var fixture = new Fixture();
        var session = fixture.Start(begin: () => false);
        session.Dispose();
        Assert.Empty(fixture.Clock.Timers);
        Assert.Empty(fixture.Settled);
        Assert.False(fixture.Window.Topmost);
        fixture.Start();
        Assert.Equal(1, fixture.Clock.ActiveCount);
    }

    [AvaloniaTheory]
    [InlineData("begin")]
    [InlineData("probe")]
    [InlineData("retry")]
    [InlineData("timer")]
    public void FailedCallbacksReleaseTheAttemptAndAllowANewOne(string at)
    {
        using var fixture = new Fixture();
        if (at == "timer")
            Assert.Throws<InvalidOperationException>(() => Session.Start(fixture.Window,
                () => true, () => { }, () => false, (_, _) => { },
                (_, _) => throw new InvalidOperationException("timer")));
        else if (at == "begin")
            Assert.Throws<InvalidOperationException>(() => fixture.Start(begin: () => throw new InvalidOperationException("begin")));
        else
        {
            fixture.Start(probe: at == "probe" ? () => throw new InvalidOperationException("probe") : null,
                retry: at == "retry" ? () => throw new InvalidOperationException("retry") : null);
            Assert.Throws<InvalidOperationException>(fixture.Clock.Pulse);
        }
        Assert.False(fixture.Window.Topmost);
        Assert.Equal(0, fixture.Clock.ActiveCount);
        fixture.Start();
        Assert.Equal(1, fixture.Clock.ActiveCount);
    }

    [AvaloniaFact]
    public void ClosingDuringTheInitialRequestPreventsTimerCreation()
    {
        using var fixture = new Fixture();
        fixture.Start(begin: () => { fixture.Window.Close(); return true; });
        Assert.Empty(fixture.Clock.Timers);
        Assert.False(fixture.Window.Topmost);
    }

    [AvaloniaTheory]
    [InlineData("begin")]
    [InlineData("probe")]
    [InlineData("retry")]
    public void ReentrantReplacementKeepsItsTimerAndSuppressesTheOldSettlement(string at)
    {
        using var fixture = new Fixture();
        Action replace = () => fixture.Start(2);
        var old = fixture.Start(1,
            begin: at == "begin" ? () => { replace(); return true; } : null,
            probe: at == "probe" ? () => { replace(); return true; } : null,
            retry: at == "retry" ? replace : null);
        if (at != "begin") fixture.Clock.Pulse();
        old.Dispose();
        Assert.True(fixture.Window.Topmost);
        Assert.Equal(1, fixture.Clock.ActiveCount);
        Assert.Empty(fixture.Settled);
        fixture.Clock.Pulse();
        Assert.Equal(new[] { 2 }, fixture.Retries);
    }

    [AvaloniaFact]
    public void ACallbackBeforeTimerCreationReturnsStillDisposesTheReturnedTimer()
    {
        using var fixture = new Fixture();
        Session.Start(fixture.Window, () => true, () => { }, () => true, (_, _) => { },
            (tick, interval) =>
            {
                Assert.False(tick());
                return fixture.Clock.Run(tick, interval);
            });
        Assert.Equal(0, fixture.Clock.ActiveCount);
        Assert.False(fixture.Window.Topmost);
    }

    [AvaloniaFact]
    public async Task RealDispatcherTimerOnlySettlesTheReplacementAttempt()
    {
        using var fixture = new Fixture();
        var oldProbes = 0;
        var oldSettled = 0;
        var settled = new TaskCompletionSource<int>();
        Session.Start(fixture.Window, () => true, () => { }, () => { oldProbes++; return false; },
            (_, _) => oldSettled++);
        Session.Start(fixture.Window, () => true, () => { }, () => true,
            (polls, active) => { Assert.True(active); settled.SetResult(polls); });
        Assert.Equal(1, await settled.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(0, oldProbes);
        Assert.Equal(0, oldSettled);
        Assert.False(fixture.Window.Topmost);
    }

    [AvaloniaFact]
    public void SettledSessionsAreNotRetainedByAnOpenWindowsClosingEvent()
    {
        using var fixture = new Fixture();
        var weak = StartAndSettle(fixture.Window, fixture.Clock);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(weak.IsAlive);
        GC.KeepAlive(fixture.Window);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference StartAndSettle(Window window, Clock clock)
    {
        var session = Session.Start(window, () => true, () => { }, () => true, (_, _) => { }, clock.Run);
        clock.Pulse();
        return new(session);
    }

    [AvaloniaFact]
    public void PopupCompletionCancelsActivationBeforeRestoringTheCaller()
    {
        var window = new FocusPopup(new TextBox());
        var clock = new Clock();
        var retries = 0;
        using var owner = new Coordinator(_ => { }, _ => new NoWatcher(),
            showWindow: (popup, _) => { popup.ShowActivated = false; popup.Show(); });
        owner.Show(window, "caller", "Test", () =>
        {
            Assert.True(window.IsVisible);
            clock.Pulse(); // A nested message pump during foreground handoff.
            Assert.Equal(0, retries);
            Assert.Equal(0, clock.ActiveCount);
            Assert.False(window.Topmost);
        });
        Session.Start(window, () => true, () => retries++, () => false, (_, _) => { }, clock.Run);
        try { window.Close(); }
        finally { Session.Cancel(window); if (window.IsVisible) window.Close(); }
    }

    [AvaloniaFact]
    public void X11FocusRepairPreservesFocusAlreadyInsideTheWindow()
    {
        var preferred = new TextBox();
        var editing = new TextBox();
        var window = new FocusPopup(preferred) { Content = new StackPanel { Children = { preferred, editing } }, ShowActivated = false };
        try
        {
            window.Show();
            Assert.True(editing.Focus());
            Activation.EnsureKeyboardFocus(window);
            Assert.Same(editing, window.FocusManager!.GetFocusedElement());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void X11FocusRepairUsesThePreferredControlWhenAnotherWindowHasFocus()
    {
        var preferred = new TextBox();
        var window = new FocusPopup(preferred) { ShowActivated = false };
        var otherText = new TextBox();
        var other = new Window { Content = otherText, ShowActivated = false };
        try
        {
            window.Show();
            other.Show();
            Assert.True(otherText.Focus());
            Activation.EnsureKeyboardFocus(window);
            Assert.Same(preferred, window.FocusManager!.GetFocusedElement());
        }
        finally { other.Close(); window.Close(); }
    }

    [AvaloniaFact]
    public void X11FocusRepairUsesAListRowRatherThanTheListItself()
    {
        var list = new ListBox { ItemsSource = new[] { "one", "two" }, SelectedIndex = 1 };
        var window = new FocusPopup(list) { ShowActivated = false };
        var other = new Window { Content = new TextBox(), ShowActivated = false };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            other.Show();
            Assert.True(((TextBox)other.Content!).Focus());
            var row = list.ContainerFromIndex(1);
            Assert.NotNull(row);
            Activation.EnsureKeyboardFocus(window);
            Assert.Same(row, window.FocusManager!.GetFocusedElement());
        }
        finally { other.Close(); window.Close(); }
    }

    private sealed class FocusPopup(Control preferred) : Popup
    {
        internal override IInputElement? InitialFocusElement => preferred;
        protected override bool IsDismissSuppressed => false;
        protected override void OnClickAwayDismiss() => Close();
        protected override void OnOpened(EventArgs args)
        {
            Content ??= preferred;
            base.OnOpened(args);
        }
    }

    private sealed class NoWatcher : Watcher
    {
        public void Start() { }
        public void Stop() { }
    }

    private sealed class Fixture : IDisposable
    {
        public Window Window { get; } = new() { ShowActivated = false };
        public Clock Clock { get; } = new();
        public bool Foreground { get; set; }
        public List<int> Begins { get; } = [];
        public List<int> Retries { get; } = [];
        public List<(int, bool)> Settled { get; } = [];
        public int Probes { get; private set; }
        public Fixture() => Window.Show();

        public IDisposable Start(int target = 0, Func<bool>? begin = null, Action? retry = null,
            Func<bool>? probe = null, Action<int, bool>? settled = null) =>
            Session.Start(Window, begin ?? (() => { Begins.Add(target); return true; }),
                retry ?? (() => Retries.Add(target)), probe ?? (() => { Probes++; return Foreground; }),
                settled ?? ((polls, active) => Settled.Add((polls, active))), Clock.Run);

        public void Dispose()
        {
            Session.Cancel(Window);
            Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private sealed class Clock
    {
        public List<Timer> Timers { get; } = [];
        public List<TimeSpan> Intervals { get; } = [];
        public int ActiveCount => Timers.Count(timer => !timer.Disposed);
        public int PeakActive { get; private set; }
        public IDisposable Run(Func<bool> tick, TimeSpan interval)
        {
            var timer = new Timer(tick);
            Timers.Add(timer);
            Intervals.Add(interval);
            PeakActive = Math.Max(PeakActive, ActiveCount);
            return timer;
        }
        public void Pulse()
        {
            foreach (var timer in Timers.ToArray())
                if (timer.Tick is { } tick && !tick()) timer.Dispose();
        }
    }

    private sealed class Timer(Func<bool> tick) : IDisposable
    {
        public Func<bool>? Tick { get; private set; } = tick;
        public bool Disposed => Tick is null;
        public void Dispose() => Tick = null;
    }
}
