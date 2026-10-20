extern alias ZetlApp;

using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Xunit;
using ZetlSettingsWindow = ZetlApp::ZETL.ZetlSettingsWindow;
using ZetlThemeEditorSession = ZetlApp::ZETL.ZetlThemeEditorSession;

namespace ZETL.Tests;

public sealed class ZetlSettingsEditingTests
{
    [AvaloniaFact]
    public void ApplyCopiesTheEditedSettingsAndPreservesNewerWorkflowPreferences()
    {
        using var fixture = new Fixture();
        var source = new ZetlAppSettings
        {
            ToastDisplayMs = 1200, AutoCaptureOnCopy = false, PassThrough = true,
            QuickNoteToClipboard = true, ReplayResumeClipboard = false,
            CaptureOriginDetail = ZetlCaptureOriginDetail.ApplicationOnly,
            DefaultProjectBuckets = ["Research", "Quotes"], DefaultCompileMode = "Plain",
            ComposeCtrlEnterPastes = false, DefaultTsvRowLength = 7,
            DayStartHour = 3, JournalAutoReturnHours = 4, IdleCopyCapture = ZetlIdleCopyCapture.Journal,
            PopupPosition = ZetlScreenAnchor.BottomRight, PopupOpacityPercent = 82,
            HoldIndicatorStyle = ZetlHoldIndicatorStyle.Ring, HoldIndicatorPosition = ZetlScreenAnchor.BottomLeft,
            JournalInterval = ZetlJournalInterval.Monthly, KastnAutosave = false,
            KastnStartup = ZetlKastnStartup.LastProject, KastnDefaultViewId = fixture.Views.LoadAll()[0].Id,
            KastnMainLaneLabel = "Work", KastnAlternateLaneLabel = "Personal",
            KastnMinimizeAfterTemplate = false, KastnTemporaryTemplateLaneDefault = ZetlStateRules.ShiftLane,
            KastnCloseToTray = false, KastnPreferSlipKindOverBucketKind = true,
            LogRetentionDays = 30, LogMaxNotesPerDay = 3000, LogFlushIntervalMs = 2000, MaxUndoActions = 200,
            UntitledSlipTitle = "New slip", MaxSlipLabelLength = 42, PdfPageFormat = "A4", PdfFontSize = 14,
            HoldDelayMs = 600, RepeatSuppressionDelayMs = 65, ClipboardPollIntervalMs = 30,
            ClipboardObservationTimeoutMs = 750, AutoCaptureClipboardTimeoutMs = 120,
            PopClipboardDelayMs = 250, ReplayClipboardRestoreDelayMs = 300, DownloadTimeoutSeconds = 20
        };
        var rule = ZetlGestureRules.Defaults.First(rule => rule.Kind == ZetlGestureKind.Hold
            && rule.KeyCode == Chordl.ChordlKeys.VK_B && ZetlGestureRules.IsEditable(rule));
        source.HoldActionRules = ZetlGestureRules.Overrides([rule with { ActionId = ZetlGestureActions.Native }]);
        var window = fixture.Window(source, withThemes: false);

        // These fields can change while the settings window is open. Applying
        // the edited controls must merge into the latest settings object.
        var current = new ZetlAppSettings
        {
            HasSeenFirstRun = true, TutorialState = ZetlTutorialState.Completed,
            LastTemplateId = "new-template", ThemeId = "saved-theme", ThemeVariant = "Light",
            ComposeHeadings = false
        };
        source.HasSeenFirstRun = current.HasSeenFirstRun;
        source.TutorialState = current.TutorialState;
        source.LastTemplateId = current.LastTemplateId;
        source.ThemeId = current.ThemeId;
        source.ThemeVariant = current.ThemeVariant;
        source.ComposeHeadings = current.ComposeHeadings;
        window.ApplyTo(current);

        Assert.Equal(JsonSerializer.Serialize(source, JsonFile.Options), JsonSerializer.Serialize(current, JsonFile.Options));
    }

