extern alias ZetlApp;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Xunit.Abstractions;
using CompileWindow = ZetlApp::ZETL.CompileWindow;
using SelectionRow = ZetlApp::ZETL.ZetlComposeSelection.Row;
using ComposePreview = ZetlApp::ZETL.ZetlComposePreview;

namespace ZETL.Tests;

public sealed class ZetlComposeWindowTests(ITestOutputHelper output)
{
    [AvaloniaFact]
    public void SwitchingSourceAppliesItsDefaultsWithOnePreviewChange()
    {
        using var fixture = new Fixture();
        var other = fixture.Store.CreateProject("Table", ["Rows"], "Rows");
        var bucket = other.Buckets.Single(item => item.Name == "Rows");
        bucket.Settings.DefaultCompileMode = "TSV";
        bucket.Settings.DefaultTsvRowLength = 2;
        for (var i = 0; i < 6; i++) fixture.Store.AddSlip(bucket, $"cell {i}", "copy");
        var window = fixture.Open();
        var changes = 0;
        fixture.Preview.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBox.TextProperty) changes++;
        };

        window.FindControl<ComboBox>("sourceProjectBox")!.SelectedItem = other;

        output.WriteLine($"Source switch (Formatted/5 to TSV/2): preview text changes={changes}");
        Assert.Equal(1, changes);
        Assert.Equal("TSV", window.FindControl<ComboBox>("compileModeBox")!.SelectedItem);
        Assert.Equal(2m, window.FindControl<NumericUpDown>("tsvRowLengthBox")!.Value);
        Assert.Equal("cell 0\tcell 1" + Environment.NewLine + "cell 2\tcell 3" + Environment.NewLine + "cell 4\tcell 5", fixture.Preview.Text);
    }

    [AvaloniaFact]
    public void GroupTriStateAndBulkSelectionPublishOneFinalPreview()
    {
        using var fixture = new Fixture();
        fixture.Open();
        var (group, notes) = fixture.Group("Inbox");
        Assert.True(group.IsChecked);
        var changes = 0;
        fixture.Preview.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBox.TextProperty) changes++;
        };

        notes[0].IsChecked = false;
        Assert.Null(group.IsChecked);
        Assert.Equal(1, changes);
        Assert.DoesNotContain("first", fixture.Preview.Text);
        notes[1].IsChecked = false;
        Assert.False(group.IsChecked);
        Assert.Equal("", fixture.Preview.Text);
        changes = 0;
        group.IsChecked = true;
        Assert.All(notes, note => Assert.True(note.IsChecked));
        Assert.Equal(1, changes);

        changes = 0;
        fixture.Click("selectAllButton");
        Assert.Equal(1, changes);
        Assert.Contains("third", fixture.Preview.Text);
        changes = 0;
        fixture.Click("selectNoneButton");
        Assert.Equal(1, changes);
        Assert.Equal("", fixture.Preview.Text);
        Assert.All(fixture.Rows.Where(row => row.IsHeader), row => Assert.False(row.IsChecked));
    }

    [AvaloniaFact]
    public void ScopeAndSessionFilteringRetainTheirSelectionRules()
    {
        using var fixture = new Fixture();
        var ideas = fixture.Project.Buckets.Single(item => item.Name == "Ideas");
        ideas.Slips.Single().SessionId = "previous-session";
        fixture.Store.AddSlip(ideas, "current idea", "copy");
        var window = fixture.Open([ideas]);
        Assert.Single(fixture.Rows.Where(row => row.IsHeader));
        Assert.Contains("third", fixture.Preview.Text);
        Assert.DoesNotContain("first", fixture.Preview.Text);
        Assert.All(fixture.Group("Ideas").Notes, note => Assert.True(note.IsChecked));

        window.FindControl<CheckBox>("sessionOnlyCheck")!.IsChecked = true;
        Assert.DoesNotContain("third", fixture.Preview.Text);
        Assert.Contains("current idea", fixture.Preview.Text);
        Assert.Single(fixture.Group("Ideas").Notes);
        window.FindControl<CheckBox>("sessionOnlyCheck")!.IsChecked = false;
        Assert.Equal(2, fixture.Group("Ideas").Notes.Length);
    }

    [AvaloniaTheory]
    [InlineData("Plain")]
    [InlineData("TSV")]
    public void InitialPreviewUsesBucketDefaultsAndHeaderWidth(string mode)
    {
        using var fixture = new Fixture();
        var inbox = fixture.Project.Buckets.Single(item => item.Name == "Inbox");
        inbox.Settings.DefaultCompileMode = mode;
        inbox.Settings.DefaultStartingText = $"Left{Environment.NewLine}Right";
        inbox.Settings.DefaultTsvRowLength = 7;
        var window = fixture.Open();
        Assert.Equal(mode, window.FindControl<ComboBox>("compileModeBox")!.SelectedItem);
        Assert.Equal(2m, window.FindControl<NumericUpDown>("tsvRowLengthBox")!.Value);
        Assert.Equal(mode == "TSV" ? $"Left\tRight{Environment.NewLine}first\tsecond"
            : $"first{Environment.NewLine}second", fixture.Preview.Text);
    }

    [AvaloniaTheory]
    [InlineData("Formatted", true, true)]
    [InlineData("Formatted", false, true)]
    [InlineData("Plain", true, false)]
    [InlineData("TSV", true, true)]
    public void CopyCapturesTheChosenTextAndRichFormat(string mode, bool headings, bool rich)
    {
        using var fixture = new Fixture();
        var window = fixture.Open(headings: headings);
        window.FindControl<ComboBox>("compileModeBox")!.SelectedItem = mode;
        window.FindControl<NumericUpDown>("tsvRowLengthBox")!.Value = 2;
        var expected = mode == "TSV" ? "first\tsecond"
            : mode == "Plain" || !headings ? $"first{Environment.NewLine}second"
            : $"Source{Environment.NewLine}{Environment.NewLine}Inbox{Environment.NewLine}\tfirst{Environment.NewLine}\tsecond";
        Assert.Equal(expected, fixture.Preview.Text);
        Assert.Equal(mode == "Formatted", window.FindControl<CheckBox>("headingsCheck")!.IsEnabled);
        Assert.Equal(mode == "TSV", window.FindControl<NumericUpDown>("tsvRowLengthBox")!.IsEnabled);
        fixture.Click("copyButton");

        var result = window.Result;
        Assert.True(result.Committed);
        Assert.False(result.PasteNow);
        Assert.False(result.SaveToBucket);
        Assert.Equal(expected, result.CompiledText);
        Assert.Equal(new[] { "first", "second" }, result.SelectedNoteTexts);
        Assert.Equal(rich, result.CompiledHtml is not null);
        if (mode == "TSV")
            Assert.Equal("<table><tr><td>first</td><td>second</td></tr></table>", result.CompiledHtml);
        var clipboard = new FakeClipboard("before", 1);
        var coordinator = ZetlTestSupport.CreateShortcutCoordinator(fixture.Store, clipboard,
            new FakeNotificationSink(), out _, out _);
        Assert.Equal(ZetlCompileOutcome.RestoreTarget,
            coordinator.CompleteCompile(new(false, fixture.Project, null), result));
        Assert.Equal(expected, clipboard.Text);
        Assert.Equal(result.CompiledHtml, clipboard.RichHtml);
        Assert.False(window.FindControl<Grid>("previewStatusPanel")!.IsVisible);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveCapturesSelectionAndDestinationBeforeClosingHandlersRun(bool flatten)
    {
        using var fixture = new Fixture();
        var destination = fixture.Store.CreateProject("Destination", ["Output"], "Output");
        fixture.Store.SetActiveProject(fixture.Project.Id);
        var window = fixture.Open();
        window.FindControl<ComboBox>("destinationProjectBox")!.SelectedItem = destination;
        window.FindControl<ComboBox>("destinationBucketBox")!.Text = "  Compiled  ";
        window.FindControl<CheckBox>("flattenCheck")!.IsChecked = flatten;
        var expected = fixture.Preview.Text;
        var coordinator = ZetlTestSupport.CreateShortcutCoordinator(fixture.Store,
            new FakeClipboard("before", 1), new FakeNotificationSink(), out _, out _);
        ZetlCompileResult? captured = null;
        window.Closing += (_, _) =>
        {
            Assert.True(window.IsVisible);
            captured = window.Result;
            fixture.Store.UpdateSlip(fixture.Project.Buckets.Single(item => item.Name == "Inbox").Slips[0], "changed after commit");
            fixture.Click("selectNoneButton");
            window.FindControl<ComboBox>("destinationProjectBox")!.SelectedItem = fixture.Project;
            window.FindControl<ComboBox>("destinationBucketBox")!.Text = "Different";
            window.FindControl<CheckBox>("flattenCheck")!.IsChecked = !flatten;
        };
        window.Closing += (_, _) => Assert.Equal(ZetlCompileOutcome.RestoreTarget,
            coordinator.CompleteCompile(new(false, fixture.Project, null), window.Result));
        fixture.Click("saveBucketButton");

        Assert.Same(captured, window.Result);
        Assert.Equal(new[] { "first", "second" }, window.Result.SelectedNoteTexts);
        Assert.Equal(expected, window.Result.CompiledText);
        Assert.Same(destination, window.Result.DestinationProject);
        Assert.Equal("Compiled", window.Result.DestinationBucketName);
        Assert.Equal(flatten, window.Result.Flatten);
        Assert.True(window.Result.SaveToBucket);
        Assert.Null(window.Result.CompiledHtml);
        var saved = destination.Buckets.Single(item => item.Name == "Compiled").Slips;
        Assert.Equal(flatten ? new[] { expected } : new[] { "first", "second" }, saved.Select(item => item.Text));
        Assert.DoesNotContain(fixture.Project.Buckets, item => item.Name == "Different");
        Assert.Equal(fixture.Project.Id, fixture.Store.GetActiveProject()!.Id);
    }

    [AvaloniaTheory]
    [InlineData("pasteButton", true)]
    [InlineData("pastePlainButton", false)]
    public void PasteButtonsCaptureTheirRichOrPlainOutput(string button, bool rich)
    {
        using var fixture = new Fixture();
        var window = fixture.Open();
        fixture.Click(button);
        Assert.True(window.Result.PasteNow);
        Assert.True(window.Saved);
        Assert.Equal(rich, window.Result.CompiledHtml is not null);
        if (!rich) Assert.Equal($"first{Environment.NewLine}second", window.Result.CompiledText);
    }

    [AvaloniaFact]
    public void LastItemIgnoresCheckboxesButRespectsScopeAndSession()
    {
        using var fixture = new Fixture();
        var inbox = fixture.Project.Buckets.Single(item => item.Name == "Inbox");
        inbox.Slips[0].SessionId = "previous-session";
        inbox.Slips[0].CreatedAtUtc = DateTimeOffset.UtcNow.AddHours(2);
        fixture.Project.Buckets.Single(item => item.Name == "Ideas").Slips[0].CreatedAtUtc = DateTimeOffset.UtcNow.AddHours(3);
        var window = fixture.Open([inbox]);
        window.FindControl<CheckBox>("sessionOnlyCheck")!.IsChecked = true;
        fixture.Click("selectNoneButton");
        fixture.Click("pasteLastButton");
        Assert.Equal("second", window.Result.CompiledText);
        Assert.Equal(new[] { "second" }, window.Result.SelectedNoteTexts);
        Assert.True(window.Result.PasteNow);
        Assert.Null(window.Result.CompiledHtml);
    }

    [AvaloniaFact]
    public void InvalidSelectionAndDestinationStayOpenWithoutCommitting()
    {
        using var fixture = new Fixture();
        var window = fixture.Open();
        fixture.Click("selectNoneButton");
        fixture.Click("copyButton");
        Assert.True(window.IsVisible);
        Assert.False(window.Saved);
        Assert.Contains("Select at least one", window.FindControl<TextBlock>("validationText")!.Text);
        fixture.Click("selectAllButton");
        Assert.False(window.FindControl<TextBlock>("validationText")!.IsVisible);
        window.FindControl<ComboBox>("destinationBucketBox")!.Text = "  ";
        fixture.Click("saveBucketButton");
        Assert.True(window.IsVisible);
        Assert.False(window.Saved);
        Assert.Contains("Name a destination", window.FindControl<TextBlock>("validationText")!.Text);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ControlEnterCompletesOnKeyUpUsingTheConfiguredAction(bool paste)
    {
        using var fixture = new Fixture();
        var window = fixture.Open(ctrlEnterPastes: paste);
        var down = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, KeyModifiers = KeyModifiers.Control };
        window.RaiseEvent(down);
        Assert.True(down.Handled);
        Assert.True(window.IsVisible);
        Assert.False(window.Saved);
        var up = new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Enter };
        window.RaiseEvent(up);
        Assert.True(up.Handled);
        Assert.False(window.IsVisible);
        Assert.True(window.Saved);
        Assert.Equal(paste, window.Result.PasteNow);
    }

    [AvaloniaTheory]
    [InlineData("cancelButton")]
    [InlineData("finishButton")]
    [InlineData("window-close")]
    public void CancelFinishAndWindowCloseProduceNoCompileOutput(string action)
    {
        using var fixture = new Fixture();
        var window = fixture.Open(headings: false);
        if (action == "window-close") window.Close();
        else fixture.Click(action);
        Assert.False(window.IsVisible);
        Assert.False(window.Saved);
        Assert.Empty(window.Result.CompiledText);
        Assert.Empty(window.Result.SelectedNoteTexts);
        Assert.False(window.Headings);
        Assert.Equal(action != "finishButton", ZetlStateRules.IsActiveStatus(fixture.Project));
    }

    [AvaloniaTheory]
    [InlineData("copyButton")]
    [InlineData("pastePlainButton")]
    [InlineData("saveBucketButton")]
    public void LargeSelectionCompletesWithEveryOffscreenSlipInOrder(string action)
    {
        using var fixture = new Fixture();
        var inbox = fixture.Project.Buckets.Single(item => item.Name == "Inbox");
        fixture.Store.AddSlips(inbox, Enumerable.Range(0, 5000).Select(i => $"large slip {i}"), "copy");
        var expected = fixture.Store.GetSlipDisplayItems(fixture.Project).Select(item => item.Slip.Text.Trim()).ToArray();
        var window = fixture.Open();
        fixture.Click("selectAllButton");
        fixture.Layout();

        output.WriteLine($"Compose rows={fixture.Rows.Length}, realized={fixture.List.GetRealizedContainers().Count()}");
        Assert.Equal(5005, fixture.List.ItemCount);
        Assert.InRange(fixture.List.GetRealizedContainers().Count(), 1, 80);
        Assert.InRange(fixture.RealizedChecks.Length, 1, 80);
        Assert.DoesNotContain("large slip 4999", fixture.Preview.Text);
        Assert.InRange(fixture.Preview.Text!.Length, 1, ComposePreview.MaxCharacters);
        Assert.True(window.FindControl<TextBlock>("previewNotice")!.IsVisible);
        Assert.Contains("third", fixture.Preview.Text);
        var clipboard = new FakeClipboard("before", 1);
        var coordinator = ZetlTestSupport.CreateShortcutCoordinator(fixture.Store, clipboard,
            new FakeNotificationSink(), out _, out _);
        window.Closing += (_, _) => coordinator.CompleteCompile(new(false, fixture.Project, null), window.Result);
        fixture.Click(action);

        Assert.Equal(expected, window.Result.SelectedNoteTexts);
        Assert.Equal(action == "saveBucketButton", window.Result.SaveToBucket);
        Assert.Equal(action == "pastePlainButton", window.Result.PasteNow);
        if (action == "saveBucketButton")
            Assert.Equal(expected, inbox.Slips.TakeLast(expected.Length).Select(slip => slip.Text));
    }

    [AvaloniaTheory]
    [InlineData("Formatted", "copyButton", false)]
    [InlineData("Plain", "pasteButton", false)]
    [InlineData("TSV", "copyButton", false)]
    [InlineData("Formatted", "pastePlainButton", false)]
    [InlineData("Formatted", "saveBucketButton", false)]
    [InlineData("Formatted", "saveBucketButton", true)]
    [InlineData("Plain", "saveBucketButton", true)]
    [InlineData("TSV", "saveBucketButton", true)]
    public void LimitedPreviewNeverTruncatesClipboardOrSavedOutput(string mode, string action, bool flatten)
    {
        using var fixture = new Fixture();
        var inbox = fixture.Project.Buckets.Single(item => item.Name == "Inbox");
        var large = "start " + new string('x', ComposePreview.MaxCharacters * 3) + " 😀 UNIQUE-END";
        fixture.Store.UpdateSlip(inbox.Slips[0], large);
        var selected = fixture.Store.GetSlipDisplayItems(fixture.Project, [inbox]);
        var window = fixture.Open();
        window.FindControl<ComboBox>("compileModeBox")!.SelectedItem = mode;
        window.FindControl<NumericUpDown>("tsvRowLengthBox")!.Value = 2;
        window.FindControl<CheckBox>("flattenCheck")!.IsChecked = flatten;
        window.FindControl<ComboBox>("destinationBucketBox")!.Text = "Complete output";
        var expected = action == "pastePlainButton" || mode == "Plain"
            ? ZetlComposeOutput.Unformatted(selected)
            : mode == "TSV" ? ZetlComposeOutput.Tsv(selected, 2)
            : ZetlComposeOutput.PlainText(fixture.Project, selected);
        var clipboard = new FakeClipboard("before", 1);
        var coordinator = ZetlTestSupport.CreateShortcutCoordinator(fixture.Store, clipboard,
            new FakeNotificationSink(), out _, out _);
        window.Closing += (_, _) => coordinator.CompleteCompile(new(false, fixture.Project, null), window.Result);

        Assert.True(window.FindControl<Grid>("previewStatusPanel")!.IsVisible);
        Assert.Contains("Copy, paste, and save include all", window.FindControl<TextBlock>("previewNotice")!.Text);
        Assert.DoesNotContain("UNIQUE-END", fixture.Preview.Text);
        Assert.InRange(fixture.Preview.Text!.Length, 1, ComposePreview.MaxCharacters);
        fixture.Click(action);

        Assert.Equal(expected, window.Result.CompiledText);
        Assert.Equal(new[] { large, "second" }, window.Result.SelectedNoteTexts);
        if (action == "saveBucketButton")
            Assert.Equal(flatten ? new[] { expected } : new[] { large, "second" },
                fixture.Project.Buckets.Single(bucket => bucket.Name == "Complete output").Slips.Select(slip => slip.Text));
        else
        {
            Assert.Equal(expected, clipboard.Text);
            if (window.Result.CompiledHtml is not null) Assert.Contains("UNIQUE-END", clipboard.RichHtml);
        }
    }

    [AvaloniaFact]
    public void FullPreviewCanBeExpandedAndLimitedAndResetsWhenInputsChange()
    {
        using var fixture = new Fixture();
        var inbox = fixture.Project.Buckets.Single(item => item.Name == "Inbox");
        fixture.Store.AddSlips(inbox, Enumerable.Range(0, 500).Select(i => $"preview row {i} " + new string('x', 40)), "copy");
        var other = fixture.Store.CreateProject("Small source", ["Rows"], "Rows");
        fixture.Store.AddSlip(other.Buckets.Single(bucket => bucket.Name == "Rows"), "small output", "copy");
        var window = fixture.Open();
        var expected = ZetlComposeOutput.PlainText(fixture.Project, fixture.Store.GetSlipDisplayItems(fixture.Project, [inbox]));
        var limited = fixture.Preview.Text;
        Assert.DoesNotContain("preview row 499", limited);
        fixture.Click("fullPreviewButton");
        Assert.Equal(expected, fixture.Preview.Text);
        Assert.Equal("Limit preview", window.FindControl<Button>("fullPreviewButton")!.Content);
        fixture.Click("fullPreviewButton");
        Assert.Equal(limited, fixture.Preview.Text);
        fixture.Click("fullPreviewButton");
        window.FindControl<CheckBox>("headingsCheck")!.IsChecked = false;
        Assert.DoesNotContain("preview row 499", fixture.Preview.Text);
        Assert.Equal("Show full preview", window.FindControl<Button>("fullPreviewButton")!.Content);
        fixture.Click("fullPreviewButton");
        window.FindControl<ComboBox>("compileModeBox")!.SelectedItem = "TSV";
        Assert.InRange(fixture.Preview.Text!.Length, 1, ComposePreview.MaxCharacters);
        Assert.Equal("Show full preview", window.FindControl<Button>("fullPreviewButton")!.Content);
        fixture.Click("fullPreviewButton");
        window.FindControl<NumericUpDown>("tsvRowLengthBox")!.Value = 2;
        Assert.DoesNotContain("preview row 499", fixture.Preview.Text);
        Assert.Equal("Show full preview", window.FindControl<Button>("fullPreviewButton")!.Content);
        fixture.Click("fullPreviewButton");
        window.FindControl<CheckBox>("sessionOnlyCheck")!.IsChecked = true;
        Assert.DoesNotContain("preview row 499", fixture.Preview.Text);
        Assert.Equal("Show full preview", window.FindControl<Button>("fullPreviewButton")!.Content);
        fixture.Click("fullPreviewButton");
        fixture.Click("selectNoneButton");
        Assert.Empty(fixture.Preview.Text!);
        Assert.False(window.FindControl<Grid>("previewStatusPanel")!.IsVisible);
        fixture.Click("selectAllButton");
        fixture.Click("fullPreviewButton");
        window.FindControl<ComboBox>("sourceProjectBox")!.SelectedItem = other;
        Assert.Contains("small output", fixture.Preview.Text);
        Assert.False(window.FindControl<Grid>("previewStatusPanel")!.IsVisible);
        fixture.Click("copyButton");
        Assert.Equal(new[] { "small output" }, window.Result.SelectedNoteTexts);
    }

    [AvaloniaFact]
    public void RecycledCheckboxesKeepSelectionAndAggregateOffscreenBucketState()
    {
        using var fixture = new Fixture();
        var inbox = fixture.Project.Buckets.Single(item => item.Name == "Inbox");
        fixture.Store.AddSlips(inbox, Enumerable.Range(0, 600).Select(i => $"scroll slip {i}"), "copy");
        fixture.Open();
        var header = fixture.Rows.Single(row => row.IsHeader && row.Label.StartsWith("Inbox (", StringComparison.Ordinal));
        var first = fixture.Rows.First(row => row.Item?.Bucket == inbox);
        var last = fixture.Rows.Single(row => row.Item?.Slip.Text == "scroll slip 599");
        fixture.ScrollTo(last).IsChecked = false;
        Assert.Null(header.IsChecked);
        Assert.DoesNotContain("scroll slip 599", fixture.Preview.Text);
        Assert.True(first.IsChecked);
        Assert.DoesNotContain(fixture.RealizedChecks, check => ReferenceEquals(check.DataContext, header));

        var changes = 0;
        fixture.Preview.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBox.TextProperty) changes++;
        };
        fixture.Click("selectNoneButton");
        Assert.Equal(1, changes);
        Assert.All(fixture.Rows, row => Assert.False(row.IsChecked));
        var firstCheck = fixture.ScrollTo(first);
        Assert.False(firstCheck.IsChecked);
        firstCheck.IsChecked = true;
        Assert.Null(header.IsChecked);
        Assert.False(fixture.ScrollTo(last).IsChecked);

        changes = 0;
        var headerCheck = fixture.ScrollTo(header);
        Assert.Null(headerCheck.IsChecked);
        Assert.Null(header.IsChecked);
        Assert.Equal(0, changes);
        headerCheck.IsChecked = true;
        Assert.Equal(1, changes);
        Assert.True(fixture.ScrollTo(last).IsChecked);
        Assert.All(fixture.Rows.Where(row => row.Item?.Bucket == inbox), row => Assert.True(row.IsChecked));
        Assert.InRange(fixture.RealizedChecks.Length, 1, 80);
        fixture.Click("copyButton");
        Assert.Equal(602, fixture.Window.Result.SelectedNoteTexts.Count);
        Assert.DoesNotContain("third", fixture.Window.Result.SelectedNoteTexts);
    }

    [AvaloniaFact]
    public void ReplacingTheSourceDetachesOldSelectionAndHandlesAnEmptyFilter()
    {
        using var fixture = new Fixture();
        var other = fixture.Store.CreateProject("New source", ["Rows"], "Rows");
        var bucket = other.Buckets.Single(item => item.Name == "Rows");
        var slip = fixture.Store.AddSlip(bucket, "old session", "copy");
        slip.SessionId = "previous-session";
        var window = fixture.Open();
        var retired = fixture.Rows;
        window.FindControl<ComboBox>("sourceProjectBox")!.SelectedItem = other;
        Assert.Contains("old session", fixture.Preview.Text);
        var changes = 0;
        fixture.Preview.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBox.TextProperty) changes++;
        };
        foreach (var row in retired) row.IsChecked = false;
        Assert.Equal(0, changes);
        var oldSession = fixture.Rows;
        window.FindControl<CheckBox>("sessionOnlyCheck")!.IsChecked = true;
        fixture.Layout();
        Assert.Empty(fixture.Rows);
        Assert.True(window.FindControl<TextBlock>("emptySelectionText")!.IsVisible);
        Assert.Empty(fixture.Preview.Text!);
        changes = 0;
        foreach (var row in oldSession) row.IsChecked = false;
        Assert.Equal(0, changes);
        window.FindControl<CheckBox>("sessionOnlyCheck")!.IsChecked = false;
        Assert.Contains("old session", fixture.Preview.Text);
        fixture.Click("copyButton");
        Assert.Equal(new[] { "old session" }, window.Result.SelectedNoteTexts);
    }

    [AvaloniaFact]
    public void SpaceTogglesTheFocusedCheckboxOrKeyboardSelectedRowOnce()
    {
        using var fixture = new Fixture();
        var window = fixture.Open();
        var (header, notes) = fixture.Group("Inbox");
        notes[0].Focus();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.False(notes[0].IsChecked);
        Assert.Null(header.IsChecked);
        fixture.List.SelectedItem = notes[1].DataContext;
        var space = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space };
        fixture.List.RaiseEvent(space);
        Assert.True(space.Handled);
        Assert.Empty(fixture.Preview.Text!);
        fixture.List.SelectedItem = header.DataContext;
        fixture.List.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
        Assert.True(header.IsChecked);
        Assert.All(notes, note => Assert.True(note.IsChecked));
        header.Focus();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.False(header.IsChecked);
        Assert.All(notes, note => Assert.False(note.IsChecked));
        fixture.List.Focus();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.True(header.IsChecked);
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        Assert.Same(notes[0].DataContext, fixture.List.SelectedItem);
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.False(notes[0].IsChecked);
        Assert.Null(header.IsChecked);
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, KeyModifiers = KeyModifiers.Control });
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Enter });
        Assert.Equal(new[] { "first", "second" }, window.Result.SelectedNoteTexts);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TempStateFile temp = new();
        public ZetlStateStore Store { get; }
        public ZetlProject Project { get; }
        public CompileWindow Window { get; private set; } = null!;
        public TextBox Preview => Window.FindControl<TextBox>("previewBox")!;
        public ListBox List => Window.FindControl<ListBox>("selectionHost")!;
        public SelectionRow[] Rows => List.ItemsSource!.Cast<SelectionRow>().ToArray();
        public CheckBox[] RealizedChecks => List.GetVisualDescendants().OfType<CheckBox>().ToArray();

        public void Layout()
        {
            Dispatcher.UIThread.RunJobs();
            Window.UpdateLayout();
        }

        public CheckBox ScrollTo(SelectionRow row)
        {
            List.ScrollIntoView(row);
            Layout();
            return RealizedChecks.Single(check => ReferenceEquals(check.DataContext, row));
        }

        public (CheckBox CheckBox, CheckBox[] Notes) Group(string name)
        {
            Layout();
            var header = Rows.Single(row => row.IsHeader && row.Label.StartsWith(name + " (", StringComparison.Ordinal));
            return (RealizedChecks.Single(check => ReferenceEquals(check.DataContext, header)),
                RealizedChecks.Where(check => ((SelectionRow)check.DataContext!).Item?.Bucket.Name == name).ToArray());
        }

        public void Click(string name) => Window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        public Fixture()
        {
            Store = new ZetlStateStore(temp.Path, "compose-test");
            Project = Store.CreateProject("Source", ["Inbox", "Ideas"], "Inbox");
            // Keep the starting row length distinct from the second source.
            var inbox = Project.Buckets.Single(item => item.Name == "Inbox");
            inbox.Settings.DefaultTsvRowLength = 5;
            Store.AddSlip(inbox, "first", "copy");
            Store.AddSlip(inbox, "second", "copy");
            Store.AddSlip(Project.Buckets.Single(item => item.Name == "Ideas"), "third", "copy");
        }

        public CompileWindow Open(IReadOnlyList<ZetlBucket>? scope = null, bool headings = true, bool ctrlEnterPastes = true)
        {
            Window = new CompileWindow(Store, Project, scope, ctrlEnterPastes, headings) { ShowActivated = false };
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            return Window;
        }

        public void Dispose()
        {
            if (Window?.IsVisible == true) Window.Close();
            Dispatcher.UIThread.RunJobs();
            temp.Dispose();
        }
    }
}
