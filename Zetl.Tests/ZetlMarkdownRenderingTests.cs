using System.Text;
using ZETL.Contracts;
using ZETL.Tools;
using Xunit;

namespace ZETL.Tests;

public sealed class ZetlMarkdownRenderingTests
{
    public static IEnumerable<object[]> HtmlCases() => MarkdownAllocationStages.Corpus(16)
        .Concat(new[]
        {
            "", "\n\n", "\r\n", "plain <&> \"quotes\" 'apos' 😀 &amp;",
            "a\r\nb\rc\nd\u0085e\vf\fg\u2028h\u2029",
            "***nested **a*** ~~b~~ *open ** [bad]( [[target|cached]]",
            "```unterminated\n<&>\n**literal**",
            "# heading\n\n> quote\n>\n---\n4. four\n5. five\n- [X] done",
            "[bad](javascript:alert) [good](https://example.com/?a=1&b=2) [[target|<&>]] [[missing|gone]]",
            new string('&', 10_000), new string('x', 50_000) + "\nlast <&>"
        }).Select(text => new object[] { text });

    [Theory]
    [MemberData(nameof(HtmlCases))]
    public void HtmlOutputAndResolverOrderMatchThePreviousEmitter(string text)
    {
        var oldCalls = new List<string>();
        var newCalls = new List<string>();
        var previous = MarkdownHtmlBaseline.BlocksToHtml(text, id => { oldCalls.Add(id); return id == "target"; });
        var current = ZetlMarkdown.BlocksToHtml(text, id => { newCalls.Add(id); return id == "target"; });
        Assert.Equal(previous, current);
        Assert.Equal(oldCalls, newCalls);
        Assert.Equal(MarkdownHtmlBaseline.BlocksToHtml(text), ZetlMarkdown.BlocksToHtml(text));
    }

    [Fact]
    public void PreparsedBlocksAndNestedInlineNodesKeepTheirExactOutput()
    {
        IReadOnlyList<ZetlInline> inlines =
        [
            new ZetlTextRun("before & < > \" ' 😀"), new ZetlCodeRun("<&>\""),
            new ZetlEmphasis("bold", [new ZetlEmphasis("italic", [new ZetlTextRun("nested")])]),
            new ZetlEmphasis("unknown", [new ZetlTextRun("fallback")]),
            new ZetlLink("https://example.com/?a=1&b=\"2\"", [new ZetlTextRun("link &")]),
            new ZetlLink("file:///C:/test", [new ZetlCodeRun("blocked")]),
            new ZetlWikiLink("target\"<&>", "label\"<&>'😀"), new ZetlWikiLink("missing", "missing &")
        ];
        IReadOnlyList<ZetlBlock> blocks =
        [
            new ZetlParagraphBlock([]), new ZetlParagraphBlock([[], inlines, []]),
            new ZetlHeadingBlock(1, inlines), new ZetlHeadingBlock(2, inlines), new ZetlHeadingBlock(6, []),
            new ZetlQuoteBlock([]), new ZetlQuoteBlock([inlines, [], inlines]),
            new ZetlCodeBlock("literal <&> \"quotes\"\r\n", "ignored"), new ZetlDividerBlock(),
            new ZetlListBlock("ordered", [new(inlines, false)], 42),
            new ZetlListBlock("ordered", [new([], false)], 1),
            new ZetlListBlock("task", [new(inlines, true), new([], false)]),
            new ZetlListBlock("bullet", [new(inlines, false)]),
            new ZetlListBlock("custom", [])
        ];
        bool Resolve(string id) => id.StartsWith("target", StringComparison.Ordinal);
        Assert.Equal(MarkdownHtmlBaseline.BlocksToHtml(blocks, Resolve), ZetlMarkdown.BlocksToHtml(blocks, Resolve));
        var html = ZetlMarkdown.InlinesToHtml(inlines, Resolve);
        Assert.Equal(MarkdownHtmlBaseline.InlinesToHtml(inlines, Resolve), html);
        Assert.Contains("#target&quot;&lt;&amp;&gt;", html);
        Assert.Contains("kastn-blocked-link", html);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EscapedAppendPreservesExistingBufferAndStringHelperSemantics(bool attribute)
    {
        foreach (var text in new[] { "", "plain 😀", "&<>\"'", "&amp;&quot;", "<&>\"<&>", new string('&', 1000), "\0\r\n\u2028" })
        {
            var output = new StringBuilder("prefix:");
            ZetlHtml.AppendEscaped(output, text, attribute);
            output.Append(":suffix");
            Assert.Equal("prefix:" + (attribute ? ZetlHtml.EscapeAttribute(text) : ZetlHtml.Escape(text)) + ":suffix", output.ToString());
        }
    }

    [Fact]
    public void EmptyStylePreparationReturnsOriginalTextWithoutAllocating()
    {
        var text = new string('x', 1000) + " **bold** 😀";
        IReadOnlyList<ZetlInlineStyleRange> empty = new List<ZetlInlineStyleRange>();
        Assert.Same(text, ZetlMarkdown.ApplyInlineStyleMarkers(text, null));
        Assert.Same(text, ZetlMarkdown.ApplyInlineStyleMarkers(text, empty));
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) _ = ZetlMarkdown.ApplyInlineStyleMarkers(text, empty);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal("", ZetlMarkdown.ApplyInlineStyleMarkers(null!, empty));
        Assert.Same(text, ZetlMarkdown.ApplyInlineStyleMarkers(text, [new() { Start = -1, Length = 0, Kind = "invalid" }]));
    }

    [Fact]
    public void MixedMalformedAndNestedSyntaxMatchesThePreviousEmitter()
    {
        string[] tokens = ["a", "😀", "&<>", "\"'", "\n", "\r\n", "\u0085", "*", "**", "***", "~~", "`", "```", "# ", "> ", "---", "- [ ] ", "1. ", "[x](https://example.com)", "[[target|T]]", "[[missing|M]]", "[](", "[[bad", "_", "\\"];
        var random = new Random(431);
        for (var sample = 0; sample < 500; sample++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(1, 40)).Select(_ => tokens[random.Next(tokens.Length)]));
            bool Resolve(string id) => id == "target";
            Assert.Equal(MarkdownHtmlBaseline.BlocksToHtml(text, Resolve), ZetlMarkdown.BlocksToHtml(text, Resolve));
        }
    }
}
