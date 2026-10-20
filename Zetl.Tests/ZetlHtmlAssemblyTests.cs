using System.Text;
using ZETL.Contracts;
using ZETL.Tools;
using Xunit;

namespace ZETL.Tests;

public sealed class ZetlHtmlAssemblyTests
{
    public static IEnumerable<object[]> Options() =>
        from title in new[] { false, true }
        from headings in new[] { false, true }
        from prefer in new[] { false, true }
        from sections in new[] { false, true }
        from pictures in new[] { false, true }
        select new object[] { title, headings, prefer, sections, pictures };

    [Theory]
    [MemberData(nameof(Options))]
    public void DocumentsAndFragmentsMatchPreviousAssembly(bool title, bool headings, bool prefer, bool sections, bool pictures)
    {
        var (project, selected) = Fixture();
        var snapshot = ZetlProjectSnapshotMapper.ToSnapshot(project);
        var view = new ZetlViewDocument
        {
            Id = "html", Name = "HTML", Kind = ZetlViewKinds.Html,
            ShowTitle = title, Title = " Custom <&> \"title\" 😀 ", NumberHeadings = true,
            Sections = sections ?
            [
                new() { Title = "Merged <&>", Buckets = ["Tasks", "Ordered", "Bullet"], HeadingAlign = "right", HeadingBold = true, HeadingLevel = 3 },
                new() { Title = "Repeated", Buckets = ["Ordered", "missing"] },
                new() { Title = "Empty", Buckets = ["Empty"] }
            ] : []
        };
        var image = selected.First(item => item.Slip.IsImage).Slip.Id;
        IReadOnlyDictionary<string, ZetlPictureContent>? content = pictures
            ? new Dictionary<string, ZetlPictureContent> { [image] = new() { SlipId = image, Sha256 = "fixture", Bytes = [0, 1, 2, 253, 254, 255] } }
            : null;
        Assert.Equal(HtmlAssemblyBaseline.Render(snapshot, snapshot.Slips, view, content, prefer),
            ZetlViewRenderer.Render(snapshot, snapshot.Slips, view, content, prefer));
        var oldCalls = new List<string>();
        var newCalls = new List<string>();
        var before = HtmlAssemblyBaseline.RenderHtmlBody(snapshot, snapshot.Slips, view, content, prefer, headings,
            id => { oldCalls.Add(id); return id == "target"; });
        var after = ZetlViewRenderer.RenderHtmlBody(snapshot, snapshot.Slips, view, content, prefer, headings,
            id => { newCalls.Add(id); return id == "target"; });
        Assert.Equal(before, after);
        Assert.Equal(oldCalls, newCalls);
        Assert.Equal(HtmlAssemblyBaseline.ComposeHtml(project, selected, headings), ZetlComposeOutput.Html(project, selected, headings));
        Assert.DoesNotContain("EXCLUDED BODY", after);
    }

    [Fact]
    public void EmptyFragmentsAndDocumentsKeepExactSeparatorsAndTitleFallbacks()
    {
        var empty = ZetlProjectSnapshotMapper.ToSnapshot(new ZetlProject { Id = "empty", Name = " <&> project " });
        foreach (var showTitle in new[] { false, true })
        foreach (var title in new[] { "", "   ", " <&>\r\ncustom 😀 ", "\u2003" })
        {
            var view = new ZetlViewDocument { Id = "html", Kind = ZetlViewKinds.Html, ShowTitle = showTitle, Title = title };
            var body = ZetlViewRenderer.RenderHtmlBody(empty, [], view, headings: false);
            Assert.Equal(HtmlAssemblyBaseline.RenderHtmlBody(empty, [], view, headings: false), body);
            Assert.Equal(HtmlAssemblyBaseline.Render(empty, [], view), ZetlViewRenderer.Render(empty, [], view));
            if (!showTitle) Assert.Equal("", body);
        }
        var blank = empty with { Name = "" };
        Assert.Equal("<h1></h1>", ZetlViewRenderer.RenderHtmlBody(blank, [], new() { ShowTitle = true }));
        var (project, _) = Fixture();
        var snapshot = ZetlProjectSnapshotMapper.ToSnapshot(project);
        snapshot = snapshot with { Slips = snapshot.Slips.Select(s => s with { Text = "", Title = "", BlockKind = "", Type = ZetlSlipType.Text }).ToArray() };
        var hidden = new ZetlViewDocument { ShowTitle = false };
        Assert.Equal(HtmlAssemblyBaseline.RenderHtmlBody(snapshot, snapshot.Slips, hidden, headings: false),
            ZetlViewRenderer.RenderHtmlBody(snapshot, snapshot.Slips, hidden, headings: false));
    }

