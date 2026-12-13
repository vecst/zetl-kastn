using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KASTN;
using Xunit;
using ZETL.Contracts;

namespace ZETL.Tests;

public partial class ZetlUITests
{
    [AvaloniaFact]
    public async Task GroupUsesTheCenterSelectionAndCanMoveBetweenSiblingSlips()
    {
        await using var h = await NativeActionHarness.CreateAsync(_ => { });
        var window = h.Window;
        var parent = h.Source.Buckets[0];
        var left = h.EditedSlip;
        var selectedOne = h.Store.AddSlip(parent, "Selected one", "copy");
        var middle = h.Store.AddSlip(parent, "Between the choices", "copy");
        var selectedTwo = h.Store.AddSlip(parent, "Selected two", "copy");
        var right = h.Store.AddSlip(parent, "After the choices", "copy");
        await h.Controller.SynchronizeAsync();
        var reader = WindowField<KastnReaderPresenter>(window, "readerPresenter");
        await WaitForConditionAsync(() => reader.Blocks.ContainsKey(right.Id), "All the slips should appear in the center.");
        window.UpdateLayout();
        void ClickSlip(string id, RawInputModifiers modifiers)
        {
            var block = reader.Blocks[id];
            var point = block.TranslatePoint(new Point(12, block.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left, modifiers);
            window.MouseUp(point, MouseButton.Left, modifiers);
            Dispatcher.UIThread.RunJobs();
        }
        ClickSlip(selectedTwo.Id, RawInputModifiers.None);
        ClickSlip(selectedOne.Id, RawInputModifiers.Control);

        await InvokeWorkflow(window, "InsertGroupBucketAsync", (Func<Task<string?>>)(() => Task.FromResult<string?>("Research")));
        var group = Assert.Single(h.Source.Buckets.Where(bucket => bucket.Name == "Research"));
        await WaitForConditionAsync(() => window.treeProjection.Find(group.Id) is not null && reader.SlipOrder.Take(5)
            .SequenceEqual([left.Id, selectedOne.Id, selectedTwo.Id, middle.Id, right.Id]),
            "The group should appear where the first selected slip was.");
        Assert.Equal(new[] { selectedOne.Id, selectedTwo.Id }, group.Slips.Select(slip => slip.Id));
        Assert.Equal(new[] { left.Id, group.Id, middle.Id, right.Id },
            window.treeProjection.Find(parent.Id)!.Children.Select(node => node.Id));

        var index = new KastnProjectIndex(h.Controller.Current.Project!);
        var drop = KastnDropPlanner.Plan(index, group.Id, false, [],
            new(KastnDropTargetKind.Slip, middle.Id, KastnDropEdge.After));
        Assert.NotNull(drop);
        Assert.Equal(KastnDropAction.GroupPlace, drop.Action);
        await InvokeWorkflow(window, "ApplyDropAsync", drop);
        await WaitForConditionAsync(() => reader.SlipOrder.Take(5)
            .SequenceEqual([left.Id, middle.Id, selectedOne.Id, selectedTwo.Id, right.Id]),
            "Dropping after the middle slip should keep the group between its siblings.");
        Assert.Equal(new ZetlGroupPlacement(right.Id), group.GroupPlacement);
        Assert.Equal(new[] { left.Id, middle.Id, group.Id, right.Id },
            window.treeProjection.Find(parent.Id)!.Children.Select(node => node.Id));
        Assert.Single(window.viewerDocumentPanel.GetVisualDescendants().OfType<TextBlock>().Where(text => text.Text == parent.Name));

    }

    [AvaloniaFact]
    public async Task CenterTypographyAndStrikeApplyOnlyToSelectedWords()
    {
        await using var h = await NativeActionHarness.CreateAsync(_ => { });
        var window = h.Window;
        window.slipEditor.Text = "one two three";
        window.editInMainViewMenuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var center = WindowField<KastnSlipTextEditor>(window, "centerSlipEditor");
        Dispatcher.UIThread.RunJobs();
        Assert.True(center.IsFocused);
        center.SelectionStart = 4;
        center.SelectionEnd = 7;

        async Task WaitForStyle(string kind, string? value = null)
        {
            await WaitForConditionAsync(() => h.EditedSlip.InlineStyles.Any(style => style.Kind == kind
                    && style.Start == 4 && style.Length == 3 && style.Value == value)
                && !WindowField<KastnMutationCoordinator>(window, "mutations").IsBusy, $"Expected saved {kind}.");
            Assert.Equal("two", center.SelectedText);
        }

        window.strikeButton.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await WaitForStyle(ZetlInlineStyleKinds.Strike);
        window.italicButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForStyle(ZetlInlineStyleKinds.Italic);
        window.fontSizeBox.SelectedItem = window.fontSizeBox.Items.OfType<KastnFontSizeItem>().Single(item => item.Value == 24);
        await WaitForStyle(ZetlInlineStyleKinds.FontSize, "24");
        window.textColorBox.SelectedItem = window.textColorBox.Items.OfType<KastnTextColorItem>().Single(item => item.Value == "#DC2626");
        await WaitForStyle(ZetlInlineStyleKinds.TextColor, "#DC2626");
        Assert.False(h.EditedSlip.Strike);
        Assert.False(h.EditedSlip.Italic);
        Assert.Equal(0, h.EditedSlip.FontSize);
        Assert.Equal("", h.EditedSlip.TextColor);
        Assert.Equal("one two three", h.EditedSlip.Text);

        var presenter = Assert.Single(center.GetVisualDescendants().OfType<KastnSlipTextPresenter>());
        var runs = presenter.TextLayout.TextLines.SelectMany(line => line.TextRuns)
            .OfType<Avalonia.Media.TextFormatting.ShapedTextRun>();
        Assert.Contains(runs, run => run.Text.ToString() == "two" && run.Properties.FontRenderingEmSize == 24
            && run.Properties.Typeface.Style == FontStyle.Italic
            && run.Properties.TextDecorations?.Count == 1);
    }

    [AvaloniaFact]
    public async Task CenterCtrlAndShiftClicksShareSelectionAndDoubleClickRenamesBucket()
    {
        await using var h = await NativeActionHarness.CreateAsync(_ => { });
        var w = h.Window;
        h.Store.AddSlip(h.Source.Buckets[0], "middle", "copy");
        await h.Controller.SynchronizeAsync();
        var reader = WindowField<KastnReaderPresenter>(w, "readerPresenter");
        await WaitForConditionAsync(() => reader.SlipOrder.Count == 3, "The third slip should appear in the center.");
        w.UpdateLayout();
        var order = reader.SlipOrder.ToArray();
        void Click(Control control, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            var point = control.TranslatePoint(new Point(12, control.Bounds.Height / 2), w)!.Value;
            w.MouseDown(point, MouseButton.Left, modifiers);
            w.MouseUp(point, MouseButton.Left, modifiers);
            Dispatcher.UIThread.RunJobs();
        }
        string[] Selected() => w.projectTree.SelectedItems!.OfType<KastnTreeNode>().Select(node => node.Id).ToArray();
        Click(reader.Blocks[order[0]]);
        Click(reader.Blocks[order[2]], RawInputModifiers.Shift);
        Assert.Equal(order.Order(), Selected().Order());
        Assert.All(order, id => Assert.NotSame(Brushes.Transparent, reader.Blocks[id].BorderBrush));
        Click(reader.Blocks[order[1]], RawInputModifiers.Control);
        Assert.Equal(new[] { order[0], order[2] }.Order(), Selected().Order());
        Assert.Same(Brushes.Transparent, reader.Blocks[order[1]].BorderBrush);

        TextBox EditHeading(string name)
        {
            var heading = w.viewerDocumentPanel.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == name);
            var host = heading.Parent;
            heading.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            w.UpdateLayout();
            Click(heading);
            var selectedBucket = Assert.IsType<KastnTreeNode>(w.projectTree.SelectedItem);
            Assert.Equal(KastnTreeNodeKind.Bucket, selectedBucket.Kind);
            Assert.Equal(name, selectedBucket.Bucket!.Name);
            Assert.NotSame(Brushes.Transparent, heading.Background);
            Click(heading);
            Assert.Empty(w.OwnedWindows);
            var editor = Assert.Single(w.viewerDocumentPanel.GetVisualDescendants().OfType<TextBox>());
            Assert.Same(host, editor.Parent);
            Assert.Equal(name, editor.SelectedText);
            return editor;
        }

        var bucket = h.Source.Buckets[0];
        var editor = EditHeading(bucket.Name);
        editor.Text = "Renamed in center";
        Assert.True(WindowShortcut(editor, Key.Enter, KeyModifiers.None).Handled);
        await WaitForConditionAsync(() => bucket.Name == "Renamed in center", "The same bucket should be renamed.");
        await WaitForConditionAsync(() => editor.Parent is null, "The saved heading should return.");
        Assert.Contains(w.viewerDocumentPanel.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Text == "Renamed in center");

        var otherBucket = h.Source.Buckets[1];
        var originalName = otherBucket.Name;
        editor = EditHeading(originalName);
        editor.Text = "Discard this name";
        Assert.True(WindowShortcut(editor, Key.Escape, KeyModifiers.None).Handled);
        Assert.Null(editor.Parent);
        Assert.Equal(originalName, otherBucket.Name);

        editor = EditHeading(bucket.Name);
        editor.Text = "Renamed on selection change";
        Click(reader.Blocks[order[1]]);
        await WaitForConditionAsync(() => bucket.Name == "Renamed on selection change"
            && editor.Parent is null && Selected().SequenceEqual([order[1]]),
            "Selecting a slip should save the bucket name and leave heading edit mode.");
        Assert.NotSame(Brushes.Transparent, reader.Blocks[order[1]].BorderBrush);

        editor = EditHeading(otherBucket.Name);
        editor.Text = "Renamed by click away";
        Click(w.viewerDocumentScroll);
        await WaitForConditionAsync(() => otherBucket.Name == "Renamed by click away" && editor.Parent is null,
            "Clicking reader space should save and close the heading field.");
    }

