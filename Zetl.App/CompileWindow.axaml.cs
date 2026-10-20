using Avalonia.Controls;
using Avalonia.Input;

namespace ZETL;

// The Compose window (held Ctrl+V): gathers slips into one piece of text to
// paste, copy, or save. Capture one result before handing completion to the host.
internal partial class CompileWindow : ZetlPopupWindow
{
    private readonly ZetlStateStore store = null!;
    private ZetlComposeSelection? selection;
    private ZetlProject sourceProject = null!;
    private IReadOnlyList<ZetlBucket>? sourceScope;
    private bool refreshing;
    private bool completionDecided;
    private string previewText = "";
    private ZetlComposePreview limitedPreview = new("", 0);
    private bool fullPreview;

    public CompileWindow()
    {
        InitializeComponent();
    }

    internal CompileWindow(
        ZetlStateStore store,
        ZetlProject project,
        IReadOnlyList<ZetlBucket>? bucketScope = null,
        bool ctrlEnterPastes = true,
        bool headings = true)
    {
        this.store = store;
        sourceProject = project;
        sourceScope = bucketScope;
        Result = new(false, "", false, project, "", false, [], false);

        InitializeComponent();
        headingsCheck.IsChecked = headings;
        headingsCheck.IsCheckedChanged += (_, _) => RefreshPreview();
        // The button Ctrl+Enter presses is the one drawn as primary.
        (ctrlEnterPastes ? pasteButton : copyButton).Classes.Add("primary");
        compileModeBox.ItemsSource = new[] { "Formatted", "Plain", "TSV" };

        UpdatePreviewInputs(() =>
        {
            PopulateProjectSelectors();
            RebuildSelections();
            RefreshDestinationBuckets();
            ApplyBucketCompileDefaults();
        });

        sourceProjectBox.SelectionChanged += (_, _) => OnSourceProjectChanged();
        destinationProjectBox.SelectionChanged += (_, _) =>
            RefreshDestinationBuckets(resetSelection: true);
        sessionOnlyCheck.IsCheckedChanged += (_, _) => UpdatePreviewInputs(RebuildSelections);
        selectAllButton.Click += (_, _) => SetAllChecked(true);
        selectNoneButton.Click += (_, _) => SetAllChecked(false);
        fullPreviewButton.Click += (_, _) =>
        {
            fullPreview = !fullPreview;
            UpdatePreviewText();
        };
        selectionHost.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Space && args.Source is not CheckBox
                && selectionHost.SelectedItem is ZetlComposeSelection.Row row)
            {
                row.IsChecked = row.IsChecked == false;
                args.Handled = true;
            }
        };
        compileModeBox.SelectionChanged += (_, _) =>
        {
            UpdateCompileModeControls();
            RefreshPreview();
        };
        tsvRowLengthBox.ValueChanged += (_, _) => RefreshPreview();
        copyButton.Click += (_, _) => Complete(pasteNow: false, saveToBucket: false);
        pasteButton.Click += (_, _) => Complete(pasteNow: true, saveToBucket: false);
        pastePlainButton.Click += (_, _) =>
            Complete(pasteNow: true, saveToBucket: false, unformatted: true);
        pasteLastButton.Click += (_, _) => CompleteLastItem();
        saveBucketButton.Click += (_, _) => Complete(pasteNow: false, saveToBucket: true);
        finishButton.Click += (_, _) => FinishProject();
        cancelButton.Click += (_, _) => Cancel();
        ZetlWindowShortcuts.Enable(
            this,
            () => Complete(pasteNow: ctrlEnterPastes, saveToBucket: false),
            Cancel);

        UpdateCompileModeControls();
        UpdateFinishButton();
    }

    public ZetlCompileResult Result { get; private set; } = null!;

    public bool Saved => Result?.Committed == true;

    private ZetlProject DestinationProject =>
        destinationProjectBox.SelectedItem as ZetlProject ?? sourceProject;

    private string DestinationBucketName =>
        destinationBucketBox.Text?.Trim() ?? "";

    private bool Flatten => flattenCheck.IsChecked == true;

    // Whether Formatted output carries the project and bucket headings; the
    // host remembers it for the next Compose.
    public bool Headings => headingsCheck.IsChecked == true;

    private IReadOnlyList<SlipDisplayItem> SelectedNotes => selection?.SelectedNotes ?? [];

    private string SelectedCompileMode =>
        compileModeBox.SelectedItem as string ?? "Formatted";

    private int TsvRowLength =>
        Math.Max(1, decimal.ToInt32(tsvRowLengthBox.Value ?? 1));

    private ZetlBucket? DefaultCompileBucket => sourceScope is { Count: 1 }
        ? sourceScope[0]
        : sourceProject.Buckets.FirstOrDefault(
            bucket => bucket.Id == sourceProject.ActiveBucketId)
            ?? sourceProject.Buckets.FirstOrDefault();

    private void PopulateProjectSelectors()
    {
        // Most recently written first, so the projects worth compiling sit at
        // the top of both pickers.
        var projects = store.GetProjectsByRecentWrite();
        sourceProjectBox.ItemsSource = projects;
        destinationProjectBox.ItemsSource = projects;
        sourceProjectBox.SelectedItem = projects.First(item => item.Id == sourceProject.Id);
        destinationProjectBox.SelectedItem = projects.First(item => item.Id == sourceProject.Id);
    }

    private void OnSourceProjectChanged()
    {
        if (refreshing
            || sourceProjectBox.SelectedItem is not ZetlProject selected
            || selected.Id == sourceProject.Id)
        {
            return;
        }

        UpdatePreviewInputs(() =>
        {
            sourceProject = selected;
            sourceScope = null;
            RebuildSelections();
            ApplyBucketCompileDefaults();
            UpdateFinishButton();
        });
    }

    private void RebuildSelections()
    {
        if (store is null || sourceProject is null)
        {
            return;
        }

        if (selection is not null) selection.Changed -= RefreshPreview;
        selection = new ZetlComposeSelection(store.GetSlipDisplayItems(
                sourceProject,
                sourceScope,
                sessionOnlyCheck.IsChecked == true),
            bucket => sourceScope is not null || bucket.Id == sourceProject.ActiveBucketId);
        selection.Changed += RefreshPreview;
        selectionHost.ItemsSource = selection.Rows;
        emptySelectionText.IsVisible = selection.Rows.Count == 0;
    }

    private void SetAllChecked(bool value)
    {
        selection?.SetAllChecked(value);
    }

    // Control events still update their UI state, but nested selection/default
    // changes publish only the final preview. Always release the event guard.
    private void UpdatePreviewInputs(Action update)
    {
        var wasRefreshing = refreshing;
        refreshing = true;
        try
        {
            update();
        }
        finally
        {
            refreshing = wasRefreshing;
        }
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        if (refreshing || store is null || sourceProject is null)
        {
            return;
        }

        validationText.IsVisible = false;
        var selected = SelectedNotes;
        previewText = selected.Count == 0
            ? ""
            : BuildOutput(selected, includeHtml: false).Text;
        fullPreview = false;
        limitedPreview = ZetlComposePreview.Create(previewText);
        UpdatePreviewText();
    }

    private void UpdatePreviewText()
    {
        var limited = limitedPreview;
        previewBox.Text = fullPreview ? previewText : limited.Text;
        previewStatusPanel.IsVisible = limited.IsLimited;
        previewNotice.Text = fullPreview
            ? "Full preview shown. Copy, paste, and save include all selected slips."
            : $"Showing the first {limited.Text.Length:N0} of {limited.FullLength:N0} characters. Copy, paste, and save include all selected slips.";
        fullPreviewButton.Content = fullPreview ? "Limit preview" : "Show full preview";
    }

    // Rich output is built only at completion. TSV text and HTML share one
    // table calculation instead of independently rebuilding its rows.
    private (string Text, string? Html) BuildOutput(
        IReadOnlyList<SlipDisplayItem> selected, bool includeHtml)
    {
        var mode = SelectedCompileMode;
        if (mode == "TSV")
        {
            var lines = ZetlComposeOutput.TsvLines(selected, TsvRowLength);
            return (string.Join(Environment.NewLine, lines),
                includeHtml ? ZetlTsv.HtmlTable(lines) : null);
        }

        return (mode == "Plain" || !Headings
                ? ZetlComposeOutput.Unformatted(selected)
                : ZetlComposeOutput.PlainText(sourceProject, selected),
            includeHtml && mode == "Formatted"
                ? ZetlComposeOutput.Html(sourceProject, selected, Headings)
                : null);
    }

    private void UpdateCompileModeControls()
    {
        var tsvSelected = string.Equals(
            SelectedCompileMode,
            "TSV",
            StringComparison.OrdinalIgnoreCase);
        tsvRowLengthLabel.IsEnabled = tsvSelected;
        tsvRowLengthBox.IsEnabled = tsvSelected;
        // Plain and TSV never carry headings; a TSV is just the table.
        headingsCheck.IsEnabled = string.Equals(SelectedCompileMode, "Formatted", StringComparison.OrdinalIgnoreCase);
    }

    private void ApplyBucketCompileDefaults()
    {
        var bucket = DefaultCompileBucket;
        compileModeBox.SelectedItem = bucket?.Settings.DefaultCompileMode is "Plain" or "TSV"
            ? bucket.Settings.DefaultCompileMode
            : "Formatted";
        if (bucket is not null)
        {
            tsvRowLengthBox.Value = Math.Clamp(
                ZetlComposeOutput.TsvRowLength(bucket),
                1,
                1000);
        }
    }

    private void RefreshDestinationBuckets(bool resetSelection = false)
    {
        if (store is null || sourceProject is null)
        {
            return;
        }

        var destination = DestinationProject;
        var previous = DestinationBucketName;
        var names = store.GetBucketDisplayItems(destination)
            .Select(item => item.Label.Trim())
            .ToList();
        destinationBucketBox.ItemsSource = names;
        destinationBucketBox.Text = !resetSelection && !string.IsNullOrWhiteSpace(previous)
            ? previous
            : destination.Buckets.FirstOrDefault(
                bucket => bucket.Id == destination.ActiveBucketId)?.Name
                ?? destination.Buckets.FirstOrDefault()?.Name
                ?? "Inbox";
    }

    private void Complete(bool pasteNow, bool saveToBucket, bool unformatted = false)
    {
        var selected = SelectedNotes;
        if (selected.Count == 0)
        {
            ShowValidation("Select at least one slip to compose.");
            return;
        }

        if (saveToBucket && string.IsNullOrWhiteSpace(DestinationBucketName))
        {
            ShowValidation("Name a destination bucket first.");
            destinationBucketBox.Focus();
            return;
        }

        var (text, html) = unformatted
            ? (ZetlComposeOutput.Unformatted(selected), null)
            : BuildOutput(selected, includeHtml: !saveToBucket);
        Commit(selected, text, html, pasteNow, saveToBucket);
    }

    private void CompleteLastItem()
    {
        if (!store.TryGetLastSlipDisplayItem(
                sourceProject,
                sourceScope,
                out var note,
                sessionOnlyCheck.IsChecked == true)
            || note is null)
        {
            ShowValidation("No slip matches the current source and session filter.");
            return;
        }

        Commit([note], note.Slip.Text.Trim(), null, pasteNow: true, saveToBucket: false);
    }

    private void Commit(
        IReadOnlyList<SlipDisplayItem> selected,
        string text, string? html, bool pasteNow, bool saveToBucket)
    {
        Result = new ZetlCompileResult(
            true, text, saveToBucket, DestinationProject, DestinationBucketName,
            Flatten, selected.Select(item => item.Slip.Text.Trim())
                .Where(value => value.Length > 0).ToArray(), pasteNow, html);
        completionDecided = true;
        Close();
    }

    // Seal the source project (Finished) and clear it from its lane, then close.
    // Finishing produces no compile output ("seal + advance only"), so it closes
    // like Cancel (Saved stays false); the host performs no paste or save. The
    // store mutation is the sole-writer FinishProject and persists on its own.
    private void FinishProject()
    {
        if (!ZetlStateRules.IsActiveStatus(sourceProject))
        {
            ShowValidation("This project is already finished.");
            return;
        }

        store.FinishProject(sourceProject.Id);
        completionDecided = true;
        Close();
    }

    private void UpdateFinishButton()
    {
        // Only an Active, non-infrastructure project can be finished.
        finishButton.IsEnabled = ZetlStateRules.IsActiveStatus(sourceProject)
            && !string.Equals(
                sourceProject.Name,
                ZetlStateRules.LogProjectName,
                StringComparison.OrdinalIgnoreCase);
    }

    private void Cancel()
    {
        completionDecided = true;
        Close();
    }

    protected override bool IsDismissSuppressed => completionDecided;

    protected override void OnClickAwayDismiss()
    {
        completionDecided = true;
        Close();
    }

    protected override void OnPopupClosing()
    {
        completionDecided = true;
    }

    private void ShowValidation(string message)
    {
        validationText.Text = message;
        validationText.IsVisible = true;
    }

}
