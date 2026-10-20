using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace ZETL;

// Settings window. It edits a snapshot and exposes the chosen
// values; persistence remains the controller's responsibility.
internal partial class ZetlSettingsWindow : Window
{
    private readonly ZetlThemeManager? themeManager;
    private readonly ZetlThemeEditorSession? themeSession;
    private List<TextBox> colorBoxes = [];
    private List<Border> colorSwatches = [];
    private ZetlThemeDocument? workingTheme => themeSession?.WorkingTheme;
    private bool refreshing;

    public ZetlSettingsWindow()
        : this(new ZetlAppSettings())
    {
    }

    internal ZetlSettingsWindow(
        ZetlAppSettings settings,
        ZetlThemeManager? themeManager = null,
        ZetlThemeStore? themeStore = null,
        ZetlAppSettingsStore? settingsStore = null,
        ZetlViewStore? viewStore = null,
        string? defaultTab = null)
    {
        InitializeComponent();
        ZetlWindowPlacement.Track(this);

        // Sidebar Navigation Tab Switcher
        settingsTabList.SelectionChanged += (s, e) =>
        {
            var index = settingsTabList.SelectedIndex;
            zetlSettingsPanel.IsVisible = index == 0;
            kastnSettingsPanel.IsVisible = index == 1;
            chordlSettingsPanel.IsVisible = index == 2;
            holdActionsPanel.IsVisible = index == 3;
            themeEditorPanel.IsVisible = index == 4;
        };

        // Zetl General Settings binding
        toastMsBox.Value = Clamp(settings.ToastDisplayMs, 200, 5000);
        autoCaptureBox.IsChecked = settings.AutoCaptureOnCopy;
        passThroughBox.IsChecked = settings.PassThrough;
        quickNoteClipboardBox.IsChecked = settings.QuickNoteToClipboard;
        replayResumeClipboardBox.IsChecked = settings.ReplayResumeClipboard;
        captureOriginBox.ItemsSource = new[]
        {
            "Off",
            "Application only",
            "Application and window title"
        };
        captureOriginBox.SelectedIndex = ZetlCaptureOriginDetail.Normalize(
            settings.CaptureOriginDetail) switch
        {
            ZetlCaptureOriginDetail.Off => 0,
            ZetlCaptureOriginDetail.ApplicationOnly => 1,
            _ => 2
        };
        defaultBucketsBox.Text = string.Join(Environment.NewLine, settings.DefaultProjectBuckets);
        compileModeBox.ItemsSource = new[] { "Formatted", "Plain", "TSV" };
        compileModeBox.SelectedItem = settings.DefaultCompileMode is "Plain" or "TSV"
            ? settings.DefaultCompileMode
            : "Formatted";
        tsvRowLengthBox.Value = Clamp(settings.DefaultTsvRowLength, 1, 50);
        composeCtrlEnterPastesBox.IsChecked = settings.ComposeCtrlEnterPastes;
        dayStartHourBox.Value = Clamp(settings.DayStartHour, 0, 23);
        autoReturnHoursBox.Value = Clamp(settings.JournalAutoReturnHours, 0, 168);
        BuildHoldActions(settings);
        popupPositionBox.ItemsSource = ZetlScreenAnchor.Choices.Select(choice => choice.Label).ToList();
        popupPositionBox.SelectedIndex = Math.Max(
            0,
            ZetlScreenAnchor.Choices.ToList().FindIndex(choice =>
                choice.Id == ZetlScreenAnchor.Normalize(settings.PopupPosition)));
        popupOpacityBox.Value = ZetlPopupOpacity.Clamp(settings.PopupOpacityPercent);
        holdIndicatorStyleBox.ItemsSource = ZetlHoldIndicatorStyle.Choices.Select(choice => choice.Label).ToList();
        holdIndicatorStyleBox.SelectedIndex = Math.Max(
            0,
            ZetlHoldIndicatorStyle.Choices.ToList().FindIndex(choice =>
                choice.Id == ZetlHoldIndicatorStyle.Normalize(settings.HoldIndicatorStyle)));
        holdIndicatorPositionBox.ItemsSource = ZetlHoldIndicatorPosition.Choices.Select(choice => choice.Label).ToList();
        holdIndicatorPositionBox.SelectedIndex = Math.Max(
            0,
            ZetlHoldIndicatorPosition.Choices.ToList().FindIndex(choice =>
                choice.Id == ZetlHoldIndicatorPosition.Normalize(settings.HoldIndicatorPosition)));
        idleCopyCaptureBox.ItemsSource = new[]
        {
            "Don't capture copies",
            "Capture copies to the Journal"
        };
        idleCopyCaptureBox.SelectedIndex =
            ZetlIdleCopyCapture.CapturesToJournal(settings.IdleCopyCapture) ? 1 : 0;
        journalIntervalBox.ItemsSource = new[] { "Daily", "Weekly", "Monthly" };
        journalIntervalBox.SelectedItem = ZetlJournalInterval.Normalize(settings.JournalInterval);

        // Zetl Advanced Settings binding
        logRetentionDaysBox.Value = settings.EffectiveLogRetentionDays;
        logMaxNotesBox.Value = settings.EffectiveLogMaxNotesPerDay;
        logFlushMsBox.Value = settings.EffectiveLogFlushIntervalMs;
        maxUndoBox.Value = Clamp(settings.MaxUndoActions, 5, 1000);
        clipPollMsBox.Value = Clamp(settings.ClipboardPollIntervalMs, 5, 200);
        clipObsTimeoutMsBox.Value = Clamp(settings.ClipboardObservationTimeoutMs, 50, 2000);
        autoCaptureTimeoutMsBox.Value = Clamp(settings.AutoCaptureClipboardTimeoutMs, 10, 1000);
        popClipDelayMsBox.Value = Clamp(settings.PopClipboardDelayMs, 10, 1000);
        replayRestoreDelayMsBox.Value = Clamp(settings.ReplayClipboardRestoreDelayMs, 10, 1000);
        downloadTimeoutBox.Value = Clamp(settings.DownloadTimeoutSeconds, 1, 120);

        // Kastn General Settings binding
        kastnAutosaveBox.IsChecked = settings.KastnAutosave;
        kastnStartupBox.ItemsSource = new[] { "Landing page", "Last opened project" };
        kastnStartupBox.SelectedIndex =
            ZetlKastnStartup.Normalize(settings.KastnStartup) == ZetlKastnStartup.LastProject ? 1 : 0;
        kastnMainLaneLabelBox.Text = settings.KastnMainLaneLabel?.Trim() ?? "";
        kastnAlternateLaneLabelBox.Text = settings.KastnAlternateLaneLabel?.Trim() ?? "";

        var viewChoices = new List<ViewChoice> { new("", "Project default") };
        viewChoices.AddRange((viewStore ?? new ZetlViewStore()).LoadAll()
            .OrderBy(view => view.Name, StringComparer.OrdinalIgnoreCase)
            .Select(view => new ViewChoice(view.Id, view.Name)));
        kastnDefaultViewBox.ItemsSource = viewChoices;
        kastnDefaultViewBox.SelectedItem =
            viewChoices.FirstOrDefault(choice => choice.Id == settings.KastnDefaultViewId)
            ?? viewChoices[0];

        kastnMinimizeAfterTemplateBox.IsChecked = settings.KastnMinimizeAfterTemplate;
        RefreshKastnLaneChoices();
        kastnTemporaryTemplateLaneBox.SelectedIndex =
            ZetlKastnTemplateLaneDefault.Normalize(settings.KastnTemporaryTemplateLaneDefault) switch
            {
                ZetlStateRules.NormalLane => 1,
                ZetlStateRules.ShiftLane => 2,
                _ => 0
            };
        kastnMainLaneLabelBox.TextChanged += (_, _) => RefreshKastnLaneChoices();
        kastnAlternateLaneLabelBox.TextChanged += (_, _) => RefreshKastnLaneChoices();
        kastnCloseToTrayBox.IsChecked = settings.KastnCloseToTray;
        kastnPreferSlipKindOverBucketKindBox.IsChecked = settings.KastnPreferSlipKindOverBucketKind;

        // Kastn Advanced Settings binding
        untitledSlipTitleBox.Text = string.IsNullOrWhiteSpace(settings.UntitledSlipTitle) ? "Untitled" : settings.UntitledSlipTitle;
        maxSlipLabelLengthBox.Value = Clamp(settings.MaxSlipLabelLength, 5, 100);
        pdfPageFormatBox.SelectedIndex = string.Equals(settings.PdfPageFormat, "A4", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        pdfFontSizeBox.Value = Clamp(settings.PdfFontSize, 6, 24);

        // Chordl Settings binding
        holdDelayMsBox.Value = Clamp(settings.HoldDelayMs, 100, 2000);
        repeatSuppressionDelayMsBox.Value = Clamp(settings.RepeatSuppressionDelayMs, 5, 500);

        // Main Save/Cancel buttons wiring
        saveButton.Click += (_, _) =>
        {
            Saved = true;
            Close();
        };
        cancelButton.Click += (_, _) => Close();

        // Theme Editor Wiring
        this.themeManager = themeManager;

        if (themeManager is not null && themeStore is not null && settingsStore is not null)
        {
            themeSession = new ZetlThemeEditorSession(themeManager, themeStore, settingsStore);
            variantBox.ItemsSource = new[] { "System", "Light", "Dark" };
            colorBoxes =
            [
                themeWindowBackgroundBox,
                themeSurfaceBox,
                themeSurfaceAltBox,
                themeTextBox,
                themeMutedTextBox,
                themeAccentBox,
                themeAccentTextBox,
                themeBorderBox,
                themeErrorBox
            ];
            colorSwatches =
            [
                themeWindowBackgroundSwatch,
                themeSurfaceSwatch,
                themeSurfaceAltSwatch,
                themeTextSwatch,
                themeMutedTextSwatch,
                themeAccentSwatch,
                themeAccentTextSwatch,
                themeBorderSwatch,
                themeErrorSwatch
            ];

            themeBox.SelectionChanged += (_, _) => SelectTheme();
            variantBox.SelectionChanged += (_, _) =>
            {
                if (!refreshing)
                {
                    themeSession.ChangeVariant(SelectedVariant);
                    RefreshPaletteFields();
                    ApplyLivePreview();
                }
            };
            foreach (var textBox in colorBoxes
                .Append(themeNameBox)
                .Append(themeFontFamilyBox)
                .Append(themeMonoFontFamilyBox))
            {
                textBox.TextChanged += (_, _) => OnFieldChanged();
            }

            foreach (var numberBox in NumericFields())
            {
                numberBox.ValueChanged += (_, _) => OnFieldChanged();
            }

            themeSaveButton.Click += async (_, _) => await SaveThemeAsync();
            themeDuplicateButton.Click += async (_, _) => await SaveThemeAsAsync();
            themeResetButton.Click += (_, _) => ResetThemeValues();
            themeImportButton.Click += async (_, _) => await ImportThemeAsync();
            themeExportButton.Click += async (_, _) => await ExportThemeAsync();

            ReloadThemes(themeManager.CurrentTheme.Id);
        }
        else
        {
            // If theme resources are missing, remove the Themes tab item
            settingsTabList.Items.Remove(themeTab);
        }

        // Apply default navigation tab
        if (defaultTab == "theme")
        {
            settingsTabList.SelectedItem = themeTab;
        }
        else if (defaultTab == "hold-actions")
        {
            settingsTabList.SelectedItem = holdActionsTab;
        }
        else
        {
            settingsTabList.SelectedIndex = 0;
        }

        Closed += (_, _) => themeSession?.RestoreBaseline();
    }

    // Copy only the fields edited here into the current settings object.
    // Theme commits, tutorial state and other workflow preferences stay intact.
    public void ApplyTo(ZetlAppSettings settings)
    {
        settings.ToastDisplayMs = (int)(toastMsBox.Value ?? 950);
        settings.AutoCaptureOnCopy = autoCaptureBox.IsChecked == true;
        settings.PassThrough = passThroughBox.IsChecked == true;
        settings.QuickNoteToClipboard = quickNoteClipboardBox.IsChecked == true;
        settings.ReplayResumeClipboard = replayResumeClipboardBox.IsChecked == true;
        settings.CaptureOriginDetail = captureOriginBox.SelectedIndex switch
        {
            0 => ZetlCaptureOriginDetail.Off,
            1 => ZetlCaptureOriginDetail.ApplicationOnly,
            _ => ZetlCaptureOriginDetail.ApplicationAndWindowTitle
        };
        settings.DefaultProjectBuckets = ZetlBucketDefaults.ResolveProjectBuckets(
            ZetlDialogText.SplitLines(defaultBucketsBox.Text)).ToList();
        settings.DefaultCompileMode = compileModeBox.SelectedItem as string ?? "Formatted";
        settings.ComposeCtrlEnterPastes = composeCtrlEnterPastesBox.IsChecked == true;
        settings.DefaultTsvRowLength = (int)(tsvRowLengthBox.Value ?? 5);
        settings.DayStartHour = (int)(dayStartHourBox.Value ?? 0);
        settings.JournalAutoReturnHours = (int)(autoReturnHoursBox.Value ?? 0);
        settings.IdleCopyCapture = idleCopyCaptureBox.SelectedIndex == 1
            ? ZetlIdleCopyCapture.Journal
            : ZetlIdleCopyCapture.Off;
        settings.HoldActionRules = ZetlGestureRules.Overrides(holdActionRows.Select(row => row.Rule with
        {
            ActionId = row.Choices[Math.Max(row.Box.SelectedIndex, 0)].Id
        }));
        settings.PopupPosition = ZetlScreenAnchor.Choices[Math.Max(popupPositionBox.SelectedIndex, 0)].Id;
        settings.PopupOpacityPercent = ZetlPopupOpacity.Clamp((int)(popupOpacityBox.Value ?? ZetlPopupOpacity.Maximum));
        settings.HoldIndicatorStyle = ZetlHoldIndicatorStyle.Choices[Math.Max(holdIndicatorStyleBox.SelectedIndex, 0)].Id;
        settings.HoldIndicatorPosition = ZetlHoldIndicatorPosition.Choices[Math.Max(holdIndicatorPositionBox.SelectedIndex, 0)].Id;
        settings.JournalInterval = journalIntervalBox.SelectedItem as string ?? "Weekly";
        settings.KastnAutosave = kastnAutosaveBox.IsChecked == true;
        settings.KastnStartup = kastnStartupBox.SelectedIndex == 1
            ? ZetlKastnStartup.LastProject
            : ZetlKastnStartup.Landing;
        settings.KastnDefaultViewId = (kastnDefaultViewBox.SelectedItem as ViewChoice)?.Id ?? "";
        settings.KastnMainLaneLabel = ZetlLaneLabels.Trim(kastnMainLaneLabelBox.Text);
        settings.KastnAlternateLaneLabel = ZetlLaneLabels.Trim(kastnAlternateLaneLabelBox.Text);
        settings.KastnMinimizeAfterTemplate = kastnMinimizeAfterTemplateBox.IsChecked == true;
        settings.KastnTemporaryTemplateLaneDefault = kastnTemporaryTemplateLaneBox.SelectedIndex switch
        {
            1 => ZetlStateRules.NormalLane,
            2 => ZetlStateRules.ShiftLane,
            _ => ZetlKastnTemplateLaneDefault.Ask
        };
        settings.KastnCloseToTray = kastnCloseToTrayBox.IsChecked == true;
        settings.KastnPreferSlipKindOverBucketKind = kastnPreferSlipKindOverBucketKindBox.IsChecked == true;
        settings.LogRetentionDays = (int)(logRetentionDaysBox.Value ?? 14);
        settings.LogMaxNotesPerDay = (int)(logMaxNotesBox.Value ?? 2000);
        settings.LogFlushIntervalMs = (int)(logFlushMsBox.Value ?? 5000);
        settings.MaxUndoActions = (int)(maxUndoBox.Value ?? 100);
        settings.UntitledSlipTitle = string.IsNullOrWhiteSpace(untitledSlipTitleBox.Text) ? "Untitled" : untitledSlipTitleBox.Text;
        settings.MaxSlipLabelLength = (int)(maxSlipLabelLengthBox.Value ?? 24);
        settings.PdfPageFormat = pdfPageFormatBox.SelectedIndex == 1 ? "A4" : "Letter";
        settings.PdfFontSize = (int)(pdfFontSizeBox.Value ?? 11);
        settings.HoldDelayMs = (int)(holdDelayMsBox.Value ?? 353);
        settings.RepeatSuppressionDelayMs = (int)(repeatSuppressionDelayMsBox.Value ?? 33);
        settings.ClipboardPollIntervalMs = (int)(clipPollMsBox.Value ?? 20);
        settings.ClipboardObservationTimeoutMs = (int)(clipObsTimeoutMsBox.Value ?? 500);
        settings.AutoCaptureClipboardTimeoutMs = (int)(autoCaptureTimeoutMsBox.Value ?? 75);
        settings.PopClipboardDelayMs = (int)(popClipDelayMsBox.Value ?? 75);
        settings.ReplayClipboardRestoreDelayMs = (int)(replayRestoreDelayMsBox.Value ?? 150);
        settings.DownloadTimeoutSeconds = (int)(downloadTimeoutBox.Value ?? 10);
    }

    public bool Saved { get; private set; }

    public bool StartAtLogin => startAtLoginBox.IsChecked == true;

    // Start at login lives in the desktop's own login entry, not in settings, so
    // the host passes in what that entry says now.
    public void ShowStartAtLogin(bool available, bool enabled)
    {
        startAtLoginBox.IsChecked = enabled;
        startAtLoginBox.IsEnabled = available;
        ToolTip.SetTip(startAtLoginBox, available
            ? null
            : "Only an installed or published Zetl can start at login.");
    }

    private readonly List<HoldActionRow> holdActionRows = [];

    private sealed record HoldActionRow(
        ZetlGestureRule Rule,
        IReadOnlyList<ZetlGestureActions.Choice> Choices,
        ComboBox Box);

    // One row per editable rule: the gesture, where it applies, and a menu of
    // the actions that gesture can run.
    private void BuildHoldActions(ZetlAppSettings settings)
    {
        holdActionsIntro.Text =
            $"Choose what each tap and hold does. Every rule applies with and without Shift "
            + $"(the {settings.LaneLabel(false)} and {settings.LaneLabel(true)} lanes). "
            + "A rule for file lists, or for Zetl and Kastn, wins there over the rule for anywhere. "
            + "Inside Zetl's own popups (quick notes, captures, Compose, the Board) every hold is the normal key.";

        var rules = ZetlGestureRules.Apply(settings.HoldActionRules)
            .Where(ZetlGestureRules.IsEditable)
            .ToList();
        foreach (var rule in rules)
        {
            var row = holdActionsGrid.RowDefinitions.Count;
            holdActionsGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            var gesture = new TextBlock { Text = ZetlGestureRules.GestureLabel(rule), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            var focus = new TextBlock { Text = ZetlGestureRules.FocusLabel(rule.Focus), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            var choices = ZetlGestureActions.ChoicesFor(rule.Kind);
            var box = new ComboBox
            {
                ItemsSource = choices.Select(choice => choice.Label).ToList(),
                Width = 260,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left
            };
            SelectAction(box, choices, rule.ActionId);

            Grid.SetRow(gesture, row);
            Grid.SetRow(focus, row);
            Grid.SetRow(box, row);
            Grid.SetColumn(focus, 1);
            Grid.SetColumn(box, 2);
            holdActionsGrid.Children.Add(gesture);
            holdActionsGrid.Children.Add(focus);
            holdActionsGrid.Children.Add(box);
            holdActionRows.Add(new HoldActionRow(rule, choices, box));
        }

        holdActionsResetButton.Click += (_, _) =>
        {
            foreach (var row in holdActionRows)
            {
                var standard = ZetlGestureRules.Defaults.First(rule =>
                    rule.Kind == row.Rule.Kind
                    && rule.KeyCode == row.Rule.KeyCode
                    && rule.Focus == row.Rule.Focus);
                SelectAction(row.Box, row.Choices, standard.ActionId);
            }
        };
    }

    private static void SelectAction(
        ComboBox box,
        IReadOnlyList<ZetlGestureActions.Choice> choices,
        string actionId)
    {
        var index = choices.ToList().FindIndex(choice => choice.Id == actionId);
        box.SelectedIndex = Math.Max(index, 0);
    }

    private static decimal Clamp(int value, int min, int max)
    {
        return Math.Min(max, Math.Max(min, value));
    }

    private void RefreshKastnLaneChoices()
    {
        var selectedIndex = kastnTemporaryTemplateLaneBox.SelectedIndex;
        kastnTemporaryTemplateLaneBox.ItemsSource = new[]
        {
            "Ask every time",
            ZetlLaneLabels.Resolve(kastnMainLaneLabelBox.Text, shifted: false),
            ZetlLaneLabels.Resolve(kastnAlternateLaneLabelBox.Text, shifted: true)
        };
        kastnTemporaryTemplateLaneBox.SelectedIndex = Math.Clamp(selectedIndex, 0, 2);
    }

    private sealed record ViewChoice(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private ZetlThemePalette? ActivePalette => themeSession?.ActivePalette;

    private string SelectedVariant =>
        variantBox.SelectedItem as string ?? "System";

    private void ReloadThemes(string selectedId)
    {
        if (themeSession is null)
        {
            return;
        }
        refreshing = true;
        var themes = themeSession.LoadThemes();
        themeBox.ItemsSource = themes;
        themeBox.SelectedItem = themes.FirstOrDefault(theme => theme.Id == selectedId)
            ?? themes[0];
        variantBox.SelectedItem = themeSession.CurrentVariant;
        refreshing = false;
        SelectTheme();
    }

    private void SelectTheme()
    {
        if (themeBox.SelectedItem is not ZetlThemeDocument selected)
        {
            return;
        }

        themeSession!.Select(selected);
        RefreshAllThemeFields();
        ApplyLivePreview();
    }

    private void RefreshAllThemeFields()
    {
        if (workingTheme is null)
        {
            return;
        }
        refreshing = true;
        themeNameBox.Text = workingTheme.Name;
        themeIdBox.Text = workingTheme.Id;
        themeFontFamilyBox.Text = workingTheme.Typography.FontFamily;
        themeMonoFontFamilyBox.Text = workingTheme.Typography.MonoFontFamily;
        themeBodyFontSizeBox.Value = (decimal)workingTheme.Typography.BodyFontSize;
        themeHeadingFontSizeBox.Value = (decimal)workingTheme.Typography.HeadingFontSize;
        themeTitleFontSizeBox.Value = (decimal)workingTheme.Typography.TitleFontSize;
        themeWindowPaddingBox.Value = (decimal)workingTheme.Metrics.WindowPadding;
        themeControlSpacingBox.Value = (decimal)workingTheme.Metrics.ControlSpacing;
        themeCornerRadiusBox.Value = (decimal)workingTheme.Metrics.CornerRadius;
        RefreshPaletteFields();
        refreshing = false;
    }

    private void RefreshPaletteFields()
    {
        var palette = ActivePalette;
        if (palette is null)
        {
            return;
        }

        var wasRefreshing = refreshing;
        refreshing = true;
        themeWindowBackgroundBox.Text = palette.WindowBackground;
        themeSurfaceBox.Text = palette.Surface;
        themeSurfaceAltBox.Text = palette.SurfaceAlt;
        themeTextBox.Text = palette.Text;
        themeMutedTextBox.Text = palette.MutedText;
        themeAccentBox.Text = palette.Accent;
        themeAccentTextBox.Text = palette.AccentText;
        themeBorderBox.Text = palette.Border;
        themeErrorBox.Text = palette.Error;
        RefreshSwatches();
        refreshing = wasRefreshing;
    }

    private void OnFieldChanged()
    {
        if (refreshing || workingTheme is null)
        {
            return;
        }

        themeSession!.MarkDirty();
        ApplyLivePreview();
    }

    private bool ReadThemeFields()
    {
        if (workingTheme is null)
        {
            return false;
        }
        workingTheme.Name = themeNameBox.Text?.Trim() ?? "";
        var palette = ActivePalette;
        if (palette is not null)
        {
            palette.WindowBackground = themeWindowBackgroundBox.Text?.Trim() ?? "";
            palette.Surface = themeSurfaceBox.Text?.Trim() ?? "";
            palette.SurfaceAlt = themeSurfaceAltBox.Text?.Trim() ?? "";
            palette.Text = themeTextBox.Text?.Trim() ?? "";
            palette.MutedText = themeMutedTextBox.Text?.Trim() ?? "";
            palette.Accent = themeAccentBox.Text?.Trim() ?? "";
            palette.AccentText = themeAccentTextBox.Text?.Trim() ?? "";
            palette.Border = themeBorderBox.Text?.Trim() ?? "";
            palette.Error = themeErrorBox.Text?.Trim() ?? "";
        }
        workingTheme.Typography.FontFamily = themeFontFamilyBox.Text?.Trim() ?? "";
        workingTheme.Typography.MonoFontFamily = themeMonoFontFamilyBox.Text?.Trim() ?? "";
        workingTheme.Typography.BodyFontSize = (double)(themeBodyFontSizeBox.Value ?? 14);
        workingTheme.Typography.HeadingFontSize = (double)(themeHeadingFontSizeBox.Value ?? 16);
        workingTheme.Typography.TitleFontSize = (double)(themeTitleFontSizeBox.Value ?? 20);
        workingTheme.Metrics.WindowPadding = (double)(themeWindowPaddingBox.Value ?? 14);
        workingTheme.Metrics.ControlSpacing = (double)(themeControlSpacingBox.Value ?? 8);
        workingTheme.Metrics.CornerRadius = (double)(themeCornerRadiusBox.Value ?? 4);

        var errors = ZetlThemeValidator.Validate(workingTheme);
        themeValidationText.Text = string.Join(" ", errors);
        themeValidationText.IsVisible = errors.Count > 0;
        RefreshSwatches();
        return errors.Count == 0;
    }

    private void ApplyLivePreview()
    {
        if (themeManager is not null && workingTheme is not null && ReadThemeFields())
        {
            themeSession!.Preview();
        }
    }

    private async Task SaveThemeAsync()
    {
        if (themeSession is null)
        {
            return;
        }
        if (!ReadThemeFields())
        {
            return;
        }

        if (themeSession.RequiresSaveAs)
        {
            await SaveThemeAsAsync();
            return;
        }

        themeSession.Save();
        ShowThemeSaved();
    }

    private async Task SaveThemeAsAsync()
    {
        if (themeSession is null)
        {
            return;
        }
        if (!ReadThemeFields())
        {
            return;
        }

        var prompt = new TextPromptWindow("Save Theme As", "Theme name");
        await prompt.ShowDialog(this);
        if (!prompt.Saved)
        {
            return;
        }

        themeSession.SaveAs(prompt.Value);
        ShowThemeSaved();
        ReloadThemes(themeSession.WorkingTheme.Id);
        themeSession.AcceptBaseline();
    }

    private void ShowThemeSaved()
    {
        themeValidationText.Text = "Theme saved and activated.";
        themeValidationText.IsVisible = true;
    }

    private void ResetThemeValues()
    {
        if (workingTheme is null)
        {
            return;
        }
        themeSession!.Reset();
        RefreshAllThemeFields();
        ApplyLivePreview();
    }

    private async Task ImportThemeAsync()
    {
        if (themeSession is null)
        {
            return;
        }
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Zetl Theme",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Zetl theme")
                {
                    Patterns = ["*.json"]
                }
            ]
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path is null)
        {
            return;
        }

        try
        {
            var imported = themeSession.Import(path);
            ReloadThemes(imported.Id);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            ShowThemeError(ex.Message);
        }
    }

    private async Task ExportThemeAsync()
    {
        if (workingTheme is null)
        {
            return;
        }
        if (!ReadThemeFields())
        {
            return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Zetl Theme",
            SuggestedFileName = $"{SafeThemeFileName(workingTheme.Name)}.json",
            FileTypeChoices =
            [
                new FilePickerFileType("Zetl theme")
                {
                    Patterns = ["*.json"]
                }
            ]
        });
        var path = file?.TryGetLocalPath();
        if (path is null)
        {
            return;
        }

        try
        {
            themeSession!.Export(path);
            themeValidationText.Text = "Theme exported.";
            themeValidationText.IsVisible = true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            ShowThemeError(ex.Message);
        }
    }

