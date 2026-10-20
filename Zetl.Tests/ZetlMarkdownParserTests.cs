using ZETL.Tools;
using Xunit;

namespace ZETL.Tests;

public sealed class ZetlMarkdownParserTests
{
    [Theory]
    [InlineData("\n")]
    [InlineData("\r")]
    [InlineData("\r\n")]
    [InlineData("\u0085")]
    [InlineData("\v")]
    [InlineData("\f")]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    public void LineEndingVariantsPreserveEveryBlockAndInlineBoundary(string ending)
    {
        string[] lines = ["", " ", "plain <&> 😀", "# Heading", ">", "> quote", "---", "- one", "- [x] done", "- [ ] todo", "12. next", "```cs", "literal <&> `", "```"];
        foreach (var text in new[] { "", ending, ending + ending, "a" + ending, ending + "a", string.Join(ending, lines), string.Join(ending, lines) + ending })
            AssertSameTreeAndOutput(text);
        foreach (var line in lines)
            AssertSameTreeAndOutput(line + ending + ending + "last" + ending);
    }

    [Fact]
    public void MixedMalformedAndNestedInputsPreserveTheFrozenSyntaxTree()
    {
        string[] tokens = ["a", "😀", " \t", "\r", "\n", "\r\n", "\u0085", "\v", "\f", "\u2028", "\u2029", "\u2003", "**", "*", "~", "~~", "***", "`", "```cs", "# ", "> ", "---", "___", "- [ ] ", "* [X] ", "12. ", "[x](https://example.com/?a=1&b=2)", "[[target|cached]]", "[[missing|<&>]]", "[[bad", "[", "](", "\\", "\0"];
        var random = new Random(915);
        foreach (var text in MarkdownAllocationStages.Corpus(32).Concat(Enumerable.Range(0, 2000).Select(_ =>
            string.Concat(Enumerable.Range(0, random.Next(0, 60)).Select(_ => tokens[random.Next(tokens.Length)])))))
            AssertSameTreeAndOutput(text);
        AssertSameTreeAndOutput(null!);
    }

    [Fact]
    public void LargeFencesEmptyLinesAndPlainTextPreserveContent()
    {
        foreach (var text in new[]
        {
            new string('x', 100_000), new string('\n', 10_000),
            "```cs\r\n" + new string('x', 50_000) + "\r\n\r\n```\r\n",
            "```\u2028a\r\nb\rc\nd\u0085e\vf\fg\u2029",
            "**" + new string('x', 50_000) + "** [" + new string('y', 10_000) + "](https://example.com)"
        }) AssertSameTreeAndOutput(text);
    }

    [Fact]
    public void PlainInlineTextUsesSmallerReadOnlyStorage()
    {
        var text = new string('x', 1000) + " 😀 <&>";
        var before = MarkdownParserBaseline.ParseInlines(text);
        var after = ZetlMarkdown.ParseInlines(text);
        Assert.Equal(MarkdownParserStages.InlineShape(before), MarkdownParserStages.InlineShape(after));
        Assert.Same(text, Assert.IsType<ZetlTextRun>(Assert.Single(after)).Text);
        Assert.Empty(ZetlMarkdown.ParseInlines(""));
        long Allocate(Func<IReadOnlyList<ZetlInline>> parse)
        {
            _ = parse();
            var start = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++) _ = parse();
            return GC.GetAllocatedBytesForCurrentThread() - start;
        }
        Assert.True(Allocate(() => ZetlMarkdown.ParseInlines(text)) < Allocate(() => MarkdownParserBaseline.ParseInlines(text)));
    }

    private static void AssertSameTreeAndOutput(string text)
    {
        var previous = MarkdownParserBaseline.ParseBlocks(text);
        var current = ZetlMarkdown.ParseBlocks(text);
        Assert.Equal(MarkdownParserStages.Shape(previous), MarkdownParserStages.Shape(current));
        Assert.Equal(MarkdownParserStages.InlineShape(MarkdownParserBaseline.ParseInlines(text)), MarkdownParserStages.InlineShape(ZetlMarkdown.ParseInlines(text)));
        bool Resolve(string id) => id == "target";
        Assert.Equal(ZetlMarkdown.BlocksToHtml(previous, Resolve), ZetlMarkdown.BlocksToHtml(current, Resolve));
    }
}
