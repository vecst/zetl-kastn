namespace ZETL;

// What Compose produces from the slips the user picked: formatted text and
// HTML (with or without the project and bucket headings), unformatted text,
// and TSV rows. Pure: slips in, text out.
internal static class ZetlComposeOutput
{
    public static string PlainText(ZetlProject project, IEnumerable<SlipDisplayItem> selectedNotes) =>
        ZetlTreeText.Formatted(project.Name, selectedNotes.GroupBy(item => item.Bucket)
            .Select(group => (group.Key.Name, ZetlTreeText.BucketDepth(group.Key, project.Buckets),
                group.Where(item => !item.Slip.IsImage).Select(item => item.Slip.Text))));

    // headings=false leaves out the project title and bucket headings, for
    // pasting slips into something that already has its own.
    public static string Html(
        ZetlProject project,
        IEnumerable<SlipDisplayItem> selectedNotes,
        bool headings = true)
    {
        var selected = selectedNotes
            .Where(item => !item.Slip.IsImage)
            .Select(item => ZetlProjectSnapshotMapper.ToSnapshot(item.Bucket, item.Slip))
            .ToList();
        var context = ZetlProjectSnapshotMapper.ToMetadataSnapshot(project) with
        {
            Buckets = project.Buckets.Select(ZetlProjectSnapshotMapper.ToSnapshot).ToList(),
            Slips = selected
        };
        // Only wiki links need unselected slips, and only their identities. Build
        // the whole-project id set once, on demand, without copying their content.
        HashSet<string>? slipIds = null;
        bool IsResolved(string id) => (slipIds ??= project.Buckets.SelectMany(bucket => bucket.Slips)
            .Select(slip => slip.Id).ToHashSet(StringComparer.Ordinal)).Contains(id);
        return ZetlViewRenderer.RenderHtmlBody(
            context,
            selected,
            new ZetlViewDocument
            {
                Id = "compile-formatted-html",
                Name = "Formatted",
                Kind = ZetlViewKinds.Html,
                ShowTitle = headings
            },
            headings: headings,
            isResolvedSlip: IsResolved,
            printableTaskBoxes: true);
    }

    public static string Unformatted(IEnumerable<SlipDisplayItem> selectedNotes)
    {
        return string.Join(
            Environment.NewLine,
            selectedNotes
                .Select(item => item.Slip.Text.Trim())
                .Where(text => text.Length > 0));
    }

    public static string Tsv(IEnumerable<SlipDisplayItem> selectedNotes, int rowLength) =>
        string.Join(Environment.NewLine, TsvLines(selectedNotes, rowLength));

    // The rows of a TSV compose, for the text and the HTML table alike.
    public static List<string> TsvLines(IEnumerable<SlipDisplayItem> selectedNotes, int rowLength) =>
        ZetlTsv.Table(selectedNotes
            .GroupBy(item => item.Bucket)
            .Select(group => (
                ZetlTsv.HeaderCells(group.Key.Settings.DefaultStartingText),
                group.Select(item => item.Slip.Text),
                rowLength)));

    public static int TsvRowLength(ZetlBucket bucket)
    {
        var headerLength = ZetlTsv.HeaderCells(bucket.Settings.DefaultStartingText).Count;
        return headerLength > 0 ? headerLength : Math.Max(1, bucket.Settings.DefaultTsvRowLength);
    }
}