    [AvaloniaFact]
    public async Task RibbonFormatsTheLastTextSelectionInEitherEditorAndKeepsTheBodyPlain()
    {
        await using var h = await NativeActionHarness.CreateAsync(_ => { });
        var window = h.Window;
        var right = window.slipEditor;
        right.Focus();
        right.Text = "one two three";
        right.SelectionStart = 0;
        right.SelectionEnd = 3;
        window.boldButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForConditionAsync(() => h.EditedSlip.InlineStyles.Any(style =>
            style.Kind == ZetlInlineStyleKinds.Bold && style.Start == 0 && style.Length == 3), "Bold should save.");
        await WaitForConditionAsync(() => !WindowField<KastnMutationCoordinator>(window, "mutations").IsBusy,
            "The formatting save should settle.");
        Assert.Equal("one two three", right.Text);
        Assert.Equal("one", right.SelectedText);

        window.editInMainViewMenuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var center = WindowField<KastnSlipTextEditor>(window, "centerSlipEditor");
        Dispatcher.UIThread.RunJobs();
        Assert.True(center.IsFocused);
        center.SelectionStart = 4;
        center.SelectionEnd = 7;
        window.underlineButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForConditionAsync(() => h.EditedSlip.InlineStyles.Any(style =>
            style.Kind == ZetlInlineStyleKinds.Underline && style.Start == 4 && style.Length == 3), "Underline should save.");
        await WaitForConditionAsync(() => !WindowField<KastnMutationCoordinator>(window, "mutations").IsBusy,
            "The formatting save should settle.");
        Assert.Equal("one two three", h.EditedSlip.Text);
        Assert.Equal("two", center.SelectedText);
        foreach (var editor in new[] { center, right })
        {
            var presenter = Assert.Single(editor.GetVisualDescendants().OfType<KastnSlipTextPresenter>());
            var runs = presenter.TextLayout.TextLines.SelectMany(line => line.TextRuns)
                .OfType<Avalonia.Media.TextFormatting.ShapedTextRun>().ToArray();
            Assert.Contains(runs, run => run.Text.ToString() == "one" && run.Properties.Typeface.Weight == FontWeight.Bold);
            Assert.Contains(runs, run => run.Text.ToString() == "two" && run.Properties.TextDecorations?.Count > 0);
            Assert.Contains(runs, run => run.Text.ToString().Contains("three")
                && run.Properties.Typeface.Weight != FontWeight.Bold && run.Properties.TextDecorations is null);
        }

        window.underlineButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitForConditionAsync(() => h.EditedSlip.InlineStyles.All(style =>
            style.Kind != ZetlInlineStyleKinds.Underline), "Clicking again should remove underline on the same words.");
        await WaitForConditionAsync(() => !WindowField<KastnMutationCoordinator>(window, "mutations").IsBusy,
            "The underline removal should settle.");

        center.Text = "new one two three";
        Assert.Equal(center.Text, right.Text);
        Assert.True(WindowShortcut(center, Key.S).Handled);
        await WaitForConditionAsync(() => h.EditedSlip.Text == "new one two three" && !window.editorState.IsDirty,
            "Typing in the center should save the shared draft.");
        Assert.Contains(h.EditedSlip.InlineStyles, style =>
            style.Kind == ZetlInlineStyleKinds.Bold && style.Start == 4 && style.Length == 3);
    }