    private void RefreshSwatches()
    {
        if (themeManager is null)
        {
            return;
        }
        for (var index = 0; index < colorBoxes.Count; index++)
        {
            try
            {
                colorSwatches[index].Background = new SolidColorBrush(
                    Color.Parse(colorBoxes[index].Text ?? ""));
                colorSwatches[index].BorderBrush = themeManager.CurrentTheme.Dark.Border is { } border
                    ? new SolidColorBrush(Color.Parse(border))
                    : Brushes.Gray;
            }
            catch (FormatException)
            {
                colorSwatches[index].Background = Brushes.Transparent;
                colorSwatches[index].BorderBrush = Brushes.Red;
            }
        }
    }

    private IEnumerable<NumericUpDown> NumericFields()
    {
        yield return themeBodyFontSizeBox;
        yield return themeHeadingFontSizeBox;
        yield return themeTitleFontSizeBox;
        yield return themeWindowPaddingBox;
        yield return themeControlSpacingBox;
        yield return themeCornerRadiusBox;
    }

    private void ShowThemeError(string message)
    {
        themeValidationText.Text = message;
        themeValidationText.IsVisible = true;
    }

    private static string SafeThemeFileName(string name)
    {
        var safe = string.Concat(name.Select(character =>
            Path.GetInvalidFileNameChars().Contains(character) ? '-' : character));
        return string.IsNullOrWhiteSpace(safe) ? "zetl-theme" : safe.Trim();
    }
}
