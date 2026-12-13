using System.Text.Json;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ZETL;
using ZETL.Contracts;

namespace KASTN;

internal partial class MainWindow
{
    private void OnEditorTextChanged(KastnSlipTextEditor source)
    {
        if (lifetime.IsRetired || editorUpdating || editorState.SlipId is null)
        {
            return;
        }

        var text = source.Text ?? "";
        editorState.ApplyTextEdit(text);
        editorUpdating = true;
        var other = ReferenceEquals(source, slipEditor) ? centerSlipEditor : slipEditor;
        other.Text = text;
        editorUpdating = false;
        UpdateEditorInlineStyles();
        ScheduleDraftJournal();
        UpdateInlineFormatButtons();
        statusText.Text = editorState.IsDirty
            ? "Unsaved changes — saved when you leave the editor."
            : MutationStatus(connection.Current) ?? CreationStatus(connection.Current) ?? connection.Current.Status;
    }

    private async void OnTreeVisibilityClick(object? sender, RoutedEventArgs args)
    {
        args.Handled = true;
        if ((sender as Control)?.DataContext is KastnTreeNode node)
        {
            await ToggleTreeVisibilityAsync(node);
        }
    }

    private async Task ToggleTreeVisibilityAsync(KastnTreeNode node)
    {
        if (visibilityUpdating || !IsOnline || currentProject is null
            || saving && inflightSave is not { IsCompleted: false })
        {
            return;
        }

        var context = CaptureMutationContext();
        var clickedSlips = node.TreeSlips().ToArray();
        var targetIds = clickedSlips.Select(slip => slip.Id).Distinct(StringComparer.Ordinal).ToArray();
        if (targetIds.Length == 0)
        {
            return;
        }
        // Preserve the clicked intent even if a refresh arrives during the save.
        var exclude = clickedSlips.Any(slip => !slip.ExcludedFromViews);
        using var preparation = mutations.TryPrepare(KastnMutationPreparation.Visibility);
        if (preparation is null) return;
        IDisposable? busy = null;
        try
        {
            var savedEditor = await SaveEditorAsync();
            if (!IsCurrentMutation(context))
            {
                return;
            }
            if (!savedEditor)
            {
                statusText.Text = "Save or resolve the current slip before changing visibility.";
                return;
            }

            if (!IsOnline || saving)
            {
                return;
            }
            var targets = targetIds.Select(id => ProjectIndex.Slip(id))
                .OfType<ZetlSlipSnapshot>().ToArray();
            var changed = 0;
            var failed = 0;
            busy = mutations.TryBeginWrite();
            if (busy is null) return;
            await using var refreshBatch = connection.DeferRefresh();
            foreach (var slip in targets.Where(slip => slip.ExcludedFromViews != exclude))
            {
                // Already-sent commands finish in their original project. Stop
                // issuing further commands after navigation or editor reselection.
                if (!IsOnline || !IsCurrentMutation(context))
                {
                    break;
                }
                if (slip.Id == editorState.SlipId && editorState.ConflictCurrent is not null)
                {
                    failed++;
                    continue;
                }
                var mutation = KastnEditorMutationAcceptance.Create(
                    editorState, context.ProjectId, slip, ZetlCommandKind.UpdateSlip,
                    text => new UpdateSlipCommand { Text = text, ExcludedFromViews = exclude });
                pendingEditorMutation = mutation;
                try
                {
                    var response = await ExecuteMutationAsync(mutation.Command);
                    if (response.Status == ZetlResponseStatus.Success && mutation.TryAcceptResponse(response))
                    {
                        changed++;
                        if (mutation.IsCurrentEditor)
                        {
                            PersistEditorAfterSave(context.ProjectId);
                            UpdateEditorFromState();
                        }
                    }
                    else
                    {
                        failed++;
                        if (response.Status == ZetlResponseStatus.Conflict && mutation.ReconcileConflict(response))
                        {
                            ShowConflict();
                        }
                    }
                }
                finally
                {
                    pendingEditorMutation = null;
                }
            }

            if (!IsCurrentMutation(context))
            {
                return;
            }
            await connection.SynchronizeAsync();
            if (IsCurrentMutation(context))
            {
                var action = exclude ? "hidden" : "shown";
                statusText.Text = editorState.ConflictCurrent is not null
                    ? "Resolve the slip conflict before continuing."
                    : failed == 0 ? $"{changed} slip{Plural(changed)} {action}."
                        : $"{changed} slip{Plural(changed)} {action}; {failed} failed.";
            }
        }
        catch (Exception ex) when (
            ex is IOException or InvalidOperationException or OperationCanceledException)
        {
            if (IsCurrentMutation(context))
            {
                statusText.Text = ex.Message;
            }
        }
        finally
        {
            busy?.Dispose();
        }
    }

    // A save response may arrive before its posted UI projection. Settle the
    // saved baseline before a workflow captures authoritative target snapshots.
    private async Task<bool> TrySettleSavedEditorSnapshotAsync(string projectId)
    {
        if (editorState.SlipId is not { } id) return true;
        if (ProjectIndex.Slip(id) is { } displayed && displayed.Revision >= editorState.Revision) return true;
        var latest = connection.Current;
        if (latest.Project?.Id != projectId || latest.Project.Slips.FirstOrDefault(slip => slip.Id == id) is not { } saved
            || saved.Revision < editorState.Revision) return false;
        await snapshots.ApplyAsync(latest);
        return currentProject?.Id == projectId && editorState.SlipId == id
            && IsOnline && !editorState.IsDirty && editorState.ConflictCurrent is null
            && ProjectIndex.Slip(id) is { } displayedAfter && displayedAfter.Revision >= editorState.Revision;
    }

    private Task<bool> SaveEditorAsync() => mutations.SaveAsync(SaveEditorCoreAsync);

    private async Task<bool> SaveEditorCoreAsync()
    {
        // Native close can lose editor focus before Closed retires the window.
        // That focus-loss autosave must not undo an explicit discard decision.
        if (lifetime.AllowClose) return false;
        if (!editorState.IsDirty)
        {
            return editorState.ConflictCurrent is null;
        }

        if (!IsOnline || saving || editorState.ConflictCurrent is not null
            || currentProject is null || editorState.SlipId is null)
        {
            return false;
        }

        var operation = KastnEditorSaveOperation.Create(editorState, currentProject);
        if (operation is null)
        {
            statusText.Text = "A slip needs a title or body.";
            return false;
        }

        using var busy = mutations.TryBeginWrite();
        if (busy is null) return false;
        pendingEditorSave = operation;
        try
        {
            var result = await operation.ExecuteAsync(ExecuteMutationAsync);
            if (lifetime.IsRetired) return false;
            if (result.Saved && operation.IsCurrentEditor)
            {
                PersistEditorAfterSave(operation.ProjectId);
                UpdateEditorFromState();
            }

            if (editorState.ConflictCurrent is not null)
            {
                ShowConflict();
            }
            if (result.Message is { } message)
            {
                statusText.Text = message;
            }
            return result.CanLeaveEditor;
        }
        finally
        {
            pendingEditorSave = null;
        }
    }

    // Set the selected text slip's block alignment (left/center/right). Carries the
    // current editor draft along like the eye-toggle does, so it also commits any
    // pending text edit; the renderer and on-screen View honor Align.
    private Task SetSlipAlignAsync(string align) =>
        SelectedSlips() is [var slip]
            ? UpdateSlipPropertyAsync(
                slip,
                text => new UpdateSlipCommand { Text = text, Align = align },
                $"Slip aligned {align}.")
            : Task.CompletedTask;

    private void UpdateAlignButtons(KastnSelectionContext context, bool canAlign)
    {
        var slip = context.SingleSlip;
        var titleBucket = context.TitleBucket;
        alignLeftButton.IsEnabled = canAlign;
        alignCenterButton.IsEnabled = canAlign;
        alignRightButton.IsEnabled = canAlign;

        var active = titleBucket is not null
            ? ZetlViewRenderer.NormalizeHeadingAlign(titleBucket.HeadingAlign)
            : slip is null ? null : ZetlViewRenderer.SlipAlignment(slip);
        alignLeftButton.FontWeight = active == "left" ? FontWeight.Bold : FontWeight.Normal;
        alignCenterButton.FontWeight = active == "center" ? FontWeight.Bold : FontWeight.Normal;
        alignRightButton.FontWeight = active == "right" ? FontWeight.Bold : FontWeight.Normal;
    }

