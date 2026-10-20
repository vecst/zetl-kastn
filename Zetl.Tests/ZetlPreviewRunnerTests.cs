extern alias ZetlApp;

using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Xunit;
using Runner = ZetlApp::ZETL.ZetlPreviewRunner;
using Placement = ZetlApp::ZETL.ZetlWindowPlacement;
using Popup = ZetlApp::ZETL.ZetlPopupWindow;
using HoldLab = ZetlApp::ZETL.ZetlHoldLabWindow;

namespace ZETL.Tests;

public sealed class ZetlPreviewRunnerTests
{
    [AvaloniaTheory]
    [InlineData("--open-board")]
    [InlineData("--preview=")]
    [InlineData("--preview=  ")]
    public void NonPreviewArgumentsDoNotCreateAProfileOrChangeLifetime(string argument)
    {
        using var fixture = new Fixture();
        Assert.False(fixture.Start(argument, "--theme=dark", "--popup-opacity=60"));
        Assert.Null(fixture.MainWindow);
        Assert.False(Directory.Exists(fixture.PreviewRoot));
        Assert.Equal(fixture.OriginalOpacity, Placement.PopupOpacityPercent);
        Assert.Equal(fixture.OriginalVariant, fixture.Application.RequestedThemeVariant);
    }

    [AvaloniaTheory]
    [InlineData("project", "ProjectSetupWindow")]
    [InlineData("export", "ProjectExportWindow")]
    [InlineData("settings", "ZetlSettingsWindow")]
    [InlineData("bucket", "BucketSettingsWindow")]
    [InlineData("prompt", "TextPromptWindow")]
    [InlineData("notifications", "NotificationHistoryWindow")]
    [InlineData("toast", "ToastWindow")]
    [InlineData("board", "BoardWindow")]
    [InlineData("board-shift", "BoardWindow")]
    [InlineData("compile", "CompileWindow")]
    [InlineData("note-shortcut", "NoteCaptureWindow")]
    [InlineData("note-image", "NoteCaptureWindow")]
    [InlineData("quick-note-shortcut", "NoteCaptureWindow")]
    [InlineData("theme", "ZetlSettingsWindow")]
    [InlineData("hold-indicator", "Window")]
    [InlineData("hold-lab", "ZetlHoldLabWindow")]
    [InlineData("tutorial", "ZetlTutorialWindow")]
    [InlineData("hold-actions", "ZetlSettingsWindow")]
    [InlineData("theme-board", "BoardWindow")]
    [InlineData("unknown-preview", "NoteCaptureWindow")]
    public void ScenariosCreateTheirExistingWindowsAgainstDisposableData(string scenario, string typeName)
    {
        using var fixture = new Fixture();
        Assert.True(fixture.Start($"--preview={scenario}"));
        var window = fixture.MainWindow!;
        Assert.Equal(typeName, window.GetType().Name);
        if (scenario == "theme-board") Assert.Empty(fixture.Revealed);
        else Assert.Same(window, Assert.Single(fixture.Revealed));
        window.ShowActivated = false;
        window.Show();
        Dispatcher.UIThread.RunJobs();

        if (scenario == "theme-board")
        {
            var editor = Assert.Single(window.OwnedWindows);
            Assert.Equal("ZetlSettingsWindow", editor.GetType().Name);
            Assert.Equal(4, editor.FindControl<ListBox>("settingsTabList")!.SelectedIndex);
        }
        if (scenario == "theme") Assert.Equal(4, window.FindControl<ListBox>("settingsTabList")!.SelectedIndex);
        if (scenario == "hold-actions") Assert.Equal(3, window.FindControl<ListBox>("settingsTabList")!.SelectedIndex);
        if (scenario is "note-shortcut" or "quick-note-shortcut") Assert.True(((Popup)window).DismissOnDeactivate);
        if (scenario == "note-image") Assert.True(window.FindControl<Grid>("imageCapturePanel")!.IsVisible);
        if (scenario == "board-shift") Assert.Contains("Shift", window.Title);
        if (scenario == "hold-lab")
        {
            var panel = ((HoldLab)window).Panel;
            Assert.Equal(20, ((List<double>)panel.GetType().GetField("taps", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!).Count);
            Assert.Equal(15, ((List<double>)panel.GetType().GetField("holds", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(panel)!).Count);
        }
        fixture.Close();
        Assert.False(Directory.Exists(fixture.Profile));
    }

    [AvaloniaFact]
    public void PreviewKeepsSeededDataOutOfTheRequestedRealProfile()
    {
        using var fixture = new Fixture();
        var realProfile = Path.Combine(fixture.Root, "real-profile");
        var settingsPath = Path.Combine(realProfile, "settings.json");
        var contents = "{\"themeVariant\":\"Light\",\"lastTemplateId\":\"keep-me\"}";
        Directory.CreateDirectory(realProfile);
        File.WriteAllText(settingsPath, contents);
        Assert.True(fixture.Start("--preview=compile", $"--data-dir={realProfile}", "--open-board"));
        Assert.Equal("CompileWindow", fixture.MainWindow!.GetType().Name);
        var store = new ZetlStateStore(Path.Combine(fixture.Profile, "state.json"));
        var project = store.State.Projects.Single(item => item.Name == "Preview");
        var inbox = project.Buckets.Single(item => item.Name == "Inbox");
        Assert.Contains(inbox.Slips, slip => slip.Text == "Review the Linux port roadmap." && slip.HasCaptureOrigin);
        Assert.Contains(inbox.Slips, slip => slip.IsImage && store.ReadImageAsset(project, slip) is { Length: > 0 });
        Assert.Single(inbox.Slips.Where(slip => slip.Text == "Current-session compile preview."));
        Assert.Contains(project.Buckets, bucket => bucket.Name == "Nested" && bucket.ParentBucketId == inbox.Id);
        Assert.Equal("Second Project", store.GetActiveProject(shifted: true)!.Name);
        Assert.Contains(store.State.Projects.SelectMany(item => item.Buckets).SelectMany(item => item.Slips),
            slip => slip.Text == "Compile from another project.");
        var template = Assert.Single(new ZetlTemplateStore(Path.Combine(fixture.Profile, "templates")).LoadAll()
            .Where(item => item.Id == "preview-research"));
        Assert.Equal(new[] { "Sources", "Ideas" }, template.Buckets.Select(item => item.Name));
        fixture.Close();
        Assert.Equal(contents, File.ReadAllText(settingsPath));
        Assert.Single(Directory.GetFileSystemEntries(realProfile));
        Assert.False(Directory.Exists(fixture.Profile));
    }

    [AvaloniaTheory]
    [InlineData("note-shortcut", "saveButton", true)]
    [InlineData("note-shortcut", "cancelButton", false)]
    [InlineData("compile", "copyButton", true)]
    [InlineData("compile", "cancelButton", false)]
    public void NoteAndComposeResultsKeepTheirExistingJsonShape(string scenario, string button, bool saved)
    {
        using var fixture = new Fixture();
        var resultPath = Path.Combine(fixture.Root, "results", "closed.json");
        Assert.True(fixture.Start($"--preview={scenario}", $"--preview-result={resultPath}"));
        var window = fixture.MainWindow!;
        window.ShowActivated = false;
        window.Show();
        window.FindControl<Button>(button)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        using var json = JsonDocument.Parse(File.ReadAllText(resultPath));
        Assert.Equal(2, json.RootElement.EnumerateObject().Count());
        Assert.Equal(saved, json.RootElement.GetProperty("Saved").GetBoolean());
        Assert.False(json.RootElement.GetProperty("ClosedByDeactivate").GetBoolean());
        Assert.Contains(Environment.NewLine, File.ReadAllText(resultPath));
    }

    [AvaloniaFact]
    public void OtherWindowsDoNotWriteNoteCompletionResults()
    {
        using var fixture = new Fixture();
        var resultPath = Path.Combine(fixture.Root, "not-a-note.json");
        Assert.True(fixture.Start("--preview=board", $"--preview-result={resultPath}"));
        fixture.MainWindow!.Show();
        fixture.Close();
        Assert.False(File.Exists(resultPath));
    }

    [AvaloniaFact]
    public void ArgumentNamesAreCaseInsensitiveAndTheFirstPreviewValueWins()
    {
        using var fixture = new Fixture();
        Assert.True(fixture.Start("--PREVIEW=HOLD-INDICATOR", "--preview=board", "--DETAILED"));
        var window = fixture.MainWindow!;
        Assert.Equal("Hold indicator preview", window.Title);
        var detailed = Assert.IsType<CheckBox>(((StackPanel)window.Content!).Children[^1]);
        Assert.True(detailed.IsChecked);
    }

    [AvaloniaFact]
    public void ThemeAndPopupOptionsRemainPreviewOnly()
    {
        using var fixture = new Fixture();
        Assert.True(fixture.Start("--preview=theme", "--THEME=LIGHT", "--theme-id=unknown-theme",
            "--popup-position=BottomRight", "--popup-opacity=12"));
        Assert.Equal(ThemeVariant.Light, fixture.Application.RequestedThemeVariant);
        Assert.Equal(ZetlScreenAnchor.BottomRight, Placement.PopupPosition);
        Assert.Equal(60, Placement.PopupOpacityPercent);
        Assert.False(File.Exists(Path.Combine(fixture.Profile, "settings.json")));
    }

    [AvaloniaFact]
    public void SeparatePreviewRootsAndRepeatedExitCannotRemoveAnotherProfile()
    {
        using var first = new Fixture();
        using var second = new Fixture();
        Assert.True(first.Start("--preview=prompt"));
        Assert.True(second.Start("--preview=prompt"));
        Assert.NotEqual(first.Profile, second.Profile);
        first.Close();
        first.Close();
        Assert.False(Directory.Exists(first.Profile));
        Assert.True(Directory.Exists(second.Profile));
    }

    [AvaloniaFact]
    public void FirstEmptyPreviewValueDoesNotSelectALaterScenario()
    {
        using var fixture = new Fixture();
        Assert.False(fixture.Start("--preview=", "--preview=board"));
        Assert.False(Directory.Exists(fixture.PreviewRoot));
        Assert.Null(fixture.MainWindow);
    }

    [AvaloniaTheory]
    [InlineData("3", "Copy")]
    [InlineData("999", "Welcome")]
    [InlineData("invalid", "Welcome")]
    public void TutorialStepUsesTheCapturedArguments(string value, string expected)
    {
        using var fixture = new Fixture();
        Assert.True(fixture.Start("--preview=tutorial", $"--TUTORIAL-STEP={value}"));
        var window = fixture.MainWindow!;
        Assert.Equal(expected, window.GetType().GetField("step", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!.ToString());
    }

    [AvaloniaFact]
    public void FailedInitializationCleansItsTemporaryProfile()
    {
        using var fixture = new Fixture();
        Window? created = null;
        try
        {
            Assert.Throws<InvalidOperationException>(() => Runner.TryCreate(fixture.Application,
                ["--preview=prompt"], fixture.PreviewRoot,
                (window, _) => { created = window; throw new InvalidOperationException("reveal failed"); }));
            Assert.False(Directory.Exists(fixture.Profile));
        }
        finally { created?.Close(); }
    }

    [AvaloniaFact]
    public void DisposedRunnerDoesNotDeleteARecreatedProfile()
    {
        using var fixture = new Fixture();
        var runner = Runner.TryCreate(fixture.Application, ["--preview=prompt"], fixture.PreviewRoot, (_, _) => { })!;
        runner.MainWindow.Close();
        runner.Dispose();
        Assert.False(Directory.Exists(fixture.Profile));
        Directory.CreateDirectory(fixture.Profile);
        var marker = Path.Combine(fixture.Profile, "new-owner.txt");
        File.WriteAllText(marker, "keep");
        runner.Dispose();
        Assert.Equal("keep", File.ReadAllText(marker));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TempStateFile temp = new();
        public string Root => Path.GetDirectoryName(temp.Path)!;
        public string PreviewRoot => Path.Combine(Root, "previews");
        public string Profile => Path.Combine(PreviewRoot, "ZetlAvaloniaPreview", $"instance-{Environment.ProcessId}");
        public Application Application { get; } = new();
        public Window? MainWindow { get; private set; }
        private Runner? runner;
        public List<Window> Revealed { get; } = [];
        public string OriginalPosition { get; } = Placement.PopupPosition;
        public int OriginalOpacity { get; } = Placement.PopupOpacityPercent;
        public ThemeVariant? OriginalVariant { get; }

        public Fixture() => OriginalVariant = Application.RequestedThemeVariant;

        public bool Start(params string[] args)
        {
            runner = Runner.TryCreate(Application, args, PreviewRoot, (window, _) => Revealed.Add(window));
            MainWindow = runner?.MainWindow;
            return runner is not null;
        }

        public void Close()
        {
            if (MainWindow is { } main)
            {
                foreach (var child in main.OwnedWindows.ToArray()) child.Close();
                main.Close();
                MainWindow = null;
            }
            runner?.Dispose();
        }

        public void Dispose()
        {
            Close();
            Dispatcher.UIThread.RunJobs();
            Placement.PopupPosition = OriginalPosition;
            Placement.PopupOpacityPercent = OriginalOpacity;
            temp.Dispose();
        }
    }

}
