using ZETL.Contracts;

namespace ZETL;

internal static class ZetlGroupOrder
{
    public static bool IsPlaced(ZetlBucketSnapshot bucket) =>
        bucket.RenderKind == ZetlBucketRenderKinds.Group && bucket.GroupPlacement is not null;

    // Use all direct slips for position, even when a view hides the anchor.
    // A missing anchor falls back to the end. Sibling order breaks ties.
    public static IEnumerable<(ZetlSlipSnapshot? Slip, ZetlBucketSnapshot? Group)> Interleave(
        IEnumerable<ZetlSlipSnapshot> orderedSlips, IEnumerable<ZetlBucketSnapshot> groups)
    {
        var slips = orderedSlips.ToArray();
        var ids = slips.Select(slip => slip.Id).ToHashSet(StringComparer.Ordinal);
        var placements = groups.ToLookup(group =>
            group.GroupPlacement?.BeforeSlipId is { } id && ids.Contains(id) ? id : "", StringComparer.Ordinal);
        foreach (var slip in slips)
        {
            foreach (var group in placements[slip.Id]) yield return (null, group);
            yield return (slip, null);
        }
        foreach (var group in placements[""]) yield return (null, group);
    }
}