    // Highlight the list button matching either the selected bucket's default list
    // render kind or the single selected note's own kind, so the buttons read as
    // toggles (pressed when that kind is active) like alignment.
    private void UpdateListButtons(KastnSelectionContext context)
    {
        var slip = context.SingleSlip;
        var bucket = context.TitleBucket;
        var active = bucket is not null
            ? ZetlViewRenderer.BucketRenderKind(bucket)
            : slip is { Type: ZetlSlipType.Text } && !IsSlipInDeleted(slip)
                ? ZetlViewRenderer.SlipBlockKind(slip)
                : "";
        bulletListButton.FontWeight = active == ZetlBlockKinds.Bullet ? FontWeight.Bold : FontWeight.Normal;
        numberListButton.FontWeight = active == ZetlBlockKinds.Ordered ? FontWeight.Bold : FontWeight.Normal;
        taskListButton.FontWeight = active == ZetlBlockKinds.Task ? FontWeight.Bold : FontWeight.Normal;
        headingButton.FontWeight = active == ZetlBlockKinds.Heading ? FontWeight.Bold : FontWeight.Normal;
        quoteButton.FontWeight = active == ZetlBlockKinds.Quote ? FontWeight.Bold : FontWeight.Normal;
        codeBlockButton.FontWeight = active == ZetlBlockKinds.Code ? FontWeight.Bold : FontWeight.Normal;
    }

