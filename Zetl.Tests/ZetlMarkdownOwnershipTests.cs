using ZETL.Tools;
using Xunit;

namespace ZETL.Tests;

public sealed class ZetlMarkdownOwnershipTests
{
    [Theory]
    [InlineData("plain\nsecond")]
    [InlineData("")]
    [InlineData("# heading")]
    [InlineData("> quote\n> next")]
    [InlineData("- one\n- two")]
    [InlineData("3. one\n4. two")]
    [InlineData("- [x] done\n- [ ] todo")]
    [InlineData("---")]
    [InlineData("```cs\ncode\n```")]
    [InlineData("```\nunterminated")]
    public void SingleRootRetainsItsTreeAndRemainsIndependentOfLaterParses(string text)
    {
        var parsed = ZetlMarkdown.ParseBlocks(text);
        Assert.Single(parsed);
        var shape = MarkdownParserStages.Shape(parsed);
        Assert.Equal(MarkdownParserStages.Shape(MarkdownParserBaseline.ParseBlocks(text)), shape);
        _ = ZetlMarkdown.ParseBlocks("first\n# second\n> third\n- fourth\n---\n```\nfifth");
        Assert.Equal(shape, MarkdownParserStages.Shape(parsed));
        Assert.NotSame(parsed, ZetlMarkdown.ParseBlocks(text));
    }

    [Fact]
    public void SecondAndLaterBlocksPromoteWithoutLosingOrReorderingNodes()
    {
        string[] blocks = ["plain", "# heading", "> quote", "- bullet", "3. ordered", "- [x] task", "---", "```cs\ncode\n```", "tail"];
        for (var count = 2; count <= blocks.Length; count++)
        {
            var text = string.Join("\n", blocks.Take(count));
            var previous = MarkdownParserBaseline.ParseBlocks(text);
            var current = ZetlMarkdown.ParseBlocks(text);
            Assert.Equal(count, current.Count);
            Assert.Equal(MarkdownParserStages.Shape(previous), MarkdownParserStages.Shape(current));
            Assert.Equal(ZetlMarkdown.BlocksToHtml(previous), ZetlMarkdown.BlocksToHtml(current));
        }
        var repeated = string.Join("\r\n", Enumerable.Range(0, 1000).Select(i => $"# H{i}\r\nbody{i}\r\n> Q{i}\r\n- T{i}"));
        Assert.Equal(MarkdownParserStages.Shape(MarkdownParserBaseline.ParseBlocks(repeated)), MarkdownParserStages.Shape(ZetlMarkdown.ParseBlocks(repeated)));
        var ordered = "3. first\n2147483648. ignored start\n999999999999999999999. ignored start\nplain\n2147483648. new overflow run";
        Assert.Equal(MarkdownParserStages.Shape(MarkdownParserBaseline.ParseBlocks(ordered)), MarkdownParserStages.Shape(ZetlMarkdown.ParseBlocks(ordered)));
    }

    [Fact]
    public void StructuredStyleAndFenceChecksDoNotAllocateDiscardedContent()
    {
        string[] lines = ["# heading", "   #### heading   ", "> quoted", "  >  \tquoted 😀  ", "- bullet", "  * [X] task", "1. ordered", "12. ordered", "12345678. ordered", "  2147483648. ordered", "99999999999999999. ordered", "```cs", "  ````language  ", "\v# title", "### " + new string('x', 100_000)];
        foreach (var line in lines)
        {
            var expected = MarkdownClassificationBaseline.StyleTargetWithinLine(line);
            _ = ZetlMarkdown.StyleTargetWithinLine(line);
            _ = ZetlMarkdown.IsCodeFenceLine(line);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++)
            {
                _ = ZetlMarkdown.StyleTargetWithinLine(line);
                _ = ZetlMarkdown.IsCodeFenceLine(line);
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(allocated == 0, $"Classification allocated {allocated} bytes for: {line}");
            Assert.Equal(expected, ZetlMarkdown.StyleTargetWithinLine(line));
        }
    }

    [Fact]
    public void MaterializedNodeAndMarkdownTextOutliveTheirSourceSpans()
    {
        var text = new string("   # Heading 😀\n> quoted <&>\n- listed\n```cs\n code\n```".ToCharArray());
        var parsed = ZetlMarkdown.ParseBlocks(text);
        Assert.Equal(MarkdownParserStages.Shape(MarkdownParserBaseline.ParseBlocks(text)), MarkdownParserStages.Shape(parsed));
        string[] lines = ["# Heading 😀", "```cs", "# literal", "```", "## another"];
        var softened = ZetlMarkdown.SoftenHeadingsForMarkdown(lines);
        Assert.Equal(MarkdownClassificationBaseline.SoftenHeadingsForMarkdown(lines), softened);
        Array.Fill(lines, "replacement");
        Assert.Equal("**Heading 😀**", softened[0]);
        Assert.Equal("# literal", softened[2]);
        Assert.Equal("**another**", softened[4]);
    }
}