    [Fact]
    public void LargeDocumentsAndEmbeddedPicturesMatchAcrossBuilderChunks()
    {
        var bucket = new ZetlBucket { Id = "b", Name = "Long <&>", RenderKind = ZetlBlockKinds.Task };
        bucket.Slips.AddRange(Enumerable.Range(0, 150).Select(i => new ZetlSlip
        {
            Id = $"s{i}", Text = new string('x', 1000) + "\n<&> **bold** [[s0|target]] 😀",
            BlockKind = i % 3 == 0 ? ZetlBlockKinds.Code : "", Checked = i % 2 == 0
        }));
        bucket.Slips.Add(new ZetlSlip { Id = "image", Type = ZetlSlipType.Picture, Text = "Caption <&>\"'😀", Image = new() { RelativePath = "assets/image.png", Sha256 = "fixture" } });
        var project = new ZetlProject { Id = "p", Name = "Large", Buckets = [bucket] };
        var snapshot = ZetlProjectSnapshotMapper.ToSnapshot(project);
        var view = new ZetlViewDocument { Id = "html", Kind = ZetlViewKinds.Html };
        var pictures = new Dictionary<string, ZetlPictureContent>
        {
            ["image"] = new() { SlipId = "image", Sha256 = "fixture", Bytes = Enumerable.Range(0, 65537).Select(i => (byte)i).ToArray() }
        };
        Assert.Equal(HtmlAssemblyBaseline.Render(snapshot, snapshot.Slips, view, pictures), ZetlViewRenderer.Render(snapshot, snapshot.Slips, view, pictures));
        Assert.Equal(HtmlAssemblyBaseline.RenderHtmlBody(snapshot, snapshot.Slips, view, pictures), ZetlViewRenderer.RenderHtmlBody(snapshot, snapshot.Slips, view, pictures));
        var selected = bucket.Slips.Select(s => new SlipDisplayItem(bucket, s, "")).ToArray();
        Assert.Equal(HtmlAssemblyBaseline.ComposeHtml(project, selected), ZetlComposeOutput.Html(project, selected));
    }

    [Fact]
    public void MarkdownAppendPreservesCallerBufferAndResolverOrder()
    {
        var before = new List<string>();
        var after = new List<string>();
        var blocks = ZetlMarkdown.ParseBlocks("# <&>\n\n> [[target|T]]\n> [[missing|M]]\n- [x] done\n```\nliteral <&>\n```");
        var inner = ZetlMarkdown.BlocksToHtml(blocks, id => { before.Add(id); return id == "target"; });
        var builder = new StringBuilder(new string('x', 9000));
        ZetlMarkdown.AppendBlocksHtml(builder, blocks, id => { after.Add(id); return id == "target"; });
        ZetlMarkdown.AppendBlocksHtml(builder, []);
        builder.Append(":suffix");
        Assert.Equal(new string('x', 9000) + inner + ":suffix", builder.ToString());
        Assert.Equal(before, after);
    }

    private static (ZetlProject Project, SlipDisplayItem[] Selected) Fixture()
    {
        var parent = new ZetlBucket { Id = "parent", Name = "Parent <&>", RenderKind = ZetlBucketRenderKinds.Group };
        var ordered = new ZetlBucket { Id = "ordered", Name = "Ordered", ParentBucketId = parent.Id, RenderKind = ZetlBlockKinds.Ordered };
        var bullet = new ZetlBucket { Id = "bullet", Name = "Bullet", RenderKind = ZetlBlockKinds.Bullet };
        var task = new ZetlBucket { Id = "task", Name = "Tasks", RenderKind = ZetlBlockKinds.Task };
        var empty = new ZetlBucket { Id = "empty", Name = "Empty" };
        string[] kinds = ["", ZetlBlockKinds.Task, ZetlBlockKinds.Bullet, ZetlBlockKinds.Ordered, ZetlBlockKinds.Heading, ZetlBlockKinds.Quote, ZetlBlockKinds.Code, ZetlBlockKinds.Divider, "", "", ""];
        foreach (var bucket in new[] { ordered, bullet, task })
        {
            bucket.Slips.AddRange(kinds.Select((kind, i) => new ZetlSlip
            {
                Id = $"{bucket.Id}-{i}", BlockKind = kind, Checked = i % 2 == 0,
                Text = i == 8 ? "\n  - explicit **list**\r\n- second" : i == 9 ? "\u2003" : "styled <&> **bold** [[target|T]] [[missing|M]]\nnext 😀",
                Title = i == 9 ? "Title fallback" : "", IgnoreBucketRenderKind = i == 10,
                Bold = i == 0, Italic = i == 1, Strike = i == 2,
                Align = "right", FontFamily = "serif", FontSize = 17, TextColor = "#123456",
                InlineStyles = i == 0 ? [new() { Start = 0, Length = 6, Kind = ZetlInlineStyleKinds.Italic }] : []
            }));
            bucket.Slips.Add(new() { Id = bucket.Id + "-picture", Type = ZetlSlipType.Picture, Text = "Caption <&>\"'😀", Image = new() { RelativePath = "assets/image.png", Sha256 = "fixture" } });
            bucket.Slips.Add(new() { Id = bucket.Id + "-fallback", Type = ZetlSlipType.Picture, Title = " Title <&> ", Image = new() { RelativePath = "assets/image.png", Sha256 = "fixture" } });
            bucket.Slips.Add(new() { Id = bucket.Id + "-blank-picture", Type = ZetlSlipType.Picture, Image = new() { RelativePath = "assets/image.png", Sha256 = "fixture" } });
            bucket.Slips.Add(new() { Id = bucket.Id + "-blank", Text = " \t" });
        }
        task.Slips.Add(new() { Id = "target", Text = "EXCLUDED BODY", ExcludedFromViews = true });
        var project = new ZetlProject { Id = "p", Name = " Project <&> ", Buckets = [parent, ordered, bullet, task, empty] };
        return (project, project.Buckets.SelectMany(b => b.Slips.Select(s => new SlipDisplayItem(b, s, ""))).ToArray());
    }
}
