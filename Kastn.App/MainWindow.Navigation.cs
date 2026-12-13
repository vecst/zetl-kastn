using Avalonia.Controls;
using Avalonia.Input;

namespace KASTN;

internal partial class MainWindow
{
    private (string Project, string Slip)? readerSelectionAnchor;
    private long treeSelectionRequest;

    private async Task<bool> SelectBucketFromReaderAsync(string bucketId)
    {
        if (treeProjection.Find(bucketId) is not { Kind: KastnTreeNodeKind.Bucket } node
            || node.IsDeletedBucket) return false;
        if (CurrentSelection() is KastnSelection.BucketTitle title && title.BucketId == bucketId) return true;

        readerSelectionAnchor = null;
        return await AcceptTreeSelectionAsync([bucketId], new KastnSelection.BucketTitle(bucketId));
    }

    private async Task SelectFromReaderAsync(string slipId, KeyModifiers modifiers)
    {
        if (currentProject is not { } project || treeProjection.Find(slipId) is null) return;
        var old = CurrentSelection() is KastnSelection.Slips slips ? slips.SlipIds : [];
        var toggle = modifiers.HasFlag(KeyModifiers.Control);
        var extend = modifiers.HasFlag(KeyModifiers.Shift);
        var order = readerPresenter.SlipOrder;
        var anchor = readerSelectionAnchor is { } last && last.Project == project.Id
            ? last.Slip : old.FirstOrDefault();
        var range = extend ? ReaderSelectionRange(order, anchor, slipId) : [slipId];
        var next = extend
            ? toggle ? old.Concat(range).Distinct(StringComparer.Ordinal).ToArray() : range
            : toggle ? old.Contains(slipId) ? old.Where(id => id != slipId).ToArray() : [.. old, slipId] : range;
        if (!extend && !toggle && old is [var only] && only == slipId)
        {
            readerSelectionAnchor = (project.Id, slipId);
            return;
        }

        KastnSelection selection = next.Length == 0 ? new KastnSelection.None() : new KastnSelection.Slips(next);
        if (await AcceptTreeSelectionAsync(next, selection) && currentProject?.Id == project.Id && !extend)
            readerSelectionAnchor = (project.Id, slipId);
    }

    private static string[] ReaderSelectionRange(IReadOnlyList<string> order, string? anchor, string clicked)
    {
        var start = -1;
        var end = -1;
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i] == anchor) start = i;
            if (order[i] == clicked) end = i;
            if (start >= 0 && end >= 0)
                return order.Skip(Math.Min(start, end)).Take(Math.Abs(end - start) + 1).ToArray();
        }
        return [clicked];
    }

    private KastnNavigationSession CurrentNavigationSession() => new(currentProject?.Id,
        editHistory.Generation, connection?.NavigationVersion ?? 0,
        connection?.Current.ServerInstanceId, lifetime.IsRetired || lifetime.AllowClose);
    private KastnNavigationCoordinator CreateNavigationCoordinator() => new(editorState,
        CurrentNavigationSession, SaveEditorAsync, id => connection.NavigateToProjectAsync(id));

    private async void OnTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (projectTree.IsReconciling || refreshing || SelectedTreeNode is not { } node) return;
        readerSelectionAnchor = null;
        var ids = projectTree.SelectedItems?.OfType<KastnTreeNode>().Select(item => item.Id).ToArray() ?? [node.Id];
        await AcceptTreeSelectionAsync(ids, CurrentSelection());
    }

    private async Task<bool> AcceptTreeSelectionAsync(IReadOnlyList<string> ids, KastnSelection selection)
    {
        var request = ++treeSelectionRequest;
        var session = CurrentNavigationSession();
        await readerPresenter.FinishHeadingEditAsync((selection as KastnSelection.BucketTitle)?.BucketId);
        if (treeSelectionRequest != request || CurrentNavigationSession() != session) return false;
        var result = await navigation.SelectTreeAsync(ids, selection);
        if (result is null || treeSelectionRequest != request) return false;
        var wasRefreshing = refreshing;
        refreshing = true;
        try { ApplyTreeNodeSelection(result.Ids); }
        finally { refreshing = wasRefreshing; }
        if (result.Accepted) UpdateTreeSelectionUi();
        else
        {
            RefreshBucketEditor();
            RefreshViewer();
            RefreshDestinationBuckets();
        }
        return result.Accepted;
    }

    private void ReselectSlipNode(string slipId) => SelectSlipNode(slipId, force: true);

    private void SelectSlipNode(string slipId, bool force = false)
    {
        if (lifetime.IsRetired || treeProjection.Find(slipId) is not { } node) return;
        if (!force && ReferenceEquals(projectTree.SelectedItem, node)) return;
        // Mutation completions may need to rebind a node already restored by a
        // snapshot. Ordinary reader/board links retain an unchanged selection.
        if (force) projectTree.SelectedItem = null;
        projectTree.SelectedItem = node;
    }

    private Action<string> CaptureSlipSelectionAction()
    {
        var projectId = currentProject?.Id;
        var generation = editHistory.Generation;
        return slipId =>
        {
            if (projectId is null || currentProject?.Id != projectId || generation != editHistory.Generation) return;
            SelectSlipNode(slipId);
        };
    }

}
