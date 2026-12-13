namespace ZETL;

internal sealed record ZetlBoardPosition(string ProjectId, string? BucketId, string? SlipId);

// Session-only, per lane. Actual capture notifications and deliberate Board
// selections define recency; edits, archive writes and wall-clock changes do not.
internal sealed class ZetlBoardNavigation
{
    private readonly Dictionary<string, ZetlBoardPosition> viewed = [];
    private ZetlBoardPosition? lastViewed;
    private string? activeProjectAtView;
    public ZetlBoardPosition? PendingCapture { get; set; }
    public ZetlBoardPosition? Viewed(string projectId) => viewed.GetValueOrDefault(projectId);

    public string? OpeningProject(string? activeProjectId) =>
        lastViewed is not null && activeProjectId == activeProjectAtView ? lastViewed.ProjectId : activeProjectId;

    public void Remember(ZetlBoardPosition position, string? activeProjectId, bool intentional)
    {
        viewed[position.ProjectId] = position;
        if (intentional)
        {
            lastViewed = position;
            activeProjectAtView = activeProjectId;
            PendingCapture = null;
        }
    }
}
