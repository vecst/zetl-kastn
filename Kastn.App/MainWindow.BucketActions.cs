using System.Text.Json;
using ZETL;
using ZETL.Contracts;

namespace KASTN;

internal partial class MainWindow
{
    private Task AddBucketAsync() => AddBucketAsync(() => KastnDialogs.PromptAsync(this, "New Bucket", "Bucket name"));
    private Task AddBucketAsync(Func<Task<string?>> prompt) => CreateBucketAsync(group: false, prompt);
    private Task InsertGroupBucketAsync() => InsertGroupBucketAsync(() => KastnDialogs.PromptAsync(this, "New Group", "Group name", "Group"));

    private async Task InsertGroupBucketAsync(Func<Task<string?>> prompt)
    {
        if (!IsOnline || currentProject is not { } project || showingDeleted) return;
        if (CurrentSelection() is not KastnSelection.Slips { SlipIds.Count: > 0 } selection)
        {
            await CreateBucketAsync(group: true, prompt);
            return;
        }
        var selected = ProjectIndex.SlipsInDocumentOrder(selection.SlipIds);
        if (selected.FirstOrDefault() is not { } first || selected.Count != selection.SlipIds.Count
            || selected.Any(slip => slip.BucketId != first.BucketId)
            || ProjectIndex.Bucket(first.BucketId) is not { } parent || KastnWorkbench.IsDeletedBucket(parent))
        {
            statusText.Text = "Select slips from one bucket to group them.";
            return;
        }

        var session = CaptureNativeAction(trackEditor: false);
        if (!await SaveEditorAsync() || !session() || editorState.IsDirty) return;
        var current = CaptureNativeAction();
        var ids = selected.Select(slip => slip.Id).ToArray();
        var selectedIds = ids.ToHashSet(StringComparer.Ordinal);
        bool CanSend() => current() && CurrentBucketTarget(parent) && NativeProject is { } latest
            && latest.Slips.Count(slip => slip.BucketId == parent.Id && selectedIds.Contains(slip.Id)) == ids.Length;
        var name = (await prompt())?.Trim();
        if (string.IsNullOrEmpty(name) || !CanSend()) return;

        await RunNativeCommandAsync(ZetlCommandEnvelope.Create(Guid.NewGuid().ToString("N"), ZetlCommandKind.AddBucket,
            new AddBucketCommand { Name = name, ParentBucketId = parent.Id, RenderKind = ZetlBucketRenderKinds.Group,
                GroupSlipIds = ids }, project.Id), $"Grouped {ids.Length} {(ids.Length == 1 ? "slip" : "slips")} in '{name}'.",
            CanSend, response => navigation.RequestBucket(response.Payload?.Deserialize<ZetlBucketSnapshot>(ZetlProtocolJson.Options)?.Id));
    }

    private async Task CreateBucketAsync(bool group, Func<Task<string?>> prompt)
    {
        if (!IsOnline || currentProject is null || showingDeleted) return;
        var projectId = currentProject.Id;
        var parent = SelectedBucket is { } bucket && !KastnWorkbench.IsDeletedBucket(bucket) ? bucket : null;
        var current = CaptureNativeAction();
        bool CanSend() => current() && (parent is null || CurrentBucketTarget(parent));
        var name = await prompt();
        if (string.IsNullOrWhiteSpace(name) || !CanSend()) return;
        await RunNativeCommandAsync(ZetlCommandEnvelope.Create(Guid.NewGuid().ToString("N"), ZetlCommandKind.AddBucket,
            new AddBucketCommand { Name = name.Trim(), ParentBucketId = parent?.Id, RenderKind = group ? ZetlBucketRenderKinds.Group : "" },
            projectId), group ? $"Group '{name.Trim()}' added — drag slips or buckets into it." : $"Bucket '{name.Trim()}' created.", CanSend,
            response => navigation.RequestBucket(response.Payload?.Deserialize<ZetlBucketSnapshot>(ZetlProtocolJson.Options)?.Id));
    }

