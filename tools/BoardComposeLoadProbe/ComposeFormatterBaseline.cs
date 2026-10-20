namespace ZETL.Tools;

// Frozen pre-optimization assembly/projection for differential checks and paired
// allocation measurements. The HTML renderer itself remains the shared renderer.
internal static class ComposeFormatterBaseline
{
    public static string IndentedText(string text, int depth)
    {
        var prefix = new string('\t', Math.Max(0, depth));
        return string.Join(Environment.NewLine,
            text.ReplaceLineEndings("\n").Split('\n').Select(line => $"{prefix}{line.TrimEnd()}"));
    }

    public static string PlainText(ZetlProject project, IEnumerable<SlipDisplayItem> selected)
    {
        var parts = new List<string> { project.Name.Trim(), "" };
        foreach (var group in selected.GroupBy(item => item.Bucket))
        {
            var depth = ZetlTreeText.BucketDepth(group.Key, project.Buckets);
            parts.Add(ZetlTreeText.IndentedLine(group.Key.Name.Trim(), depth));
            parts.AddRange(group.Where(item => !item.Slip.IsImage)
                .Select(item => IndentedText(item.Slip.Text, depth + 1)));
            parts.Add("");
        }
        return string.Join(Environment.NewLine, parts).TrimEnd();
    }

    public static string Html(ZetlProject project, IEnumerable<SlipDisplayItem> selected, bool headings = true)
    {
        var snapshots = selected.Where(item => !item.Slip.IsImage)
            .Select(item => ZetlProjectSnapshotMapper.ToSnapshot(item.Bucket, item.Slip)).ToList();
        var html = ZetlViewRenderer.RenderHtmlBody(ZetlProjectSnapshotMapper.ToSnapshot(project), snapshots,
            new ZetlViewDocument { Id = "compile-formatted-html", Name = "Formatted", Kind = ZetlViewKinds.Html, ShowTitle = headings },
            headings: headings);
        return html.Replace(ZetlMarkdown.TaskCheckboxHtml(true), "☑ ", StringComparison.Ordinal)
            .Replace(ZetlMarkdown.TaskCheckboxHtml(false), "☐ ", StringComparison.Ordinal);
    }
}