    [AvaloniaFact]
    public void CancelRestoresPreviewWithoutSavingGeneralSettings()
    {
        using var fixture = new Fixture();
        var before = File.ReadAllText(fixture.Settings.SettingsPath);
        var window = fixture.Window();
        Assert.Equal("Dark", window.FindControl<ComboBox>("variantBox")!.SelectedItem);
        window.Show();
        window.FindControl<CheckBox>("passThroughBox")!.IsChecked = true;
        SelectTheme(window, ZetlThemeDefaults.DuskId, "Light");
        Assert.Equal(ZetlThemeDefaults.DuskId, fixture.Manager.CurrentTheme.Id);
        Click(window, "cancelButton");

        Assert.False(window.Saved);
        Assert.Equal(ZetlThemeDefaults.BuiltInId, fixture.Manager.CurrentTheme.Id);
        Assert.Equal("Dark", fixture.Manager.CurrentVariant);
        Assert.False(fixture.Settings.Settings.PassThrough);
        Assert.Equal(before, File.ReadAllText(fixture.Settings.SettingsPath));
    }

    [AvaloniaFact]
    public void InvalidThemeFieldsCannotPreviewOrCommitATheme()
    {
        using var fixture = new Fixture();
        var before = File.ReadAllText(fixture.Settings.SettingsPath);
        var window = fixture.Window();
        window.Show();
        window.FindControl<TextBox>("themeAccentBox")!.Text = "invalid color";
        Click(window, "themeSaveButton");

        Assert.True(window.FindControl<TextBlock>("themeValidationText")!.IsVisible);
        Assert.Equal(ZetlThemeDefaults.Create().Dark.Accent, fixture.Manager.CurrentTheme.Dark.Accent);
        Assert.Equal(before, File.ReadAllText(fixture.Settings.SettingsPath));
        Click(window, "cancelButton");
        Assert.Equal("Dark", fixture.Manager.CurrentVariant);
    }

    [AvaloniaFact]
    public void MainSaveAppliesGeneralEditsAndRollsBackAnUncommittedThemePreview()
    {
        using var fixture = new Fixture();
        var window = fixture.Window();
        window.Show();
        window.FindControl<CheckBox>("passThroughBox")!.IsChecked = true;
        SelectTheme(window, ZetlThemeDefaults.DuskId, "Light");
        Click(window, "saveButton");
        Assert.True(window.Saved);
        window.ApplyTo(fixture.Settings.Settings);
        fixture.Settings.Save();

        Assert.True(fixture.Settings.Settings.PassThrough);
        Assert.Equal(ZetlThemeDefaults.BuiltInId, fixture.Manager.CurrentTheme.Id);
        Assert.Equal("Dark", fixture.Manager.CurrentVariant);
        Assert.Equal(ZetlThemeDefaults.BuiltInId, fixture.Settings.Settings.ThemeId);
        Assert.Equal("Dark", fixture.Settings.Settings.ThemeVariant);
    }

    [AvaloniaFact]
    public void ThemeSaveSurvivesLaterPreviewAndMainCancel()
    {
        using var fixture = new Fixture();
        var window = fixture.Window();
        window.Show();
        SelectTheme(window, ZetlThemeDefaults.DuskId, "Light");
        Click(window, "themeSaveButton");
        Assert.Equal(ZetlThemeDefaults.DuskId, fixture.Settings.Settings.ThemeId);
        SelectTheme(window, ZetlThemeDefaults.BuiltInId, "Dark");
        Click(window, "cancelButton");

        Assert.False(window.Saved);
        Assert.Equal(ZetlThemeDefaults.DuskId, fixture.Manager.CurrentTheme.Id);
        Assert.Equal("Light", fixture.Manager.CurrentVariant);
        var saved = new ZetlAppSettingsStore(fixture.Settings.SettingsPath).Settings;
        Assert.Equal(ZetlThemeDefaults.DuskId, saved.ThemeId);
        Assert.Equal("Light", saved.ThemeVariant);
    }

