using System.Globalization;
using System.Text;
using ZETL.Contracts;
using ZETL.Tools;
using Xunit;

namespace ZETL.Tests;

public sealed class ZetlHtmlPreparationTests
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
    public void FirstLineScanMatchesNormalizationForAllLineEndings(string ending)
    {
        string[] lines = ["", " ", "\t\u2003", "- ", "* ", "+ ", "1. ", "12) ", "١. item", "１) item", "- item", "- [x] done", "-", "*", "1.", "1)\titem", "1.\titem", "1.\u00a0item", "word", "😀"];
        foreach (var line in lines)
        foreach (var prefix in new[] { "", ending, " \t" + ending + "\u2003" + ending, "plain" + ending })
        {
            var text = prefix + line + ending + "- later line";
            Assert.Equal(HtmlAssemblyBaseline.FirstContentLineStartsWithMarkdownListMarker(text),
                ZetlViewRenderer.FirstContentLineStartsWithMarkdownListMarker(text));
            Assert.Equal(HtmlAssemblyBaseline.FirstContentLineStartsWithMarkdownListMarker(prefix + line),
                ZetlViewRenderer.FirstContentLineStartsWithMarkdownListMarker(prefix + line));
        }
        Assert.False(ZetlViewRenderer.FirstContentLineStartsWithMarkdownListMarker(null!));
    }

    [Fact]
    public void RandomMixedSeparatorsAndLateMarkersMatchPreviousScan()
    {
        string[] tokens = ["a", "😀", " ", "\t", "\r", "\n", "\r\n", "\u0085", "\v", "\f", "\u2028", "\u2029", "\u2003", "- ", "1. ", "٢) ", "+", "* ", "\0"];
        var random = new Random(816);
        foreach (var text in Enumerable.Range(0, 500).Select(_ => string.Concat(Enumerable.Range(0, random.Next(0, 50)).Select(_ => tokens[random.Next(tokens.Length)])))
            .Append("first" + new string('x', 100_000) + "\n- later"))
            Assert.Equal(HtmlAssemblyBaseline.FirstContentLineStartsWithMarkdownListMarker(text), ZetlViewRenderer.FirstContentLineStartsWithMarkdownListMarker(text));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StyleAppendMatchesNormalizationEscapingAndRuleOrder(bool alignment)
    {
        var snapshot = Snapshot();
        foreach (var align in new[] { "", "left", " Center ", "RIGHT", "unsafe; color:red", null })
        foreach (var font in new[] { "", " serif ", "Noto Sans", "Ää-_.9", "font; color:red", "<&>\"", new string('x', 150) })
        foreach (var size in new[] { -1, 0, 1, 17, 1000 })
        foreach (var color in new[] { "", " #abcdef ", "#000000", "red", "#GG0000", "#123456;" })
        {
            var slip = snapshot with { Align = align, FontFamily = font, FontSize = size, TextColor = color };
            var output = new StringBuilder("prefix:");
            ZetlViewRenderer.AppendSlipStyleAttribute(output, slip, alignment);
            Assert.Equal("prefix:" + HtmlAssemblyBaseline.SlipStyleAttribute(slip, alignment), output.ToString());
        }
    }

    [Fact]
    public void StyleNumbersKeepCultureFormatting()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            foreach (var name in new[] { "", "en-US", "fr-FR", "ar-SA" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
                var slip = Snapshot() with { Align = "center", FontFamily = "serif", FontSize = 17, TextColor = "#abcdef" };
                var output = new StringBuilder();
                ZetlViewRenderer.AppendSlipStyleAttribute(output, slip, true);
                Assert.Equal(HtmlAssemblyBaseline.SlipStyleAttribute(slip, true), output.ToString());
            }
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    [Fact]
    public void ScanningAndDefaultStyleAppendDoNotAllocate()
    {
        var slip = Snapshot();
        var text = "\r\n \u2003\u2028- " + new string('x', 100_000);
        var output = new StringBuilder(256);
        _ = ZetlViewRenderer.FirstContentLineStartsWithMarkdownListMarker(text);
        ZetlViewRenderer.AppendSlipStyleAttribute(output, slip, true);
        var found = true;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            found &= ZetlViewRenderer.FirstContentLineStartsWithMarkdownListMarker(text);
            ZetlViewRenderer.AppendSlipStyleAttribute(output, slip, true);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(found);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void PrintableTaskConversionKeepsExactWholeBufferReplacementAcrossChunks()
    {
        var checkedBox = ZetlMarkdown.TaskCheckboxHtml(true);
        var uncheckedBox = ZetlMarkdown.TaskCheckboxHtml(false);
        foreach (var text in new[]
        {
            "", "plain 😀\0<&>", checkedBox, uncheckedBox, checkedBox + uncheckedBox,
            checkedBox.TrimEnd(), uncheckedBox.Replace(" />", "/>", StringComparison.Ordinal),
            $"<div id=\"{checkedBox}\">{uncheckedBox}</div>",
            string.Concat(Enumerable.Range(0, 1000).Select(i => new string('x', i % 37) + checkedBox + uncheckedBox + "😀"))
        })
        {
            var buffer = new StringBuilder(31).Append('x', 30).Append(text).Append(":suffix");
            var expected = HtmlPreparationStages.PrintableTaskBoxes(buffer.ToString());
            ZetlMarkdown.MakeTaskCheckboxesPrintable(buffer);
            Assert.Equal(expected, buffer.ToString());
            ZetlMarkdown.MakeTaskCheckboxesPrintable(buffer);
            Assert.Equal(expected, buffer.ToString());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyPrintableFragmentsConvertTaskInputs(bool headings)
    {
        var bucket = new ZetlBucket { Id = "b", Name = "Tasks", RenderKind = ZetlBlockKinds.Ordered };
        bucket.Slips.AddRange([
            new() { Id = "checked", Text = "done", BlockKind = ZetlBlockKinds.Task, Checked = true },
            new() { Id = "unchecked", Text = "todo", BlockKind = ZetlBlockKinds.Task },
            new() { Id = "typed", Text = "- [x] typed\n- [ ] next" },
            new() { Id = "literal", Text = ZetlMarkdown.TaskCheckboxHtml(true), BlockKind = ZetlBlockKinds.Code }
        ]);
        var project = new ZetlProject { Id = "p", Name = "P", Buckets = [bucket] };
        var snapshot = ZetlProjectSnapshotMapper.ToSnapshot(project);
        var view = new ZetlViewDocument { ShowTitle = headings, Kind = ZetlViewKinds.Html };
        var normal = ZetlViewRenderer.RenderHtmlBody(snapshot, snapshot.Slips, view, headings: headings);
        Assert.Contains("<input", normal);
        var printable = ZetlViewRenderer.RenderHtmlBody(snapshot, snapshot.Slips, view, headings: headings, printableTaskBoxes: true);
        Assert.Equal(HtmlPreparationStages.PrintableTaskBoxes(normal), printable);
        Assert.Contains("☑ ", printable);
        Assert.Contains("☐ ", printable);
        Assert.Contains("&lt;input", printable);
        Assert.DoesNotContain("<input", printable);
        Assert.Equal(HtmlAssemblyBaseline.Render(snapshot, snapshot.Slips, view), ZetlViewRenderer.Render(snapshot, snapshot.Slips, view));
        var selected = bucket.Slips.Select(s => new SlipDisplayItem(bucket, s, "")).ToArray();
        Assert.Equal(HtmlAssemblyBaseline.ComposeHtml(project, selected, headings), ZetlComposeOutput.Html(project, selected, headings));
    }

    private static ZetlSlipSnapshot Snapshot() => ZetlProjectSnapshotMapper.ToSnapshot(new ZetlBucket { Id = "b" }, new ZetlSlip { Text = "note" });
}
