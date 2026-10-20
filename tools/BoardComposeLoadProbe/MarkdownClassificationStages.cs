namespace ZETL.Tools;

internal static class MarkdownClassificationStages
{
    public static void Run(string[] texts, Action<string, Action> measure)
    {
        // Normalize/split diagnostic inputs outside the helper-only intervals.
        var lines = texts.SelectMany(text => text.ReplaceLineEndings("\n").Split('\n')).ToArray();
        measure("Markdown style target before", () => { foreach (var line in lines) _ = MarkdownClassificationBaseline.StyleTargetWithinLine(line); });
        measure("Markdown style target", () => { foreach (var line in lines) _ = ZetlMarkdown.StyleTargetWithinLine(line); });
        foreach (var line in lines)
            if (MarkdownClassificationBaseline.StyleTargetWithinLine(line) != ZetlMarkdown.StyleTargetWithinLine(line))
                throw new InvalidOperationException("Markdown style-target classification changed.");
    }

    public static IEnumerable<string> IndentedCorpus(int count) => MarkdownAllocationStages.Corpus(count)
        .Select(text => "   " + text.Replace("\n", "\n   ", StringComparison.Ordinal));
}
