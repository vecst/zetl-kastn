extern alias ZetlApp;

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Xunit;
using ZetlMenuCommand = ZetlApp::ZETL.ZetlMenuCommand;
using ZetlTrayController = ZetlApp::ZETL.ZetlTrayController;

namespace ZETL.Tests;

public sealed class ZetlTrayControllerTests
{
    [AvaloniaFact]
    public void DisconnectedHelperOverridesActiveAndReplayTrayStatusUntilReconnect()
    {
        using var fixture = new Fixture();
        fixture.Store.CreateProject("Main", ["Inbox"], "Inbox");
        Dispatcher.UIThread.RunJobs();
        fixture.Tray.SetShortcutsOff(true);
        Assert.Contains("shortcuts off", fixture.Tray.Icon.ToolTipText);
        fixture.Store.SetBucketKind(fixture.Store.GetActiveBucket(false)!, "Replay");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("shortcuts off", fixture.Tray.Icon.ToolTipText);
        fixture.Tray.SetShortcutsOff(false);
        Assert.Equal("Zetl — replay mode", fixture.Tray.Icon.ToolTipText);
    }

    [AvaloniaFact]
    public void LaneChangesRefreshTheTrayWithReplayTakingPriority()
    {
        using var fixture = new Fixture();
        var tray = fixture.Tray;
        var store = fixture.Store;
        var idleIcon = tray.Icon.Icon;
        Assert.Equal("Zetl — not capturing copies", tray.Icon.ToolTipText);

        store.CreateProject("Main", ["Inbox"], "Inbox");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Zetl — project active", tray.Icon.ToolTipText);
        var activeIcon = tray.Icon.Icon;
        Assert.NotSame(idleIcon, activeIcon);

        fixture.Coordinator.TogglePassThrough(shifted: false);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Zetl — pass-through on for now", tray.Icon.ToolTipText);
        Assert.NotSame(activeIcon, tray.Icon.Icon);

        store.CreateProject("Shift", ["Queue"], "Queue", shifted: true);
        store.SetBucketKind(store.GetActiveBucket(shifted: true)!, "Replay");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Zetl — replay mode", tray.Icon.ToolTipText);

        store.ClearActiveProject(shifted: true);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Zetl — pass-through on for now", tray.Icon.ToolTipText);

        fixture.Coordinator.TogglePassThrough(shifted: false);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Zetl — project active", tray.Icon.ToolTipText);
        Assert.Same(activeIcon, tray.Icon.Icon);

        store.ClearActiveProject();
        Dispatcher.UIThread.RunJobs();
        Assert.Same(idleIcon, tray.Icon.Icon);
        Assert.Equal("Zetl — not capturing copies", tray.Icon.ToolTipText);
    }

    [AvaloniaFact]
    public void IdleCopySettingRefreshesTheTooltipWithoutChangingTheIcon()
    {
        using var fixture = new Fixture();
        var icon = fixture.Tray.Icon.Icon;
        fixture.Store.Defaults = fixture.Store.Defaults with { IdleCopyCapture = ZetlIdleCopyCapture.Journal };
        fixture.Tray.Refresh();

        Assert.Equal("Zetl — capturing copies to the Journal", fixture.Tray.Icon.ToolTipText);
        Assert.Same(icon, fixture.Tray.Icon.Icon);
        fixture.Tray.Refresh();
        Assert.Same(icon, fixture.Tray.Icon.Icon);
    }

    [AvaloniaFact]
    public void PersistentPassThroughDoesNotTintTheIcon()
    {
        using var fixture = new Fixture(passThrough: true);
        fixture.Store.CreateProject("Main", ["Inbox"], "Inbox");
        Dispatcher.UIThread.RunJobs();
        Assert.True(fixture.Coordinator.IsPassThroughOn(false));
        Assert.Equal("Zetl — project active", fixture.Tray.Icon.ToolTipText);

        fixture.Coordinator.TogglePassThrough(shifted: false);
        Dispatcher.UIThread.RunJobs();
        Assert.False(fixture.Coordinator.IsPassThroughOn(false));
        Assert.Equal("Zetl — project active", fixture.Tray.Icon.ToolTipText);
    }