    [AvaloniaFact]
    public async Task ParagraphMenuKeepsSelectionAndCommitsFormattingWithTheDraft()
    {
        await using var h = await NativeActionHarness.CreateAsync(_ => { });
        var window = h.Window;
        var editor = window.slipEditor;
        editor.Focus();
        editor.Text = "Draft with selected words";
        editor.SelectionStart = 11;
        editor.SelectionEnd = 19;
        Dispatcher.UIThread.RunJobs();

        window.paragraphToolsButton.Focus();
        var flyout = window.paragraphToolsButton.Flyout!;
        flyout.ShowAt(window.paragraphToolsButton);
        Dispatcher.UIThread.RunJobs();
        Assert.True(flyout.IsOpen);
        Assert.Equal("selected", editor.SelectedText);
        Assert.Equal("baseline", h.EditedSlip.Text);

        window.alignCenterButton.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        flyout.Hide();
        await WaitForConditionAsync(() => h.EditedSlip.Align == "center" && !window.editorState.IsDirty,
            "The ribbon command should apply alignment and save the draft together.");
        Assert.Equal("Draft with selected words", h.EditedSlip.Text);
    }

    [AvaloniaTheory]
    [InlineData("button")]
    [InlineData("menu")]
    public void RepeatedBoardActionsKeepPaneWidthsAndComposerDrafts(string route)
    {
        var (window, _, _) = WorkflowWindow();
        try
        {
            var widths = new[] { new GridLength(247), new GridLength(5), new GridLength(7), new GridLength(341) };
            var indices = new[] { 0, 1, 3, 4 };
            for (var i = 0; i < indices.Length; i++) window.mainColumnsGrid.ColumnDefinitions[indices[i]].Width = widths[i];
            window.viewModeBoardButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var board = WindowField<KastnBoardPresenter>(window, "boardPresenter");
            var card = board.Card("render-one");
            var composer = BoardComposerControls(board.ColumnCards("render-bucket")!);
            composer.Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            composer.Box.Text = "Keep this board draft";
            if (route == "button") window.viewModeBoardButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else window.boardModeMenuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Same(card, board.Card("render-one"));
            Assert.Equal("Keep this board draft", composer.Box.Text);
            window.viewModeListButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.viewModeListButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (var i = 0; i < indices.Length; i++) Assert.Equal(widths[i], window.mainColumnsGrid.ColumnDefinitions[indices[i]].Width);
            Assert.True(window.treePaneBorder.IsVisible);
            Assert.True(window.rightPaneBorder.IsVisible);
            Assert.False(window.boardModeMenuItem.IsChecked);
            window.viewModeBoardButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(composer.Box, BoardComposerControls(board.ColumnCards("render-bucket")!).Box);
            Assert.Equal("Keep this board draft", composer.Box.Text);
        }
        finally { CloseWindow(window); }
    }

