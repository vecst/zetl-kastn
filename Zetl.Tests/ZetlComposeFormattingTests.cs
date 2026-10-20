using ZETL.Contracts;
using ZETL.Tools;
using Xunit;

namespace ZETL.Tests;

public sealed class ZetlComposeFormattingTests
{
    [Theory]
    [InlineData(-2)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    public void IndentationPreservesEveryLineEndingWhitespaceAndEmptyLine(int depth)
    {
        string[] endings = ["\n", "\r", "\r\n", "\u0085", "\v", "\f", "\u2028", "\u2029"];
        foreach (var text in new[] { "", " \t", "😀", "\n", "a\r\n", "a\n\nb\n" }
            .Concat(endings.Select(ending => $" left \t{ending}{ending}right\u2003{ending}")))
            Assert.Equal(ComposeFormatterBaseline.IndentedText(text, depth), ZetlTreeText.IndentedText(text, depth));
    }

    [Fact]
    public void PlainTextMatchesPreviousAssemblyForNestedReorderedAndEmptyGroups()
    {
        var (project, selected) = Fixture();
        foreach (var notes in new[] { selected, selected.Reverse().ToArray(), selected.Take(0).ToArray(), selected.Where(item => item.Slip.IsImage).ToArray() })
            Assert.Equal(ComposeFormatterBaseline.PlainText(project, notes), ZetlComposeOutput.PlainText(project, notes));
        var random = new Random(761);
        string[] fragments = ["", "a", "😀", "  b \t", "\r\n", "\n", "\r", "\u0085", "\v", "\f", "\u2028", "\u2029", "\u2003"];
        for (var i = 0; i < 100; i++)
        {
            selected[0].Slip.Text = string.Concat(Enumerable.Range(0, random.Next(1, 30)).Select(_ => fragments[random.Next(fragments.Length)]));
            Assert.Equal(ComposeFormatterBaseline.PlainText(project, selected), ZetlComposeOutput.PlainText(project, selected));
        }
        selected[0].Slip.Text = new string('x', 50_000) + "\n" + new string(' ', 50_000) + "\n";
        selected[2].Slip.Text = new string('\n', 20_000);
        Assert.Equal(ComposeFormatterBaseline.PlainText(project, selected), ZetlComposeOutput.PlainText(project, selected));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HtmlSubsetPreservesAncestorsStylesMarkupTasksAndUnselectedLinkTargets(bool headings)
    {
        var (project, selected) = Fixture();
        var before = ComposeFormatterBaseline.Html(project, selected, headings);
        var html = ZetlComposeOutput.Html(project, selected, headings);
        Assert.Equal(before, html);
        Assert.Contains("href=\"#target\"", html);
        Assert.Contains("href=\"#picture\"", html);
        Assert.Contains("kastn-unresolved-link", html);
        Assert.Contains("☑ ", html);
        Assert.Contains("☐ ", html);
        Assert.DoesNotContain("<input", html);
        Assert.DoesNotContain("UNSELECTED BODY", html);
        Assert.DoesNotContain("EXCLUDED BODY", html);
        Assert.Equal(headings, html.Contains("<h1>", StringComparison.Ordinal));
        Assert.Equal(headings, html.Contains("Parent", StringComparison.Ordinal));
        Assert.Equal(ComposeFormatterBaseline.Html(project, [], headings), ZetlComposeOutput.Html(project, [], headings));
    }

    [Fact]
    public void UnselectedContentDoesNotAffectSubsetAllocations()
    {
        var (project, selected) = Fixture();
        var text = ZetlComposeOutput.Html(project, selected);
        var target = project.Buckets.SelectMany(bucket => bucket.Slips).Single(slip => slip.Id == "target");
        target.Text = new string('x', 100_000);
        target.InlineStyles = Enumerable.Range(0, 1000).Select(i => new ZetlInlineStyleRange { Start = i, Length = 1, Kind = ZetlInlineStyleKinds.Bold }).ToList();
        Assert.Equal(text, ZetlComposeOutput.Html(project, selected));
        // The work-count invariant is allocation-based, not a machine timing threshold.
        long Allocate()
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            _ = ZetlComposeOutput.Html(project, selected);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        _ = Allocate();
        var withStyles = Allocate();
        target.InlineStyles.Clear();
        Assert.Equal(withStyles, Allocate());
    }

    private static (ZetlProject Project, SlipDisplayItem[] Selected) Fixture()
    {
        var root = new ZetlBucket { Id = "root", Name = " Parent ", HeadingAlign = "center", HeadingBold = true };
        var child = new ZetlBucket { Id = "child", Name = "Child <&>", ParentBucketId = root.Id, HeadingLevel = 3, RenderKind = ZetlBlockKinds.Task };
        var other = new ZetlBucket { Id = "other", Name = "Other", Settings = new() { DefaultStartingText = "A\nB" } };
        var a = new ZetlSlip { Id = "a", Text = "Styled **bold** [web](https://example.com) [[target|Target]] [[picture|Picture]] [[missing|Missing]].\r\n next \t", BlockKind = ZetlBlockKinds.Task, Checked = true,
            Bold = true, Align = "right", FontFamily = "serif", FontSize = 17, TextColor = "#123456", InlineStyles = [new() { Start = 0, Length = 6, Kind = ZetlInlineStyleKinds.Italic }] };
        var b = new ZetlSlip { Id = "b", Text = "unchecked", BlockKind = ZetlBlockKinds.Task };
        var code = new ZetlSlip { Id = "code", Text = "a < b\nlast\n", BlockKind = ZetlBlockKinds.Code };
        var excluded = new ZetlSlip { Id = "excluded", Text = "EXCLUDED BODY", ExcludedFromViews = true };
        var target = new ZetlSlip { Id = "target", Text = "UNSELECTED BODY", ExcludedFromViews = true };
        var picture = new ZetlSlip { Id = "picture", Type = ZetlSlipType.Picture, Text = "picture caption", Image = new() { RelativePath = "assets/picture.png", Sha256 = "picture-sha" } };
        child.Slips.AddRange([a, b, excluded]);
        other.Slips.AddRange([code, target, picture]);
        var project = new ZetlProject { Id = "project", Name = " Demo <&> ", Buckets = [root, child, other], Views = [new() { Id = "unused", Name = "Custom", Sections = [new() { Title = "IGNORED", Buckets = ["Other"] }] }] };
        return (project, [new(child, a, ""), new(child, b, ""), new(other, code, ""), new(other, picture, ""), new(child, excluded, "")]);
    }
}