    private void UpdateSlipTypographyControls(IReadOnlyList<ZetlSlipSnapshot> selected)
    {
        slipTypographyUpdating = true;
        try
        {
            var commonFamily = CommonValue(selected.Select(slip => slip.FontFamily), StringComparer.OrdinalIgnoreCase);
            var commonSize = CommonValue(selected.Select(slip => slip.FontSize));
            var commonColor = CommonValue(selected.Select(slip => slip.TextColor), StringComparer.OrdinalIgnoreCase);
            var source = SelectionEditor;
            var start = Math.Min(source.SelectionStart, source.SelectionEnd);
            var end = Math.Max(source.SelectionStart, source.SelectionEnd);
            if (selected is [var slip] && slip.Id == editorState.SlipId && end > start
                && loadedEditorSelectionVersion == editorState.SelectionVersion)
            {
                var styles = CurrentInlineStyles(slip);
                commonFamily = SelectedTypographyValue(styles, start, end, ZetlInlineStyleKinds.FontFamily, commonFamily ?? "");
                var size = SelectedTypographyValue(styles, start, end, ZetlInlineStyleKinds.FontSize,
                    (commonSize ?? 0).ToString(CultureInfo.InvariantCulture));
                commonSize = int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
                commonColor = SelectedTypographyValue(styles, start, end, ZetlInlineStyleKinds.TextColor, commonColor ?? "");
            }

            if (missingFontChoice is { } missing
                && !string.Equals(missing.Value, commonFamily, StringComparison.OrdinalIgnoreCase))
            {
                fontFamilyChoices.Remove(missing);
                missingFontChoice = null;
            }
            var familyChoice = fontFamilyChoices.FirstOrDefault(choice =>
                string.Equals(choice.Value, commonFamily, StringComparison.OrdinalIgnoreCase));
            if (familyChoice is null && commonFamily is { Length: > 0 })
            {
                familyChoice = missingFontChoice = new(commonFamily, $"{commonFamily} (unavailable)");
                fontFamilyChoices.Add(familyChoice);
            }
            fontFamilyBox.SelectedItem = familyChoice;
            fontSizeBox.SelectedItem = commonSize is null
                ? null
                : FontSizeChoices.FirstOrDefault(choice => choice.Value == commonSize.Value);
            textColorBox.SelectedItem = commonColor is null
                ? null
                : TextColorChoices.FirstOrDefault(choice =>
                    string.Equals(choice.Value, commonColor, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            slipTypographyUpdating = false;
        }

        ApplyEditorTypography(selected.Count == 1 ? selected[0] : null);
    }

    private static string? CommonValue(
        IEnumerable<string> values,
        IEqualityComparer<string> comparer)
    {
        using var enumerator = values.GetEnumerator();
        if (!enumerator.MoveNext())
        {
            return null;
        }

        var first = enumerator.Current;
        while (enumerator.MoveNext())
        {
            if (!comparer.Equals(first, enumerator.Current))
            {
                return null;
            }
        }

        return first;
    }

    private static int? CommonValue(IEnumerable<int> values)
    {
        using var enumerator = values.GetEnumerator();
        if (!enumerator.MoveNext())
        {
            return null;
        }

        var first = enumerator.Current;
        while (enumerator.MoveNext())
        {
            if (first != enumerator.Current)
            {
                return null;
            }
        }

        return first;
    }

    private void ApplyEditorTypography(ZetlSlipSnapshot? slip)
    {
        ApplyEditorTypography(slipEditor, slip);
        ApplyEditorTypography(centerSlipEditor, slip);
    }

    private static void ApplyEditorTypography(KastnSlipTextEditor editor, ZetlSlipSnapshot? slip)
    {
        editor.ClearValue(TextBox.FontFamilyProperty);
        editor.ClearValue(TextBox.FontSizeProperty);
        editor.ClearValue(TextBox.ForegroundProperty);
        editor.FontWeight = slip?.Bold == true ? FontWeight.Bold : FontWeight.Normal;
        editor.FontStyle = slip?.Italic == true ? FontStyle.Italic : FontStyle.Normal;
        editor.WholeSlipStrike = slip?.Strike == true;
        if (slip is null)
        {
            return;
        }

        if (KastnSlipTypography.FamilyOf(slip) is { } fontFamily)
        {
            editor.FontFamily = fontFamily;
        }

        if (KastnSlipTypography.SizeOf(slip) is { } fontSize)
        {
            editor.FontSize = fontSize;
        }

        if (KastnSlipTypography.ForegroundOf(slip) is { } foreground)
        {
            editor.Foreground = foreground;
        }
    }

    private void UpdateInlineFormatButtons(KastnSelectionContext? context = null)
    {
        context ??= CaptureSelectionContext();
        if (!CanReadInlineStyleState(context, out var slip))
        {
            SetInlineFormatButtonActive(ZetlInlineStyleKinds.Bold, false);
            SetInlineFormatButtonActive(ZetlInlineStyleKinds.Underline, false);
            underlineButton.IsEnabled = false;
            SetInlineFormatButtonActive(ZetlInlineStyleKinds.Italic, false);
            SetInlineFormatButtonActive(ZetlInlineStyleKinds.Strike, false);
            SetInlineFormatButtonActive(ZetlInlineStyleKinds.Code, false);
            SetInlineFormatButtonActive(ZetlInlineStyleKinds.Link, false);
            SetInlineFormatButtonActive(ZetlInlineStyleKinds.WikiLink, false);
            return;
        }

        var selectionEditor = SelectionEditor;
        var text = selectionEditor.Text ?? "";
        var start = Math.Clamp(Math.Min(selectionEditor.SelectionStart, selectionEditor.SelectionEnd), 0, text.Length);
        var end = Math.Clamp(Math.Max(selectionEditor.SelectionStart, selectionEditor.SelectionEnd), start, text.Length);
        var styles = CurrentInlineStyles(slip);
        var emptyTarget = KastnInlineStyleEditing.StyleTargetForSelection(text, start, end).Length <= 0;
        var selectedStart = Math.Min(selectionEditor.SelectionStart, selectionEditor.SelectionEnd);
        var selectedLength = Math.Abs(selectionEditor.SelectionEnd - selectionEditor.SelectionStart);
        underlineButton.IsEnabled = selectedLength > 0 && selectionEditor.IsEnabled;
        SetInlineFormatButtonActive(ZetlInlineStyleKinds.Bold, slip.Bold
            || selectedLength > 0 && KastnInlineStyleEditing.IsStyleActiveAtSelection(
                text, styles, selectedStart, selectedLength, ZetlInlineStyleKinds.Bold));
        SetInlineFormatButtonActive(ZetlInlineStyleKinds.Underline, selectedLength > 0
            && KastnInlineStyleEditing.IsStyleActiveAtSelection(
                text, styles, selectedStart, selectedLength, ZetlInlineStyleKinds.Underline));
        SetInlineFormatButtonActive(ZetlInlineStyleKinds.Italic, slip.Italic || selectedLength > 0
            && KastnInlineStyleEditing.IsStyleActiveAtSelection(text, styles, start, selectedLength, ZetlInlineStyleKinds.Italic));
        SetInlineFormatButtonActive(ZetlInlineStyleKinds.Strike, slip.Strike || selectedLength > 0
            && KastnInlineStyleEditing.IsStyleActiveAtSelection(text, styles, start, selectedLength, ZetlInlineStyleKinds.Strike));
        SetInlineFormatButtonActive(
            ZetlInlineStyleKinds.Code,
            emptyTarget
                ? editorState.HasPendingInlineStyle(ZetlInlineStyleKinds.Code)
                : KastnInlineStyleEditing.IsStyleActiveAtSelection(text, styles, start, end - start, ZetlInlineStyleKinds.Code));
        SetInlineFormatButtonActive(
            ZetlInlineStyleKinds.Link,
            KastnInlineStyleEditing.IsStyleActiveAtSelection(text, styles, start, end - start, ZetlInlineStyleKinds.Link));
        SetInlineFormatButtonActive(
            ZetlInlineStyleKinds.WikiLink,
            KastnInlineStyleEditing.IsStyleActiveAtSelection(text, styles, start, end - start, ZetlInlineStyleKinds.WikiLink));
    }

    private void SetInlineFormatButtonActive(string kind, bool active)
    {
        Control button = ZetlInlineStyleKinds.Normalize(kind) switch
        {
            ZetlInlineStyleKinds.Underline => underlineButton,
            ZetlInlineStyleKinds.Italic => italicButton,
            ZetlInlineStyleKinds.Strike => strikeButton,
            ZetlInlineStyleKinds.Code => codeButton,
            ZetlInlineStyleKinds.Link => linkButton,
            ZetlInlineStyleKinds.WikiLink => wikiLinkButton,
            _ => boldButton
        };
        button.Classes.Set("view-format-active", active);
    }

    // Set the selected note's kind, toggling it off when already that kind. The kind is
    // the note's render property — nothing is written into its body text.
    private Task SetSlipBlockKindAsync(string kind)
    {
        var selected = SelectedSlips();
        if (selected.Count != 1)
        {
            return Task.CompletedTask;
        }

        var slip = selected[0];
        var target = ZetlViewRenderer.SlipBlockKind(slip) == kind ? "" : kind;
        var label = target.Length == 0
            ? "Note kind cleared."
            : $"Note {NoteKindActionLabel(target)}.";
        return UpdateSlipPropertyAsync(
            slip, text => new UpdateSlipCommand { Text = text, BlockKind = target }, label);
    }

    // A dual slip carries both text content and an attached picture; its Type is
    // the preferred representation and every renderer, export, and Zetl text-first
    // flow follows it.
    private static bool IsDualRepresentationSlip(ZetlSlipSnapshot slip) =>
        slip.Picture is not null && !string.IsNullOrWhiteSpace(slip.Text);

    private Task ToggleSlipRepresentationAsync()
    {
        if (SelectedSlips() is not [var slip] || !IsDualRepresentationSlip(slip))
        {
            return Task.CompletedTask;
        }

        var toPicture = slip.Type != ZetlSlipType.Picture;
        return UpdateSlipPropertyAsync(
            slip,
            text => new UpdateSlipCommand
            {
                Text = text,
                Type = toPicture ? ZetlSlipType.Picture : ZetlSlipType.Text
            },
            toPicture ? "Presenting as a picture." : "Presenting as text.",
            requireTextType: false);
    }

    private Task AttachSlipPictureAsync() => AttachSlipPictureAsync(PickSlipPictureAsync);

    private async Task AttachSlipPictureAsync(Func<Task<SetSlipPictureCommand?>> pickPicture)
    {
        if (!IsOnline || saving || currentProject is null
            || SelectedSlips() is not [var slip]
            || IsSlipInDeleted(slip)
            || ZetlBlockKinds.IsStructural(slip.BlockKind))
        {
            return;
        }

        var projectId = currentProject.Id;
        var selectionVersion = editorState.SelectionVersion;
        var picture = await pickPicture();
        if (picture is null)
        {
            return;
        }

        // The picker and file stream can outlive the selected editor/project.
        // Re-resolve the original target in its original editor session before IPC.
        if (currentProject?.Id != projectId || editorState.SelectionVersion != selectionVersion
            || SelectedSlips() is not [var selected] || selected.Id != slip.Id
            || ProjectIndex.Slip(slip.Id) is not { } currentSlip
            || ZetlBlockKinds.IsStructural(currentSlip.BlockKind))
        {
            return;
        }
        await SendSlipCommandAsync(
            currentSlip,
            ZetlCommandKind.SetSlipPicture,
            _ => picture,
            currentSlip.Picture is null ? "Picture attached." : "Picture replaced.");
    }

    private async Task<SetSlipPictureCommand?> PickSlipPictureAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add picture",
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.ImageAll]
        });
        if (files.Count != 1)
        {
            return null;
        }

        byte[] pngBytes;
        int width;
        int height;
        try
        {
            // Decode whatever format was picked and normalize it to PNG locally,
            // so the wire carries the same normalized shape captures produce.
            await using var stream = await files[0].OpenReadAsync();
            using var source = new Bitmap(stream);
            width = source.PixelSize.Width;
            height = source.PixelSize.Height;
            using var encoded = new MemoryStream();
            source.Save(encoded);
            pngBytes = encoded.ToArray();
        }
        catch (Exception ex) when (
            ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            statusText.Text = $"Could not read the picture: {ex.Message}";
            return null;
        }

        if (pngBytes.Length > 25 * 1024 * 1024)
        {
            statusText.Text = "The picture exceeds the 25 MB limit.";
            return null;
        }

        return new SetSlipPictureCommand { Bytes = pngBytes, Width = width, Height = height };
    }

    private Task RemoveSlipPictureAsync()
    {
        if (SelectedSlips() is not [var slip] || slip.Picture is null)
        {
            return Task.CompletedTask;
        }

        return SendSlipCommandAsync(
            slip,
            ZetlCommandKind.RemoveSlipPicture,
            _ => new RemoveSlipPictureCommand(),
            "Picture removed.");
    }

    private async Task OnIgnoreBucketRenderKindChangedAsync()
    {
        if (slipRenderOptionUpdating || SelectedSlips() is not [var slip])
        {
            return;
        }

        var ignore = ignoreBucketRenderKindCheck.IsChecked == true;
        await UpdateSlipPropertyAsync(
            slip,
            text => new UpdateSlipCommand
            {
                Text = text,
                IgnoreBucketRenderKind = ignore
            },
            ignore ? "Bucket style ignored for this slip." : "Bucket style applies to this slip.");
    }

    // Toggle a task note's checked state from a checkbox click in the View. Targets the
    // clicked note by id rather than the editor selection.
    private Task ToggleSlipCheckedAsync(string slipId)
    {
        var slip = currentProject?.Slips.FirstOrDefault(item => item.Id == slipId);
        if (slip is null)
        {
            return Task.CompletedTask;
        }

        var toggled = !slip.Checked;
        return UpdateSlipPropertyAsync(
            slip,
            text => new UpdateSlipCommand { Text = text, Checked = toggled },
            toggled ? "Checked." : "Unchecked.");
    }

    // Send one UpdateSlip for a single text note. The representation toggle passes
    // requireTextType: false because it legitimately targets Picture and Url slips.
    private Task UpdateSlipPropertyAsync(
        ZetlSlipSnapshot slip,
        Func<string, UpdateSlipCommand> buildWithText,
        string successText,
        bool requireTextType = true) =>
        requireTextType && slip.Type != ZetlSlipType.Text
            ? Task.CompletedTask
            : SendSlipCommandAsync(slip, ZetlCommandKind.UpdateSlip, buildWithText, successText);

    // Send one revision-checked command for a single slip with the editor-aware
    // handling every slip action shares: skip while the slip has an unresolved
    // conflict, send the editor's revision when the slip is open, surface a
    // conflict in the editor, and refresh. A command that carries the slip's text
    // takes it from the editor draft, so it also commits pending typing; one that
    // does not (a picture change) keeps the draft.
    private async Task SendSlipCommandAsync<TPayload>(
        ZetlSlipSnapshot slip,
        ZetlCommandKind kind,
        Func<string, TPayload> buildWithText,
        string successText)
    {
        if (!IsOnline || saving || currentProject is null || IsSlipInDeleted(slip))
        {
            return;
        }

        var isEditing = string.Equals(slip.Id, editorState.SlipId, StringComparison.Ordinal);
        if (isEditing && editorState.ConflictCurrent is not null)
        {
            return;
        }

        var acceptance = KastnEditorMutationAcceptance.Create(
            editorState, currentProject.Id, slip, kind, buildWithText);
        var command = acceptance.Command;

        using var busy = mutations.TryBeginWrite();
        if (busy is null) return;
        pendingEditorMutation = acceptance;
        try
        {
            var response = await ExecuteMutationAsync(command);
            if (response.Status == ZetlResponseStatus.Conflict)
            {
                if (acceptance.ReconcileConflict(response))
                {
                    ShowConflict();
                }
                return;
            }

            if (response.Status != ZetlResponseStatus.Success)
            {
                statusText.Text = response.Error?.Message ?? $"Update failed: {response.Status}.";
                return;
            }

            if (!acceptance.TryAcceptResponse(response))
            {
                statusText.Text = "The update response did not confirm the updated slip.";
                return;
            }
            if (acceptance.IsCurrentEditor)
            {
                PersistEditorAfterSave(command.ProjectId!);
                UpdateEditorFromState();
                if (editorState.ConflictCurrent is not null)
                {
                    ShowConflict();
                }
            }

            await connection.SynchronizeAsync();
            if (currentProject?.Id == command.ProjectId
                && (!isEditing || acceptance.IsCurrentEditor))
            {
                statusText.Text = editorState.ConflictCurrent is not null
                    ? "Resolve the slip conflict before continuing."
                    : acceptance.IsCurrentEditor && editorState.IsDirty
                        ? $"{successText} Newer edits are still unsaved." : successText;
            }
        }
        catch (Exception ex) when (
            ex is IOException or InvalidOperationException or OperationCanceledException)
        {
            statusText.Text = ex.Message;
        }
        finally
        {
            pendingEditorMutation = null;

        }
    }

    private async Task ToggleInlineStyleAsync(string kind)
    {
        var sourceEditor = SelectionEditor;
        if (!CanEditInlineStyle(out var slip))
        {
            return;
        }

        var (text, start, length, styles) = PrepareInlineStyleTarget(slip);
        if (length <= 0)
        {
            var enabled = editorState.TogglePendingInlineStyle(kind);
            statusText.Text = enabled
                ? $"{InlineStyleLabel(kind)} set for new text."
                : $"{InlineStyleLabel(kind)} cleared for new text.";
            UpdateInlineFormatButtons();
            sourceEditor.Focus();
            return;
        }

        var updated = KastnInlineStyleEditing.ToggleTextStyle(
            text,
            styles,
            start,
            length,
            kind);
        await SaveInlineStylesAsync(slip, text, updated, $"{InlineStyleLabel(kind)} toggled.");
        sourceEditor.Focus();
    }

    private Task SetEditorWebLinkAsync() => SetEditorWebLinkAsync(
        (initial, allowRemove) => KastnDialogs.EditWebLinkAsync(this, initial, allowRemove));

    private async Task SetEditorWebLinkAsync(Func<string, bool, Task<KastnDialogs.LinkEditResult?>> editLink)
    {
        var sourceEditor = SelectionEditor;
        if (currentProject is null || !CanEditInlineStyle(out var slip))
        {
            return;
        }

        var context = new KastnEditorWorkflowContext(currentProject.Id, editorState);
        var text = sourceEditor.Text ?? "";
        var start = Math.Clamp(Math.Min(sourceEditor.SelectionStart, sourceEditor.SelectionEnd), 0, text.Length);
        var end = Math.Clamp(Math.Max(sourceEditor.SelectionStart, sourceEditor.SelectionEnd), 0, text.Length);
        var styles = CurrentInlineStyles(slip);
        var existing = KastnInlineStyleEditing.CoveringRangeAtSelection(
            text,
            styles,
            start,
            end - start,
            ZetlInlineStyleKinds.Link);
        var linkEdit = await editLink(
            existing?.Href ?? "https://",
            existing is not null);
        if (!CanApplyLinkEdit(context, out slip))
        {
            return;
        }
        if (linkEdit is null)
        {
            sourceEditor.Focus();
            return;
        }

        if (existing is not null)
        {
            var changed = linkEdit.Remove
                ? KastnInlineStyleEditing.RemoveRange(text, styles, existing)
                : KastnInlineStyleEditing.SetWebLink(
                    text,
                    styles,
                    existing.Start,
                    existing.Length,
                    linkEdit.Href ?? "");
            await SaveInlineStylesAsync(
                slip,
                text,
                changed,
                linkEdit.Remove ? "Link removed." : "Link updated.");
            sourceEditor.Focus();
            return;
        }

        var (preparedText, preparedStart, preparedLength, preparedStyles) = PrepareInlineSelection(sourceEditor,
            "link",
            text,
            start,
            end);
        var updated = KastnInlineStyleEditing.SetWebLink(
            preparedText,
            preparedStyles,
            preparedStart,
            preparedLength,
            linkEdit.Href ?? "");
        await SaveInlineStylesAsync(slip, preparedText, updated, "Link set.");

        sourceEditor.Focus();
    }

    private Task InsertSlipLinkAsync() => InsertSlipLinkAsync(
        title => KastnDialogs.PickLinkRangeActionAsync(this, "Slip Link", title),
        (candidates, query) => KastnDialogs.PickSlipAsync(this, candidates, query));

    private async Task InsertSlipLinkAsync(
        Func<string, Task<KastnDialogs.LinkRangeAction?>> pickAction,
        Func<IReadOnlyList<ZetlSlipSnapshot>, string, Task<ZetlSlipSnapshot?>> pickSlip)
    {
        var sourceEditor = SelectionEditor;
        if (currentProject is null || !CanEditInlineStyle(out var slip))
        {
            return;
        }

        var context = new KastnEditorWorkflowContext(currentProject.Id, editorState);
        var text = sourceEditor.Text ?? "";
        var selectionStart = Math.Clamp(
            Math.Min(sourceEditor.SelectionStart, sourceEditor.SelectionEnd), 0, text.Length);
        var selectionEnd = Math.Clamp(
            Math.Max(sourceEditor.SelectionStart, sourceEditor.SelectionEnd), 0, text.Length);
        var styles = CurrentInlineStyles(slip);
        var existing = KastnInlineStyleEditing.CoveringRangeAtSelection(
            text,
            styles,
            selectionStart,
            selectionEnd - selectionStart,
            ZetlInlineStyleKinds.WikiLink);
        if (existing is not null)
        {
            var action = await pickAction(
                $"Change or remove the link to '{existing.CachedTitle ?? "this slip"}'?");
            if (!CanApplyLinkEdit(context, out slip))
            {
                return;
            }
            if (action is null)
            {
                sourceEditor.Focus();
                return;
            }

            if (action == KastnDialogs.LinkRangeAction.Remove)
            {
                var withoutLink = KastnInlineStyleEditing.RemoveRange(text, styles, existing);
                await SaveInlineStylesAsync(slip, text, withoutLink, "Slip link removed.");
                sourceEditor.Focus();
                return;
            }
        }

        var query = selectionEnd > selectionStart ? text[selectionStart..selectionEnd] : "";
        var candidates = currentProject.Slips
            .Where(slip => slip.Id != editorState.SlipId && !IsSlipInDeleted(slip))
            .ToList();
        var target = await pickSlip(candidates, query);
        if (!CanApplyLinkEdit(context, out slip))
        {
            return;
        }
        if (target is null)
        {
            sourceEditor.Focus();
            return;
        }

        target = ProjectIndex.Slip(target.Id);
        if (target is null || target.Id == slip.Id || IsSlipInDeleted(target))
        {
            return;
        }
        var label = selectionEnd > selectionStart ? text[selectionStart..selectionEnd] : ZetlSlipLinks.TitleFor(target);
        if (existing is not null)
        {
            var changed = KastnInlineStyleEditing.SetWikiLink(
                text,
                styles,
                existing.Start,
                existing.Length,
                target.Id,
                ZetlSlipLinks.TitleFor(target));
            await SaveInlineStylesAsync(slip, text, changed, "Slip link updated.");
        }
        else
        {
            var (preparedText, preparedStart, preparedLength, preparedStyles) = PrepareInlineSelection(sourceEditor,
                label,
                text,
                selectionStart,
                selectionEnd);
            var updated = KastnInlineStyleEditing.SetWikiLink(
                preparedText,
                preparedStyles,
                preparedStart,
                preparedLength,
                target.Id,
                ZetlSlipLinks.TitleFor(target));
            await SaveInlineStylesAsync(slip, preparedText, updated, "Slip link set.");
        }

        sourceEditor.Focus();
    }

    private bool CanApplyLinkEdit(KastnEditorWorkflowContext context, out ZetlSlipSnapshot slip)
    {
        slip = null!;
        return !saving && context.IsSameDraft(currentProject?.Id, editorState)
            && CanEditInlineStyle(out slip);
    }

    private bool CanEditInlineStyle(out ZetlSlipSnapshot slip)
    {
        slip = null!;
        var selected = SelectedSlips();
        if (selected.Count != 1
            || selected[0].Type != ZetlSlipType.Text
            || ZetlBlockKinds.IsStructural(selected[0].BlockKind)
            || IsSlipInDeleted(selected[0])
            || !slipEditor.IsEnabled)
        {
            return false;
        }

        slip = selected[0];
        return true;
    }

    private bool CanReadInlineStyleState(KastnSelectionContext context, out ZetlSlipSnapshot slip)
    {
        slip = null!;
        var selected = context.Slips;
        if (selected.Count != 1
            || selected[0].Type != ZetlSlipType.Text
            || ZetlBlockKinds.IsStructural(selected[0].BlockKind)
            || context.IsDeleted(selected[0])
            || context.EditorSlipId is null)
        {
            return false;
        }

        slip = selected[0];
        return true;
    }

    private IReadOnlyList<ZetlInlineStyleRange> CurrentInlineStyles(ZetlSlipSnapshot slip) =>
        string.Equals(slip.Id, editorState.SlipId, StringComparison.Ordinal)
            ? editorState.DraftInlineStyles
            : slip.InlineStyles;

    private (string Text, int Start, int Length, IReadOnlyList<ZetlInlineStyleRange> Styles)
        PrepareInlineStyleTarget(ZetlSlipSnapshot slip)
    {
        var sourceEditor = SelectionEditor;
        var text = sourceEditor.Text ?? "";
        var (start, length) = KastnInlineStyleEditing.StyleTargetForSelection(
            text,
            sourceEditor.SelectionStart,
            sourceEditor.SelectionEnd);
        var styles = CurrentInlineStyles(slip);
        return (text, start, length, styles);
    }

    private (string Text, int Start, int Length, IReadOnlyList<ZetlInlineStyleRange> Styles)
        PrepareInlineSelection(
            KastnSlipTextEditor sourceEditor,
            string placeholder,
            string? capturedText = null,
            int? capturedStart = null,
            int? capturedEnd = null)
    {
        var text = capturedText ?? sourceEditor.Text ?? "";
        var start = capturedStart is { } savedStart
            ? Math.Clamp(savedStart, 0, text.Length)
            : Math.Clamp(Math.Min(sourceEditor.SelectionStart, sourceEditor.SelectionEnd), 0, text.Length);
        var end = capturedEnd is { } savedEnd
            ? Math.Clamp(savedEnd, start, text.Length)
            : Math.Clamp(Math.Max(sourceEditor.SelectionStart, sourceEditor.SelectionEnd), start, text.Length);
        var styles = CurrentInlineStyles(SelectedSlip!);
        if (end > start)
        {
            return (text, start, end - start, styles);
        }

        styles = KastnInlineStyleEditing.ShiftForReplacement(
            text,
            styles,
            start,
            replacedLength: 0,
            replacementLength: placeholder.Length);
        text = text[..start] + placeholder + text[start..];
        LoadEditorText(text);
        sourceEditor.SelectionStart = start;
        sourceEditor.SelectionEnd = start + placeholder.Length;
        editorState.SetDraft(text);
        return (text, start, placeholder.Length, styles);
    }

    private async Task SaveInlineStylesAsync(
        ZetlSlipSnapshot slip,
        string text,
        IReadOnlyList<ZetlInlineStyleRange> styles,
        string successText,
        string? clearWholeSlipStyle = null)
    {
        if (saving || slip.Id != editorState.SlipId || !CanEditInlineStyle(out var current) || current.Id != slip.Id)
        {
            return;
        }
        var commandText = text.Trim();
        var commandStyles = KastnInlineStyleEditing.ForTrimmedCommand(text, styles);
        editorState.SetDraft(text);
        editorState.SetInlineStyles(styles);
        UpdateEditorInlineStyles();
        UpdateInlineFormatButtons();
        UpdateSlipTypographyControls(SelectedSlips());
        FlushDraftJournal();
        await UpdateSlipPropertyAsync(
            slip,
            _ => new UpdateSlipCommand
            {
                Text = commandText,
                InlineStyles = commandStyles,
                Bold = clearWholeSlipStyle == ZetlInlineStyleKinds.Bold ? false : null,
                Italic = clearWholeSlipStyle == ZetlInlineStyleKinds.Italic ? false : null,
                Strike = clearWholeSlipStyle == ZetlInlineStyleKinds.Strike ? false : null
            },
            successText);
    }

    private static string InlineStyleLabel(string kind) => ZetlInlineStyleKinds.Normalize(kind) switch
    {
        ZetlInlineStyleKinds.Italic => "Italic",
        ZetlInlineStyleKinds.Underline => "Underline",
        ZetlInlineStyleKinds.Strike => "Strikethrough",
        ZetlInlineStyleKinds.Code => "Inline code",
        _ => "Bold"
    };


    private async Task AddSlipAsync(string? targetBucketId = null)
    {
        if (!IsOnline || currentProject is null) return;
        var context = CaptureMutationContext();
        var destinationId = targetBucketId
            ?? (SelectedBucketId is { } id && !KastnWorkbench.IsDeletedBucket(SelectedBucket) ? id : null)
            ?? currentProject.ActiveBucketId
            ?? currentProject.Buckets.FirstOrDefault(bucket => !KastnWorkbench.IsDeletedBucket(bucket))?.Id;
        using var preparation = mutations.TryPrepare(KastnMutationPreparation.AddSlip);
        if (preparation is null) return;
        if (!await SaveEditorAsync() || !IsCurrentMutation(context) || editorState.IsDirty
            || !await TrySettleSavedEditorSnapshotAsync(context.ProjectId) || !IsCurrentMutation(context)) return;
        var existingDraft = currentProject!.Slips.LastOrDefault(slip => slip.Source == "kastn"
            && string.Equals(slip.Title, UntitledSlipTitle, StringComparison.Ordinal)
            && string.IsNullOrWhiteSpace(slip.Text) && (targetBucketId is null || slip.BucketId == targetBucketId)
            && !IsSlipInDeleted(slip));
        if (existingDraft is not null)
        {
            ResetSlipFilters();
            navigation.RequestBucket(existingDraft.BucketId);
            navigation.RequestSlip(existingDraft.Id, focus: true);
            await connection.SynchronizeAsync();
            if (lifetime.IsRetired || currentProject?.Id != context.ProjectId) return;
            SetDetailPaneMode(showDetails: false);
            statusText.Text = "Finish the current untitled slip before creating another.";
            if (boardModeActive) await EditBoardSlipAsync(existingDraft);
            return;
        }
        if (destinationId is null || ProjectIndex.Bucket(destinationId) is not { } bucket || KastnWorkbench.IsDeletedBucket(bucket))
        { statusText.Text = "Create a bucket before adding a slip."; return; }
        using var busy = mutations.TryBeginWrite();
        if (busy is null) return;
        try
        {
            var response = await ExecuteMutationAsync(ZetlCommandEnvelope.Create(Guid.NewGuid().ToString("N"), ZetlCommandKind.AddSlip,
                new AddSlipCommand { BucketId = destinationId, Title = UntitledSlipTitle, Text = "", Source = "kastn" }, context.ProjectId));
            if (!IsCurrentMutation(context)) return;
            if (response.Status == ZetlResponseStatus.Success
                && response.Payload?.Deserialize<ZetlSlipSnapshot>(ZetlProtocolJson.Options) is { } created)
            {
                // Typing during creation stays in the current editor; the created
                // slip is retained in the project for later selection.
                if (editorState.IsDirty) { statusText.Text = "Slip created; newer edits remain unsaved."; return; }
                navigation.RequestBucket(created.BucketId);
                navigation.RequestSlip(created.Id, focus: true);
                ResetSlipFilters();
                await connection.SynchronizeAsync();
                if (lifetime.IsRetired || currentProject?.Id != context.ProjectId) return;
                SetDetailPaneMode(showDetails: false);
                statusText.Text = "Slip created.";
                busy.Dispose();
                if (boardModeActive) await EditBoardSlipAsync(created);
                return;
            }
            HandleSimpleResponse(response, "Slip created.");
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
        { if (IsCurrentMutation(context)) statusText.Text = ex.Message; }
    }

    // Insert a Group container — a bucket Kastn renders as a boxed group. Slips and whole
    // buckets are dragged into it through the existing tree drag-and-drop.

    // Insert a divider as its own structural note (rendered as a rule) after the selected
    // note, rather than editing a note to "become" a divider. A divider carries no text.
    private async Task InsertDividerSlipAsync()
    {
        if (!IsOnline || currentProject is null || addingSlip)
        {
            return;
        }

        var selected = SelectedSlips();
        var anchor = selected.Count == 1 && !IsSlipInDeleted(selected[0]) ? selected[0] : null;
        var bucketId = anchor?.BucketId
            ?? (SelectedBucketId is { } selectedBucketId
                && !KastnWorkbench.IsDeletedBucket(SelectedBucket) ? selectedBucketId : null)
            ?? currentProject.ActiveBucketId
            ?? currentProject.Buckets.FirstOrDefault(
                bucket => !KastnWorkbench.IsDeletedBucket(bucket))?.Id;
        if (bucketId is null)
        {
            statusText.Text = "Create a bucket before adding a divider.";
            return;
        }

        var context = CaptureMutationContext();
        using var preparation = mutations.TryPrepare(KastnMutationPreparation.AddSlip);
        if (preparation is null) return;
        try
        {
            if (!await SaveEditorAsync() || !IsCurrentMutation(context) || editorState.IsDirty
                || !await TrySettleSavedEditorSnapshotAsync(context.ProjectId) || !IsCurrentMutation(context)
                || ProjectIndex.Bucket(bucketId) is not { } bucket || KastnWorkbench.IsDeletedBucket(bucket)) return;
            using var busy = mutations.TryBeginWrite();
            if (busy is null) return;

            // The add and its follow-up reorder are one undo step.
            using var undoGesture = BeginGesture("Insert divider");
            await using var refreshBatch = connection.DeferRefresh();

            // The note that follows the anchor in document order — the reorder target so
            // the new divider lands just after the anchor (null = keep it last).
            var nextSlipId = anchor is null ? null : NextSlipInBucket(bucketId, anchor.Id);

            var response = await ExecuteMutationAsync(ZetlCommandEnvelope.Create(
                Guid.NewGuid().ToString("N"),
                ZetlCommandKind.AddSlip,
                new AddSlipCommand
                {
                    BucketId = bucketId,
                    Text = "",
                    Source = "kastn",
                    BlockKind = ZetlBlockKinds.Divider
                },
                context.ProjectId));
            if (!IsCurrentMutation(context)) return;
            if (response.Status != ZetlResponseStatus.Success)
            {
                statusText.Text = response.Error?.Message ?? $"Divider failed: {response.Status}.";
                return;
            }

            var created = response.Payload?.Deserialize<ZetlSlipSnapshot>(ZetlProtocolJson.Options);
            if (created is not null && anchor is not null)
            {
                // The divider lands at the end of the bucket; move it before the note that
                // followed the anchor (no-op when the anchor was already last).
                await ExecuteMutationAsync(ZetlCommandEnvelope.Create(
                    Guid.NewGuid().ToString("N"),
                    ZetlCommandKind.ReorderSlip,
                    new ReorderSlipCommand { BeforeSlipId = nextSlipId },
                    context.ProjectId,
                    created.Id,
                    created.Revision));
            }

            if (!IsCurrentMutation(context) || editorState.IsDirty) return;
            if (created is not null)
            {
                navigation.RequestBucket(created.BucketId);
                navigation.RequestSlip(created.Id);
            }

            await connection.SynchronizeAsync();
            if (!lifetime.IsRetired && currentProject?.Id == context.ProjectId) statusText.Text = "Divider added.";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
        { if (IsCurrentMutation(context)) statusText.Text = ex.Message; }
    }

    // The id of the note immediately after anchorId within the bucket (document order),
    // or null when the anchor is last — used as a reorder anchor for divider insertion.
    private string? NextSlipInBucket(string bucketId, string anchorId)
    {
        if (currentProject is null)
        {
            return null;
        }

        var bucketSlips = currentProject.Slips.Where(slip => slip.BucketId == bucketId).ToList();
        var index = bucketSlips.FindIndex(slip => slip.Id == anchorId);
        return index >= 0 && index + 1 < bucketSlips.Count ? bucketSlips[index + 1].Id : null;
    }

    private async Task SetBucketRenderKindAsync(ZetlBucketSnapshot bucket, string kind)
    {
        if (!IsOnline || saving || currentProject is null || editorState.ConflictCurrent is not null
            || KastnWorkbench.IsDeletedBucket(bucket))
        {
            return;
        }

        var normalized = ZetlBucketRenderKinds.Normalize(kind);
        if (!IsBucketListRenderKind(normalized))
        {
            return;
        }

        var current = ZetlViewRenderer.BucketRenderKind(bucket);
        var target = current == normalized ? ZetlBucketRenderKinds.None : normalized;
        using var busy = mutations.TryBeginWrite();
        if (busy is null) return;
        try
        {
            navigation.RequestBucket(bucket.Id);
            var response = await ExecuteMutationAsync(ZetlCommandEnvelope.Create(
                Guid.NewGuid().ToString("N"),
                ZetlCommandKind.UpdateBucket,
                new UpdateBucketCommand
                {
                    Name = bucket.Name,
                    ParentBucketId = bucket.ParentBucketId,
                    Settings = bucket.Settings,
                    RenderKind = target
                },
                currentProject.Id,
                bucket.Id,
                bucket.Revision));
            if (response.Status == ZetlResponseStatus.Success)
            {
                await connection.SynchronizeAsync();
            }

            HandleSimpleResponse(response, BucketRenderKindStatus(target));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
        { if (!lifetime.IsRetired) statusText.Text = ex.Message; }
    }

    private static string BucketRenderKindStatus(string kind) => kind switch
    {
        ZetlBucketRenderKinds.Task => "Bucket now creates checklist-style notes.",
        ZetlBucketRenderKinds.Ordered => "Bucket now creates numbered notes.",
        ZetlBucketRenderKinds.Bullet => "Bucket now creates bulleted notes.",
        _ => "Bucket note style cleared."
    };

    private void UseZetlVersion()
    {
        var projectId = currentProject?.Id;
        var slipId = editorState.SlipId;
        editorState.UseCurrent();
        recoveredDraftActive = false;
        ClearDraftJournal(projectId, slipId);
        UpdateEditorFromState();
        statusText.Text = "Using the current Zetl version.";
    }

    private async Task KeepMineAsync()
    {
        editorState.PrepareOverwrite();
        UpdateEditorFromState();
        editorState.SetDraft(localConflictText.Text ?? "");
        LoadEditorText(editorState.DraftText);
        FlushDraftJournal();
        await SaveEditorAsync();
    }

    // The comparison needs room at Kastn's smallest window: while it shows, it
    // and the editor share the remaining height (two thirds to the comparison)
    // instead of the comparison sizing to its content and sliding under the
    // status bar.
    private void SetConflictVisible(bool visible)
    {
        conflictPanel.IsVisible = visible;
        editorPanel.RowDefinitions[2].Height = visible ? new GridLength(2, GridUnitType.Star) : GridLength.Auto;
        slipEditor.MinHeight = visible ? 60 : 140;
    }

    private void ShowConflict()
    {
        SetConflictVisible(editorState.ConflictCurrent is not null);
        localConflictText.Text = editorState.DraftText;
        remoteConflictText.Text = editorState.ConflictCurrent?.Text ?? "";
        statusText.Text = "Resolve the slip conflict before continuing.";
        SetEditingEnabled();
    }

    private void FocusMainView()
    {
        viewerDocumentScroll.Focus();
    }

    // Load text into the editor as fresh context rather than as an edit: the guard
    // keeps the load out of dirty-tracking, and the box's own undo is permanently
    // disabled, so a load can never be "undone" into resurrecting another slip's
    // text under the current selection.
    private long loadedEditorSelectionVersion;

    private void LoadEditorText(string text)
    {
        editorUpdating = true;
        LoadEditorControlText(slipEditor, text);
        LoadEditorControlText(centerSlipEditor, text);
        if (loadedEditorSelectionVersion != editorState.SelectionVersion)
        {
            loadedEditorSelectionVersion = editorState.SelectionVersion;
            slipEditor.SelectionStart = slipEditor.SelectionEnd = slipEditor.CaretIndex = 0;
            centerSlipEditor.SelectionStart = centerSlipEditor.SelectionEnd = centerSlipEditor.CaretIndex = 0;
            lastSelectionEditor = null;
        }
        editorUpdating = false;
        UpdateEditorInlineStyles();
    }

    private static void LoadEditorControlText(KastnSlipTextEditor editor, string text)
    {
        var previous = editor.Text ?? "";
        if (previous == text) return;
        var start = editor.SelectionStart;
        var end = editor.SelectionEnd;
        editor.Text = text;
        // A save trims the body. Keep the same words selected when the
        // authoritative text comes back without its outer whitespace.
        if (previous.Trim() != text) return;
        var leading = previous.Length - previous.TrimStart().Length;
        editor.SelectionStart = Math.Clamp(start - leading, 0, text.Length);
        editor.SelectionEnd = Math.Clamp(end - leading, 0, text.Length);
    }

    private void UpdateEditorFromState()
    {
        var selectedSlips = SelectedSlips();
        UpdateSlipTypographyControls(selectedSlips);
        if (selectedSlips.Count > 1)
        {
            LoadEditorText("");
            slipRenderOptionUpdating = true;
            ignoreBucketRenderKindCheck.IsChecked = false;
            ignoreBucketRenderKindCheck.IsEnabled = false;
            slipRenderOptionUpdating = false;
            representationToggleButton.IsVisible = false;
            attachPictureButton.IsVisible = false;
            removePictureButton.IsVisible = false;
            SetConflictVisible(false);
            slipMetadataText.Text = $"{selectedSlips.Count} slips selected. "
                + "Choose a destination, then move or delete them together.";
            SetEditingEnabled();
            return;
        }

        LoadEditorText(SelectedSlip is { } editorSlip
            && IsUntitledKastnSlip(editorSlip)
            && !editorState.IsDirty
                ? ""
                : editorState.DraftText);
        SetConflictVisible(editorState.ConflictCurrent is not null);
        if (editorState.ConflictCurrent is { } conflict)
        {
            localConflictText.Text = editorState.DraftText;
            remoteConflictText.Text = conflict.Text;
        }

        var slip = SelectedSlip
            ?? currentProject?.Slips.FirstOrDefault(item => item.Id == editorState.SlipId);
        slipMetadataText.Text = slip is null
            ? "Select a slip to read or edit it."
            : ZetlBlockKinds.IsStructural(slip.BlockKind)
                ? "Structural element — a divider Kastn renders and Zetl ignores. It has no text to edit; use Delete to remove it."
                : SlipMetadata(slip);
        slipRenderOptionUpdating = true;
        ignoreBucketRenderKindCheck.IsChecked = slip?.IgnoreBucketRenderKind == true;
        slipRenderOptionUpdating = false;
        representationToggleButton.IsVisible = slip is not null
            && IsDualRepresentationSlip(slip)
            && !IsSlipInDeleted(slip);
        representationToggleButton.Header = slip?.Type == ZetlSlipType.Picture
            ? "Show as text"
            : "Show as picture";
        var canHavePicture = slip is not null
            && !IsSlipInDeleted(slip)
            && !ZetlBlockKinds.IsStructural(slip.BlockKind);
        attachPictureButton.IsVisible = canHavePicture;
        attachPictureButton.Header = slip?.Picture is null ? "Add picture…" : "Replace picture…";
        // Removing must leave the slip standing on text or a title.
        removePictureButton.IsVisible = canHavePicture
            && slip?.Picture is not null
            && (!string.IsNullOrWhiteSpace(slip.Text) || !string.IsNullOrWhiteSpace(slip.Title));
        SetEditingEnabled();
    }

    private void SetEditingEnabled()
    {
        var context = CaptureSelectionContext();
        var enabled = KastnCommandAvailability.Compute(
            context, online: IsOnline, busy: savingVisual,
            hasConflict: editorState.ConflictCurrent is not null, addingSlip: addingSlip);
        slipEditor.IsEnabled = enabled.EditorEnabled;
        centerSlipEditor.IsEnabled = enabled.EditorEnabled;
        editInMainViewMenuItem.IsEnabled = enabled.EditorEnabled && !boardModeActive;
        // Bold/italic/strike are whole-slip properties, so they batch like the
        // list buttons; bold on a bucket title toggles the heading's bold.
        boldButton.IsEnabled = enabled.FormatSelectionEnabled || enabled.FormatBucketEnabled;
        fontFamilyBox.IsEnabled = enabled.FormatSelectionEnabled;
        fontSizeBox.IsEnabled = enabled.FormatSelectionEnabled;
        textColorBox.IsEnabled = enabled.FormatSelectionEnabled;
        italicButton.IsEnabled = enabled.FormatSelectionEnabled;
        strikeButton.IsEnabled = enabled.FormatSelectionEnabled;
        codeButton.IsEnabled = enabled.EditorEnabled;
        linkButton.IsEnabled = enabled.EditorEnabled;
        wikiLinkButton.IsEnabled = enabled.EditorEnabled;
        headingButton.IsEnabled = enabled.FormatSelectionEnabled;
        quoteButton.IsEnabled = enabled.FormatSelectionEnabled;
        codeBlockButton.IsEnabled = enabled.FormatSelectionEnabled;
        // The divider insert lives in the tree-side insert bar and creates a new
        // structural note, so it follows the new-slip rule rather than needing a note
        // in the editor.
        insertDividerButton.IsEnabled = enabled.CreateSlipEnabled && !showingDeleted;
        // A group is a bucket, so it follows the add-bucket rule.
        insertGroupButton.IsEnabled = IsOnline && currentProject is not null && !showingDeleted;
        bulletListButton.IsEnabled = enabled.FormatSelectionEnabled || enabled.FormatBucketEnabled;
        numberListButton.IsEnabled = enabled.FormatSelectionEnabled || enabled.FormatBucketEnabled;
        taskListButton.IsEnabled = enabled.FormatSelectionEnabled || enabled.FormatBucketEnabled;
        ignoreBucketRenderKindCheck.IsEnabled = enabled.SlipPropertiesEnabled;
        representationToggleButton.IsEnabled = ignoreBucketRenderKindCheck.IsEnabled;
        attachPictureButton.IsEnabled = ignoreBucketRenderKindCheck.IsEnabled;
        removePictureButton.IsEnabled = ignoreBucketRenderKindCheck.IsEnabled;
        saveSlipButton.IsEnabled = enabled.EditorEnabled;
        saveSlipMenuItem.IsEnabled = saveSlipButton.IsEnabled;
        deleteSlipButton.IsEnabled = enabled.MoveOrDeleteEnabled;
        deleteSlipMenuItem.IsEnabled = deleteSlipButton.IsEnabled;
        restoreSlipButton.IsEnabled = enabled.RestoreSlipEnabled && moveBuckets.Count > 0;
        moveSlipButton.IsEnabled = enabled.MoveOrDeleteEnabled && moveBuckets.Count > 0;
        moveBucketBox.IsEnabled = moveSlipButton.IsEnabled || restoreSlipButton.IsEnabled;
        // The Deleted view is for browsing/restoring; bucket and slip creation are
        // hidden there.
        addBucketButton.IsEnabled = IsOnline && currentProject is not null && !showingDeleted;
        closeProjectButton.IsEnabled = currentProject is not null;
        saveAsTemplateMenuItem.IsEnabled = currentProject is not null;
        newSlipButton.IsEnabled = enabled.CreateSlipEnabled && !showingDeleted;
        newSlipMenuItem.IsEnabled = newSlipButton.IsEnabled;
        UpdateAlignButtons(context, enabled.AlignEnabled);
        UpdateListButtons(context);
        UpdateInlineFormatButtons(context);
    }

    // The selection -> editor/batch logic, shared by fresh selections and refreshes.
    // Branches on the one explicit selection value.
    private void UpdateTreeSelectionUi()
    {
        // Accepted tree navigation opens the editor. Hide metadata before the
        // viewer refresh so it does not construct fields for the destination.
        SetDetailPaneMode(showDetails: false);
        if (CurrentSelection() is KastnSelection.Slips { SlipIds: [var onlySlipId] })
        {
            // Exactly one slip: bind the editor to it.
            navigation.RequestSlip(onlySlipId);
            RefreshBucketEditor();
            RefreshSlipView(force: true);
        }
        else
        {
            // A batch of slips, a bucket title, or nothing: the batch count comes from
            // SelectedSlips; clear the single-slip editor either way.
            navigation.ClearSlipRequest();
            RefreshBucketEditor();
            RefreshSlipView(force: true);
            RenderSlipInspector(null);
            editorState.Select(null);
            UpdateEditorFromState();
            RefreshCenterEditor();
        }
    }

    // The center View is persistent; this toggle changes only the right Detail pane.
    private void SetDetailPaneMode(bool showDetails, bool refreshInspector = true)
    {
        detailShowingMetadata = showDetails;
        if (refreshInspector) RefreshSlipInspector();
        editorPanel.IsVisible = !showDetails;
        inspectorPanel.IsVisible = showDetails;
        var hasProject = currentProject is not null;
        detailEditorButton.IsEnabled = hasProject && showDetails;
        detailDetailsButton.IsEnabled = hasProject && !showDetails;
        SetEditingEnabled();
    }

    private IReadOnlyList<ZetlSlipSnapshot> CurrentFilteredSlips()
    {
        return currentProject is null
            ? []
            : KastnWorkbench.FilterSlips(
                ProjectIndex,
                SelectedBucketId,
                (sourceFilterBox.SelectedItem as FilterItem)?.Value,
                (sessionFilterBox.SelectedItem as FilterItem)?.Value,
                (dateFilterBox.SelectedItem as DateFilterItem)?.Value ?? KastnDateFilter.All,
                searchBox.Text,
                DateTimeOffset.Now,
                (typeFilterBox.SelectedItem as TypeFilterItem)?.Value);
    }

    // The center View is the constant whole-project document: it never scopes to the
    // tree's selected bucket (selecting a bucket only moves the highlight). Source /
    // session / date / type / search still narrow the rendered set, and the protected Deleted
    // bucket is kept out of the document. Excluded-from-views slips are dropped later,
    // by the renderer's BuildGroups, so they still resolve in the slip inspector.
    private IReadOnlyList<ZetlSlipSnapshot> CurrentViewSlips()
    {
        if (currentProject is null)
        {
            return [];
        }

        return KastnWorkbench.FilterSlips(
                ProjectIndex,
                null,
                (sourceFilterBox.SelectedItem as FilterItem)?.Value,
                (sessionFilterBox.SelectedItem as FilterItem)?.Value,
                (dateFilterBox.SelectedItem as DateFilterItem)?.Value ?? KastnDateFilter.All,
                searchBox.Text,
                DateTimeOffset.Now,
                (typeFilterBox.SelectedItem as TypeFilterItem)?.Value)
            .Where(slip => !IsSlipInDeleted(slip))
            .ToList();
    }

    private bool IsSlipInDeleted(ZetlSlipSnapshot? slip)
    {
        if (currentProject is null || slip is null)
        {
            return false;
        }

        return KastnWorkbench.IsDeletedBucket(ProjectIndex.Bucket(slip.BucketId));
    }

    private string SlipMetadata(ZetlSlipSnapshot slip)
    {
        var metadata = $"{slip.Source} | {ShortSession(slip.SessionId)} | "
            + $"{slip.CapturedAtUtc.LocalDateTime:F} | revision {editorState.Revision}";
        if (slip.CaptureOrigin is { } captureOrigin)
        {
            var application = string.IsNullOrWhiteSpace(captureOrigin.ApplicationName)
                ? captureOrigin.ProcessName
                : captureOrigin.ApplicationName;
            var location = string.IsNullOrWhiteSpace(captureOrigin.WindowTitle)
                ? application
                : $"{application} — {captureOrigin.WindowTitle}";
            if (!string.IsNullOrWhiteSpace(location))
            {
                metadata += $" | Captured in {location}";
            }
        }

        if (!IsSlipInDeleted(slip))
        {
            return metadata;
        }

        var origin = currentProject?.Buckets.FirstOrDefault(
            bucket => bucket.Id == slip.DeletedFromBucketId)?.Name ?? "Unknown bucket";
        var deletedAt = slip.DeletedAtUtc is null
            ? "unknown time"
            : slip.DeletedAtUtc.Value.LocalDateTime.ToString("g");
        return $"{metadata} | Deleted from {origin} at {deletedAt}";
    }

    private void RefreshParentBucketHint(ZetlBucketSnapshot? selected)
    {
        if (selected is null || currentProject is null)
        {
            parentBucketHintText.Text = "Choose a bucket to edit its placement.";
            return;
        }

        if (KastnWorkbench.IsDeletedBucket(selected))
        {
            parentBucketHintText.Text = "Deleted is protected and always top level.";
            return;
        }

        if (selected.ParentBucketId is null)
        {
            parentBucketHintText.Text = "Current parent: top level";
            return;
        }

        var parent = currentProject.Buckets.FirstOrDefault(
            bucket => bucket.Id == selected.ParentBucketId);
        parentBucketHintText.Text = parent is null
            ? "Current parent: missing"
            : $"Current parent: {ProjectIndex.BucketPathLabel(parent)}";
    }

    private static string BatchStatus(params string?[] parts)
    {
        var message = string.Join("; ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
        return message.Length == 0 ? "No slips changed." : $"{message}.";
    }

    private static string Plural(int count)
    {
        return count == 1 ? "" : "s";
    }

    private static string ShortSession(string? session)
    {
        if (string.IsNullOrWhiteSpace(session))
        {
            return "No session";
        }

        return session.Length <= 12 ? session : session[..12];
    }

    private bool IsUntitledKastnSlip(ZetlSlipSnapshot slip)
    {
        var title = UntitledSlipTitle;
        return string.Equals(slip.Source, "kastn", StringComparison.Ordinal)
            && string.Equals(slip.Title.Trim(), title, StringComparison.Ordinal)
            && string.IsNullOrWhiteSpace(slip.Text);
    }
}