    [AvaloniaFact]
    public void AdvertisedBoardShortcutTogglesOnceAndLeavesOtherModifiersUnclaimed()
    {
        var (window, _, _) = WorkflowWindow();
        try
        {
            window.slipEditor.Focus();
            var widths = window.mainColumnsGrid.ColumnDefinitions.Select(column => column.Width).ToArray();
            var first = WindowShortcut(window.slipEditor, Key.B);
            Assert.True(first.Handled);
            Assert.True(window.boardPanel.IsVisible);
            Assert.True(window.boardModeMenuItem.IsChecked);
            Assert.False(WindowShortcut(window, Key.B, KeyModifiers.Control | KeyModifiers.Shift).Handled);
            Assert.True(window.boardPanel.IsVisible);
            Assert.True(WindowShortcut(window, Key.B).Handled);
            Assert.False(window.boardPanel.IsVisible);
            Assert.Equal(widths, window.mainColumnsGrid.ColumnDefinitions.Select(column => column.Width));
        }
        finally { CloseWindow(window); }
    }

    [AvaloniaTheory]
    [InlineData("menu")]
    [InlineData("keyboard")]
    public async Task AdvertisedNewSlipRoutesSaveTheDraftAndCreateExactlyOneSlip(string route)
    {
        var writes = new List<ZetlCommandKind>();
        await using var h = await NativeActionHarness.CreateAsync(command => { lock (writes) writes.Add(command.Kind); });
        var window = h.Window;
        var count = h.Source.Buckets.Sum(bucket => bucket.Slips.Count);
        window.slipEditor.Text = "Draft saved before creating";
        Dispatcher.UIThread.RunJobs();
        if (route == "menu") window.newSlipMenuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        else Assert.True(WindowShortcut(window.slipEditor, Key.N).Handled);
        await WaitForConditionAsync(() => h.Source.Buckets.Sum(bucket => bucket.Slips.Count) == count + 1
            && !WindowField<KastnMutationCoordinator>(window, "mutations").IsBusy, "New-slip route should complete.");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Draft saved before creating", h.EditedSlip.Text);
        var created = h.Source.Buckets.SelectMany(bucket => bucket.Slips).Single(slip => slip.Source == "kastn");
        Assert.Contains(created, h.Source.Buckets[0].Slips);
        Assert.Equal(created.Id, window.editorState.SlipId);
        lock (writes)
        {
            Assert.Single(writes.Where(kind => kind == ZetlCommandKind.UpdateSlip));
            Assert.Single(writes.Where(kind => kind == ZetlCommandKind.AddSlip));
        }
    }

