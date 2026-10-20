using ZETL.Contracts;

namespace ZETL.Tools;

internal static class MarkdownAllocationStages
{
    public static void Run(string[] texts, Action<string, Action> measure)
    {
        // Keep input ASTs and style lists outside emission/preparation intervals.
        var blocks = texts.Select(ZetlMarkdown.ParseBlocks).ToArray();
        IReadOnlyList<ZetlInlineStyleRange> emptyStyles = new List<ZetlInlineStyleRange>();
        Func<string, bool> resolve = id => id == "target";
        measure("Markdown parse", () => { foreach (var text in texts) _ = ZetlMarkdown.ParseBlocks(text); });
        measure("Markdown emit parsed", () => { foreach (var block in blocks) _ = ZetlMarkdown.BlocksToHtml(block, resolve); });
        measure("Markdown emit parsed before", () => { foreach (var block in blocks) _ = MarkdownHtmlBaseline.BlocksToHtml(block, resolve); });
        measure("Markdown parse and emit", () => { foreach (var text in texts) _ = ZetlMarkdown.BlocksToHtml(text, resolve); });
        measure("Markdown empty styles", () => { foreach (var text in texts) _ = ZetlMarkdown.ApplyInlineStyleMarkers(text, emptyStyles); });
        measure("HTML escape strings", () => { foreach (var text in texts) _ = ZetlHtml.Escape(text); });
        foreach (var (text, block) in texts.Zip(blocks))
            if (!string.Equals(MarkdownHtmlBaseline.BlocksToHtml(block, resolve), ZetlMarkdown.BlocksToHtml(text, resolve), StringComparison.Ordinal))
                throw new InvalidOperationException("Markdown HTML emission changed.");
    }

    public static IEnumerable<string> Corpus(int count) => Enumerable.Range(0, count).Select(index =>
        $"Slip {index}:\n" + ((index % 8) switch
        {
            0 => "Plain & <escaped> text with \"quotes\", 'apostrophes' and 😀.\nSecond line.",
            1 => "# Heading **bold**\n> quoted *italic*\n> another line",
            2 => "> [[target|Existing target]]\n> [[missing|Missing <&> target]]",
            3 => "- one **bold**\n- two [web](https://example.com/?a=1&b=2)",
            4 => "3. first\n4. next `x < y`",
            5 => "- [ ] todo\n- [x] done ~~strike~~",
            6 => "```cs\nif (x < y && z > 0) { \"q\"; }\n```",
            _ => "## Subheading\n---\n[blocked](javascript:alert) ***nested***"
        }));
}
