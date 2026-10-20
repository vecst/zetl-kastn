using System.Globalization;
using ZETL.Tools;
using Xunit;

namespace ZETL.Tests;

public sealed class ZetlMarkdownClassificationTests
{
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData("\u2003\u00a0")]
    [InlineData("\v")]
    public void IndentedMarkersKeepTheirTreeAndStyleOffsets(string indent)
    {
        string[] lines = ["", "plain <&> 😀", "# title  ", "###### six", "####### literal", "#", "# ", ">", "> one", ">  two ", "---", "***", "___", "---- ", "- - -", "--", "- one", "* two", "+ literal", "- [ ]", "- [X] ", "* [x] task", "- [x]bad", "12. next", "0. zero", "00012. next", "2147483648. overflow", "-1. literal", "١. literal", "１. literal", "12) literal", "1. ", "1.\tbad", "```cs ", "````lang", "```cs`bad", "``", "`literal`"];
        foreach (var line in lines)
        {
            var input = indent + line;
            Assert.Equal(MarkdownClassificationBaseline.StyleTargetWithinLine(input), ZetlMarkdown.StyleTargetWithinLine(input));
            Assert.Equal(MarkdownClassificationBaseline.IsCodeFenceLine(input), ZetlMarkdown.IsCodeFenceLine(input));
            Assert.Equal(MarkdownClassificationBaseline.SoftenHeadingsForMarkdown([input]), ZetlMarkdown.SoftenHeadingsForMarkdown([input]));
            AssertTree(input);
            AssertTree(input + "\r\n" + indent + "next\n" + input);
        }
    }

    [Fact]
    public void FencesAndMalformedMixedLinesPreserveClassificationAndLiteralContent()
    {
        string[] fragments = ["plain", "😀", "<&>", " ", "\t", "\v", "\u2003", "#", "## ", "###### ", ">", "-", "*", "_", "- [ ]", "* [X] ", "12. ", "2147483648. ", "١. ", "```", "````cs ", "`bad", "\0"];
        var random = new Random(217);
        for (var i = 0; i < 2000; i++)
        {
            var line = string.Concat(Enumerable.Range(0, random.Next(0, 20)).Select(_ => fragments[random.Next(fragments.Length)]));
            Assert.Equal(MarkdownClassificationBaseline.StyleTargetWithinLine(line), ZetlMarkdown.StyleTargetWithinLine(line));
            Assert.Equal(MarkdownClassificationBaseline.IsCodeFenceLine(line), ZetlMarkdown.IsCodeFenceLine(line));
            AssertTree(line);
        }
        var code = new[] { "   ```cs", "    # literal", "\t> literal", "   - [x] literal", "   ```", "   ## real heading" };
        Assert.Equal(MarkdownClassificationBaseline.SoftenHeadingsForMarkdown(code), ZetlMarkdown.SoftenHeadingsForMarkdown(code));
        AssertTree(string.Join("\r\n", code));
        foreach (var text in MarkdownClassificationStages.IndentedCorpus(32)) AssertTree(text);
    }

    [Fact]
    public void PlainAndDividerClassificationDoesNotAllocate()
    {
        string[] lines = ["plain text", "   plain text   ", "\t\u2003plain\vtext", "", "  ", "---", "   ___   ", new string('-', 10_000)];
        foreach (var line in lines)
        {
            var expected = MarkdownClassificationBaseline.StyleTargetWithinLine(line);
            _ = ZetlMarkdown.StyleTargetWithinLine(line);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++) _ = ZetlMarkdown.StyleTargetWithinLine(line);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, allocated);
            Assert.Equal(expected, ZetlMarkdown.StyleTargetWithinLine(line));
        }
    }

    [Fact]
    public void OrderedStartsPreserveCultureAndOverflowBehavior()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            foreach (var culture in new[] { "", "en-US", "ar-SA", "fr-FR" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                foreach (var line in new[] { "  0. zero", "00012. padded", "2147483647. max", "2147483648. overflow", "999999999999999999999. overflow", "١٢. literal", "+12. literal" }) AssertTree(line);
            }
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    private static void AssertTree(string text)
    {
        var previous = MarkdownParserBaseline.ParseBlocks(text);
        var current = ZetlMarkdown.ParseBlocks(text);
        Assert.Equal(MarkdownParserStages.Shape(previous), MarkdownParserStages.Shape(current));
        bool Resolve(string id) => id == "target";
        Assert.Equal(ZetlMarkdown.BlocksToHtml(previous, Resolve), ZetlMarkdown.BlocksToHtml(current, Resolve));
    }
}