    [AvaloniaTheory]
    [InlineData("menu")]
    [InlineData("keyboard")]
    public async Task NewSlipClearsTheTypeFilterAndBindsTheCreatedTextSlip(string route)
    {
        await using var h = await NativeActionHarness.CreateAsync(_ => { });
        var window = h.Window;
        window.typeFilterBox.SelectedIndex = 3; // Pictures excludes the text slips.
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Filters (1) ▾", window.filtersButton.Content);
        Assert.Null(window.editorState.SlipId);
        if (route == "menu") window.newSlipMenuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        else Assert.True(WindowShortcut(window, Key.N).Handled);
        await WaitForConditionAsync(() => h.Source.Buckets.SelectMany(bucket => bucket.Slips).Any(slip => slip.Source == "kastn")
            && !WindowField<KastnMutationCoordinator>(window, "mutations").IsBusy, "Filtered creation should settle.");
        Dispatcher.UIThread.RunJobs();
        var created = h.Source.Buckets.SelectMany(bucket => bucket.Slips).Single(slip => slip.Source == "kastn");
        Assert.Equal(0, window.typeFilterBox.SelectedIndex);
        Assert.Equal("Filters ▾", window.filtersButton.Content);
        Assert.Equal(created.Id, window.editorState.SlipId);
    }

    [AvaloniaTheory]
    [InlineData("menu")]
    [InlineData("keyboard")]
    public void FindRoutesFocusAndSelectTheExistingSearch(string route)
    {
        var (window, _, _) = WorkflowWindow();
        try
        {
            window.searchBox.Text = "baseline";
            Dispatcher.UIThread.RunJobs();
            window.projectTree.Focus();
            if (route == "menu") window.focusSearchMenuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            else Assert.True(WindowShortcut(window.projectTree, Key.F).Handled);
            Assert.True(window.searchBox.IsFocused);
            Assert.Equal("baseline", window.searchBox.SelectedText);
        }
        finally { CloseWindow(window); }
    }

    [AvaloniaFact]
    public async Task RetiredWindowRejectsKeyboardAndBoardRoutesWithoutTransportWork()
    {
        var calls = 0;
        await using var h = await NativeActionHarness.CreateAsync(_ => Interlocked.Increment(ref calls));
        var window = h.Window;
        CloseWindow(window);
        var baseline = Volatile.Read(ref calls);
        Assert.False(WindowShortcut(window, Key.N).Handled);
        Assert.False(WindowShortcut(window, Key.B).Handled);
        Assert.False(WindowShortcut(window, Key.F5, KeyModifiers.None).Handled);
        window.viewModeBoardButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.refreshMenuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await InvokeWorkflow(window, "RefreshAsync");
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.boardPanel.IsVisible);
        Assert.Equal(baseline, Volatile.Read(ref calls));
    }

    [AvaloniaFact]
    public void ToolingConstructorCreatesOwnersWithoutRuntimeInputOrSubscription()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            Assert.Throws<ArgumentNullException>(() => new MainWindow(null!));
            Assert.NotNull(WindowField<KastnLandingPage>(window, "landing"));
            Assert.NotNull(WindowField<KastnMutationCoordinator>(window, "mutations"));
            Assert.Null(window.landingLaneItems.ItemsSource);
            Assert.False(WindowShortcut(window, Key.B).Handled);
            Assert.False(WindowShortcut(window, Key.F5, KeyModifiers.None).Handled);
            CloseWindow(window);
            window.RetireLifetime();
            Assert.False(window.IsVisible);
            Assert.False(window.saveSlipMenuItem.IsEnabled);
        }
        finally { CloseWindow(window); }
    }

    private static KeyEventArgs WindowShortcut(Control target, Key key, KeyModifiers modifiers = KeyModifiers.Control)
    {
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };
        target.RaiseEvent(args);
        Dispatcher.UIThread.RunJobs();
        return args;
    }
}