    [AvaloniaFact]
    public void DoubleClickConsumesThePairAndRespectsThePlatformThreshold()
    {
        using var fixture = new Fixture();
        var start = new DateTime(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);
        fixture.Tray.HandleClick(start, 500);
        Assert.Equal(0, fixture.BoardOpens);
        fixture.Tray.HandleClick(start.AddMilliseconds(500), 500);
        Assert.Equal(1, fixture.BoardOpens);
        fixture.Tray.HandleClick(start.AddMilliseconds(600), 500);
        Assert.Equal(1, fixture.BoardOpens);
        fixture.Tray.HandleClick(start.AddMilliseconds(1101), 500);
        Assert.Equal(1, fixture.BoardOpens);
        fixture.Tray.HandleClick(start.AddMilliseconds(1200), 500);
        Assert.Equal(2, fixture.BoardOpens);
    }

    [AvaloniaFact]
    public void MenuKeepsCommandOrderAndSeparatorsWithoutRunningActions()
    {
        using var fixture = new Fixture();
        var items = fixture.Tray.Icon.Menu!.Items;
        Assert.Equal(3, items.Count);
        Assert.Equal("Open Board", Assert.IsType<NativeMenuItem>(items[0]).Header);
        Assert.IsType<NativeMenuItemSeparator>(items[1]);
        Assert.Equal("Settings", Assert.IsType<NativeMenuItem>(items[2]).Header);
        fixture.Tray.PrepareMenu();
        Assert.Equal(0, fixture.BoardOpens);
        Assert.Equal(0, fixture.SettingsOpens);
    }

    [AvaloniaFact]
    public void ShutdownIgnoresQueuedRefreshesAndLateClicks()
    {
        using var fixture = new Fixture();
        var tooltip = fixture.Tray.Icon.ToolTipText;
        fixture.Store.CreateProject("Main", ["Inbox"], "Inbox");
        fixture.Tray.Dispose();
        Dispatcher.UIThread.RunJobs();
        fixture.Coordinator.TogglePassThrough(shifted: false);
        fixture.Store.ClearActiveProject();
        Dispatcher.UIThread.RunJobs();
        fixture.Tray.Refresh();
        fixture.Tray.PrepareMenu();
        fixture.Tray.HandleClick(DateTime.UtcNow, 500);
        fixture.Tray.HandleClick(DateTime.UtcNow, 500);

        Assert.False(fixture.Tray.Icon.IsVisible);
        Assert.Equal(tooltip, fixture.Tray.Icon.ToolTipText);
        Assert.Equal(0, fixture.BoardOpens);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TempStateFile temp = new();
        public ZetlStateStore Store { get; }
        public ZetlShortcutCoordinator Coordinator { get; }
        public ZetlTrayController Tray { get; }
        public int BoardOpens { get; private set; }
        public int SettingsOpens { get; private set; }

        public Fixture(bool passThrough = false)
        {
            Store = new ZetlStateStore(temp.Path);
            Coordinator = ZetlTestSupport.CreateShortcutCoordinator(
                Store, new FakeClipboard(null, changeToken: 1), new FakeNotificationSink(), out _, out _,
                passThrough: passThrough).Inner;
            Tray = new ZetlTrayController(Store, Coordinator,
                [new("Open Board", () => BoardOpens++), ZetlMenuCommand.Separator,
                 new("Settings", () => SettingsOpens++)],
                () => BoardOpens++, _ => { });
        }

        public void Dispose()
        {
            Tray.Dispose();
            Dispatcher.UIThread.RunJobs();
            temp.Dispose();
        }
    }
}