    private async Task SaveBucketAsync()
    {
        if (!IsOnline || currentProject is null || SelectedBucket is not { } bucket || KastnWorkbench.IsDeletedBucket(bucket)) return;
        var name = bucketNameBox.Text?.Trim() ?? "";
        if (name.Length == 0) { statusText.Text = "A bucket name is required."; return; }
        var current = CaptureNativeAction();
        await RunNativeCommandAsync(ZetlCommandEnvelope.Create(Guid.NewGuid().ToString("N"), ZetlCommandKind.UpdateBucket,
            new UpdateBucketCommand { Name = name, ParentBucketId = (parentBucketBox.SelectedItem as KastnBucketItem)?.Id,
                Settings = bucket.Settings, RenderKind = (bucketRenderKindBox.SelectedItem as KastnRenderKindItem)?.Value ?? "" },
            currentProject.Id, bucket.Id, bucket.Revision), "Bucket saved.", () => current() && CurrentBucketTarget(bucket));
    }

    private bool CanRenameReaderBucket(ZetlBucketSnapshot bucket) =>
        IsOnline && !boardModeActive && projectView.IsVisible && !showingDeleted
        && !KastnWorkbench.IsDeletedBucket(bucket) && CurrentBucketTarget(bucket);

    private async Task<bool> RenameReaderBucketAsync(string projectId, ZetlBucketSnapshot bucket, string text)
    {
        var session = CaptureNativeAction(trackEditor: false);
        bool CanSend() => session() && currentProject?.Id == projectId && CanRenameReaderBucket(bucket);
        var name = text.Trim();
        if (name == bucket.Name) return true;
        if (name.Length == 0)
        {
            statusText.Text = "A bucket name is required.";
            return false;
        }
        if (!CanSend() || !await SaveEditorAsync() || !CanSend() || editorState.IsDirty)
        {
            if (session() && !CurrentBucketTarget(bucket))
                statusText.Text = "The bucket changed while you were editing. Reopen the heading to try again.";
            return false;
        }
        var response = await RunNativeCommandAsync(ZetlCommandEnvelope.Create(Guid.NewGuid().ToString("N"), ZetlCommandKind.UpdateBucket,
            new UpdateBucketCommand { Name = name, ParentBucketId = bucket.ParentBucketId,
                Settings = bucket.Settings, RenderKind = bucket.RenderKind }, projectId, bucket.Id, bucket.Revision),
            "Bucket renamed.", CanSend);
        if (response is null && session())
            statusText.Text = "The bucket name could not be saved. Reopen the heading to try again.";
        return response?.Status == ZetlResponseStatus.Success;
    }

    private Task DeleteBucketAsync() => DeleteBucketAsync(bucket => KastnDialogs.ConfirmAsync(this,
        $"Delete '{bucket.Name}' and all of its child buckets and slips?", "Delete Bucket"));

    private async Task DeleteBucketAsync(Func<ZetlBucketSnapshot, Task<bool>> confirm)
    {
        if (!IsOnline || currentProject is null || SelectedBucket is not { } bucket || KastnWorkbench.IsDeletedBucket(bucket)) return;
        var projectId = currentProject.Id;
        var session = CaptureNativeAction(trackEditor: false);
        if (!await SaveEditorAsync() || !session() || editorState.IsDirty || !CurrentBucketTarget(bucket)) return;
        var current = CaptureNativeAction();
        bool CanSend() => current() && CurrentBucketTarget(bucket);
        if (!await confirm(bucket) || !CanSend()) return;
        await RunNativeCommandAsync(ZetlCommandEnvelope.Create(Guid.NewGuid().ToString("N"), ZetlCommandKind.DeleteBucket,
            new DeleteBucketCommand(), projectId, bucket.Id, bucket.Revision), "Bucket deleted.", CanSend);
    }
}
