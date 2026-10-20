namespace ZETL.Tools;

internal static class MarkdownParserStages
{
    public static (int SingleBlock, int MultipleBlocks) Run(string[] texts, Action<string, Action> measure)
    {
        measure("Markdown block parser before", () => { foreach (var text in texts) _ = MarkdownParserBaseline.ParseBlocks(text); });
        measure("Markdown block parser", () => { foreach (var text in texts) _ = ZetlMarkdown.ParseBlocks(text); });
        measure("Markdown inline parser before", () => { foreach (var text in texts) _ = MarkdownParserBaseline.ParseInlines(text); });
        measure("Markdown inline parser", () => { foreach (var text in texts) _ = ZetlMarkdown.ParseInlines(text); });
        var singleBlock = 0;
        var multipleBlocks = 0;
        foreach (var text in texts)
        {
            var current = ZetlMarkdown.ParseBlocks(text);
            if (current.Count == 1) singleBlock++;
            else if (current.Count > 1) multipleBlocks++;
            if (!string.Equals(Shape(MarkdownParserBaseline.ParseBlocks(text)), Shape(current), StringComparison.Ordinal)
                || !string.Equals(InlineShape(MarkdownParserBaseline.ParseInlines(text)), InlineShape(ZetlMarkdown.ParseInlines(text)), StringComparison.Ordinal))
                throw new InvalidOperationException("Markdown syntax tree changed.");
        }
        return (singleBlock, multipleBlocks);
    }

    // Length-prefix all strings and retain every node, property, line and child
    // boundary, including nodes that emit the same HTML. Concrete list storage
    // is not part of the read-only AST contract.
    public static string Shape(IReadOnlyList<ZetlBlock> blocks) => string.Concat(blocks.Select(block => block switch
    {
        ZetlParagraphBlock p => "P" + Lines(p.Lines),
        ZetlHeadingBlock h => $"H{h.Level}:" + InlineShape(h.Inlines),
        ZetlQuoteBlock q => "Q" + Lines(q.Lines),
        ZetlCodeBlock c => "C" + Value(c.Text) + Value(c.Language),
        ZetlDividerBlock => "D",
        ZetlListBlock l => "L" + Value(l.Kind) + $"{l.Start}:" + string.Concat(l.Items.Select(i => $"{i.Checked}:" + InlineShape(i.Inlines))) + ";",
        _ => throw new InvalidOperationException("Unknown block.")
    }));

    public static string InlineShape(IReadOnlyList<ZetlInline> inlines) => "[" + string.Concat(inlines.Select(inline => inline switch
    {
        ZetlTextRun t => "T" + Value(t.Text),
        ZetlCodeRun c => "C" + Value(c.Text),
        ZetlEmphasis e => "E" + Value(e.Kind) + InlineShape(e.Children),
        ZetlLink l => "L" + Value(l.Url) + InlineShape(l.Children),
        ZetlWikiLink w => "W" + Value(w.TargetId) + Value(w.CachedTitle),
        _ => throw new InvalidOperationException("Unknown inline.")
    })) + "]";

    private static string Lines(IReadOnlyList<IReadOnlyList<ZetlInline>> lines) => "{" + string.Concat(lines.Select(InlineShape)) + "}";
    private static string Value(string value) => $"{value.Length}:{value}";
}
