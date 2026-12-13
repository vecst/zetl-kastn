using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ZETL;
using ZETL.Contracts;

namespace KASTN;

internal partial class MainWindow
{
    private readonly KastnSlipTextEditor centerSlipEditor = new()
    {
        Classes = { "slip-text-editor" },
        MinHeight = 32,
        MaxHeight = 420
    };
    private (string ProjectId, string SlipId)? centerEdit;
    private KastnSlipTextEditor? lastSelectionEditor;

    private void WireSlipEditor(KastnSlipTextEditor editor)
    {
        editor.TextChanging += (_, _) => OnEditorTextChanged(editor);
        editor.LostFocus += (_, _) => QueueFocusAutosave();
        editor.AddHandler(InputElement.KeyDownEvent, OnSlipEditorPreviewKeyDown, RoutingStrategies.Tunnel);
        editor.KeyUp += OnSlipEditorKeyUp;
        editor.PointerReleased += OnSlipEditorPointerReleased;
        editor.PropertyChanged += (_, change) =>
        {
            if (editorUpdating || !editor.IsFocused
                || change.Property != TextBox.SelectionStartProperty && change.Property != TextBox.SelectionEndProperty)
                return;
            lastSelectionEditor = editor;
            UpdateInlineFormatButtons();
            UpdateSlipTypographyControls(SelectedSlips());
        };
    }

    private async Task OpenCenterEditorAsync(string slipId)
    {
        if (currentProject is not { } project || boardModeActive || !IsOnline || showingDeleted
            || ProjectIndex.Slip(slipId) is not { Type: ZetlSlipType.Text } slip
            || ZetlBlockKinds.IsStructural(slip.BlockKind) || !readerPresenter.Blocks.ContainsKey(slipId))
            return;

        if ((SelectedSlip?.Id != slipId || editorState.SlipId != slipId)
            && !await AcceptTreeSelectionAsync([slipId], new KastnSelection.Slips([slipId])))
            return;
        if (currentProject?.Id != project.Id || editorState.SlipId != slipId || !slipEditor.IsEnabled)
            return;

        centerEdit = (project.Id, slipId);
        RefreshCenterEditor();
        centerSlipEditor.Focus();
    }

    private void RefreshCenterEditor(bool restoreFocus = false)
    {
        if (centerEdit is { } target && target.ProjectId == currentProject?.Id && target.SlipId == editorState.SlipId
            && SelectedSlip?.Id == target.SlipId && !boardModeActive
            && readerPresenter.ShowInlineEditor(target.SlipId, centerSlipEditor))
        {
            if (restoreFocus) centerSlipEditor.Focus();
            return;
        }

        centerEdit = null;
        readerPresenter.RemoveInlineEditor();
        if (lastSelectionEditor == centerSlipEditor) lastSelectionEditor = null;
    }

    private async Task FinishCenterEditAsync()
    {
        var target = centerEdit;
        if (target is null || !await SaveEditorAsync() || centerEdit != target) return;
        centerEdit = null;
        RefreshCenterEditor();
        FocusMainView();
        UpdateInlineFormatButtons();
    }

    private KastnSlipTextEditor SelectionEditor =>
        lastSelectionEditor == centerSlipEditor && centerEdit is not null && !boardModeActive
            ? centerSlipEditor : slipEditor;

    private void UpdateEditorInlineStyles()
    {
        slipEditor.SetInlineStyles(editorState.DraftInlineStyles);
        centerSlipEditor.SetInlineStyles(editorState.DraftInlineStyles);
    }

    private async Task ToggleSelectedTextAsync(string kind)
    {
        var editor = SelectionEditor;
        var text = editor.Text ?? "";
        var start = Math.Min(editor.SelectionStart, editor.SelectionEnd);
        var length = Math.Abs(editor.SelectionEnd - editor.SelectionStart);
        if (length == 0)
        {
            if (kind != ZetlInlineStyleKinds.Underline) await ToggleSlipStyleAsync(kind);
            return;
        }
        if (!CanEditInlineStyle(out var slip) || slip.Id != editorState.SlipId) return;

        var styles = CurrentInlineStyles(slip);
        var clearWholeSlipStyle = kind != ZetlInlineStyleKinds.Underline && SlipStyleFlag(slip, kind);
        if (clearWholeSlipStyle)
        {
            styles = styles.Append(new ZetlInlineStyleRange { Start = 0, Length = text.Length, Kind = kind }).ToArray();
        }
        var updated = KastnInlineStyleEditing.ToggleTextStyle(text, styles, start, length, kind);
        await SaveInlineStylesAsync(slip, text, updated, $"{InlineStyleLabel(kind)} toggled.",
            clearWholeSlipStyle ? kind : null);
    }

    private async Task<bool> ApplySelectedTypographyAsync(string kind, string? value, string status)
    {
        var editor = SelectionEditor;
        var start = Math.Min(editor.SelectionStart, editor.SelectionEnd);
        var length = Math.Abs(editor.SelectionEnd - editor.SelectionStart);
        if (length == 0 || !CanEditInlineStyle(out var slip) || slip.Id != editorState.SlipId) return false;
        var text = editor.Text ?? "";
        var updated = KastnInlineStyleEditing.SetTypography(text, CurrentInlineStyles(slip), start, length, kind, value);
        await SaveInlineStylesAsync(slip, text, updated, status);
        return true;
    }

    private static string? SelectedTypographyValue(IReadOnlyList<ZetlInlineStyleRange> styles, int start,
        int end, string kind, string inherited)
    {
        var matching = styles.Where(style => style.Kind == kind && style.Start < end && style.Start + style.Length > start);
        string? value = null;
        var covered = start;
        foreach (var range in matching)
        {
            if (range.Start > covered && range.Value != inherited) return null;
            if (value is not null && value != range.Value) return null;
            value = range.Value;
            covered = Math.Max(covered, range.Start + range.Length);
        }
        return covered >= end || value is null || value == inherited ? value ?? inherited : null;
    }
}