    [AvaloniaFact]
    public void SaveAsCreatesACustomBaselineAndKeepsCatalogAndLaterEditsSeparate()
    {
        using var fixture = new Fixture();
        var session = fixture.Session();
        var catalog = fixture.Themes.Resolve(ZetlThemeDefaults.BuiltInId);
        session.Select(catalog);
        session.WorkingTheme.Dark.Accent = "#12ABEF";
        session.ChangeVariant("Dark");
        session.Preview();
        Assert.True(session.RequiresSaveAs);
        Assert.NotEqual(session.WorkingTheme.Dark.Accent, catalog.Dark.Accent);

        session.SaveAs("Research colors");
        var id = session.WorkingTheme.Id;
        Assert.False(ZetlThemeDefaults.IsBuiltIn(id));
        Assert.Equal("#12ABEF", fixture.Themes.Resolve(id).Dark.Accent);
        session.WorkingTheme.Dark.Accent = "#FEDCBA";
        session.MarkDirty();
        session.Preview();
        session.RestoreBaseline();

        Assert.Equal(id, fixture.Manager.CurrentTheme.Id);
        Assert.Equal("#12ABEF", fixture.Manager.CurrentTheme.Dark.Accent);
        Assert.Equal(id, new ZetlAppSettingsStore(fixture.Settings.SettingsPath).Settings.ThemeId);
    }

    [AvaloniaFact]
    public void CustomResetAndImportExportDoNotCommitTheActiveChoice()
    {
        using var fixture = new Fixture();
        var session = fixture.Session();
        session.SaveAs("Research colors");
        var id = session.WorkingTheme.Id;
        session.WorkingTheme.Dark.Accent = "#12ABEF";
        session.Reset();
        Assert.Equal(id, session.WorkingTheme.Id);
        Assert.Equal("Research colors", session.WorkingTheme.Name);
        Assert.Equal(ZetlThemeDefaults.Create().Dark.Accent, session.WorkingTheme.Dark.Accent);

        var path = Path.Combine(fixture.Root, "exported.json");
        session.Export(path);
        var imported = session.Import(path);
        Assert.NotEqual(id, imported.Id);
        session.Select(imported);
        session.ChangeVariant("Light");
        session.Preview();
        session.RestoreBaseline();

        Assert.Equal(id, fixture.Manager.CurrentTheme.Id);
        Assert.Equal(id, fixture.Settings.Settings.ThemeId);
        Assert.Equal("Dark", fixture.Manager.CurrentVariant);
    }

    private static void SelectTheme(ZetlSettingsWindow window, string id, string variant)
    {
        var box = window.FindControl<ComboBox>("themeBox")!;
        box.SelectedItem = box.Items.Cast<ZetlThemeDocument>().Single(theme => theme.Id == id);
        window.FindControl<ComboBox>("variantBox")!.SelectedItem = variant;
    }

    private static void Click(ZetlSettingsWindow window, string name) =>
        window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private sealed class Fixture : IDisposable
    {
        private readonly TempStateFile temp = new();
        private readonly List<ZetlSettingsWindow> windows = [];
        public string Root => Path.GetDirectoryName(temp.Path)!;
        public ZetlAppSettingsStore Settings { get; }
        public ZetlThemeStore Themes { get; }
        public ZetlViewStore Views { get; }
        public ZetlThemeManager Manager { get; } = new(new Application());

        public Fixture()
        {
            Settings = new ZetlAppSettingsStore(Path.Combine(Root, "settings.json"));
            Settings.Settings.ThemeVariant = "Dark";
            Settings.Save();
            Themes = new ZetlThemeStore(Path.Combine(Root, "themes"));
            Views = new ZetlViewStore(Path.Combine(Root, "views"));
            Manager.Apply(ZetlThemeDefaults.Create(), "Dark");
        }

        public ZetlSettingsWindow Window(ZetlAppSettings? settings = null, bool withThemes = true)
        {
            var window = new ZetlSettingsWindow(settings ?? Settings.Settings,
                withThemes ? Manager : null, withThemes ? Themes : null,
                withThemes ? Settings : null, Views);
            windows.Add(window);
            return window;
        }

        public ZetlThemeEditorSession Session() => new(Manager, Themes, Settings);

        public void Dispose()
        {
            foreach (var window in windows) window.Close();
            temp.Dispose();
        }
    }
}
