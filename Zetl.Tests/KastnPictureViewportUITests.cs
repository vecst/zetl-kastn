using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using KASTN;
using Xunit;
using ZETL.Contracts;

namespace ZETL.Tests;

public partial class ZetlUITests
{
    [AvaloniaFact]
    public async Task SharedReaderBitmapStaysAliveUntilBothControlsReleaseIt()
    {
        using var pictures = new KastnPictureCache((_, _) => Task.FromResult<ZetlPictureContent?>(ReaderPictureContent()), decodedBudget: 0);
        using var first = new ReaderHarness(pictures: pictures);
        using var second = new ReaderHarness(pictures: pictures);
        var project = ReaderPictureProject();
        first.Render(project);
        await ReaderPictureLoad(first.Reader, "render-one").WaitAsync(TimeSpan.FromSeconds(5));
        var firstImage = Assert.Single(ContentControls(first.Reader.Blocks["render-one"]).OfType<Image>());
        var bitmap = firstImage.Source;
        Assert.NotNull(bitmap);
        second.Render(project with { Id = "second-reader" });
        var secondImage = Assert.Single(ContentControls(second.Reader.Blocks["render-one"]).OfType<Image>());
        Assert.Same(bitmap, secondImage.Source);
        first.Reader.Clear();
        Assert.Null(firstImage.Source);
        Assert.Same(bitmap, secondImage.Source);
        Assert.Equal(1, pictures.DecodedCount);
        Assert.Equal(pictures.DecodedResidentBytes, pictures.PinnedDecodedBytes);
        second.Reader.Clear();
        Assert.Null(secondImage.Source);
        Assert.Equal(0, pictures.DecodedResidentBytes);
        Assert.Equal(0, pictures.DecodedCount);
    }

    [AvaloniaFact]
    public async Task ReaderAndBoardReleaseTheirOwnWidthsWithoutEvictingDisplayedPictures()
    {
        using var pictures = new KastnPictureCache((_, _) => Task.FromResult<ZetlPictureContent?>(ReaderPictureContent()), decodedBudget: 0);
        using var reader = new ReaderHarness(pictures: pictures);
        using var board = new BoardHarness(pictures: pictures);
        var project = ReaderPictureProject();
        reader.Render(project);
        await ReaderPictureLoad(reader.Reader, "render-one").WaitAsync(TimeSpan.FromSeconds(5));
        board.Render(project);
        await BoardPictureLoad(board.Board, "render-one").WaitAsync(TimeSpan.FromSeconds(5));
        var boardImage = Assert.Single(ContentControls(board.Board.Card("render-one")!).OfType<Image>());
        var thumbnail = boardImage.Source;
        Assert.NotNull(thumbnail);
        Assert.Equal(2, pictures.DecodedCount);
        reader.Reader.Clear();
        Assert.Null(pictures.FindDecoded("asset", 1100));
        Assert.Same(thumbnail, boardImage.Source);
        Assert.Same(thumbnail, pictures.FindDecoded("asset", 260));
        board.Board.Clear();
        Assert.Null(boardImage.Source);
        Assert.Equal(0, pictures.DecodedResidentBytes);
    }

    [AvaloniaFact]
    public async Task NinetySixPictureReaderUsesViewportAndReleasesEvictedImageSources()
    {
        using var pictures = PictureViewportCache();
        using var h = new ReaderHarness(pictures: pictures);
        h.Render(PictureViewportProject());
        await SettlePictures(() => h.Reader.Blocks.Values.SelectMany(ContentControls).OfType<Image>(), h.Window);
        Assert.InRange(h.Reader.Blocks.Count, 1, 20);
        var firstImage = Assert.Single(ContentControls(h.Reader.Blocks["note-0"]).OfType<Image>());
        Assert.NotNull(firstImage.Source);
        h.Reader.UpdateSelection("note-95");
        h.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        await SettlePictures(() => h.Reader.Blocks.Values.SelectMany(ContentControls).OfType<Image>(), h.Window);
        Assert.NotNull(h.Reader.Blocks.GetValueOrDefault("note-95"));
        Assert.Null(firstImage.Source);
        Assert.InRange(h.Reader.Blocks.Count, 1, 20);
        Assert.InRange(pictures.DecodedCount, 1, h.Reader.Blocks.Count + 1);
        h.Reader.UpdateSelection("note-0");
        h.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        await SettlePictures(() => h.Reader.Blocks.Values.SelectMany(ContentControls).OfType<Image>(), h.Window);
        Assert.NotNull(Assert.Single(ContentControls(h.Reader.Blocks["note-0"]).OfType<Image>()).Source);
        h.Reader.Clear();
        await WaitForConditionAsync(() => pictures.DecodedResidentBytes == 0, "Reader leases should all retire.");
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NinetySixPictureBoardReleasesPictureAndDualPeekSourcesOnEviction(bool dual)
    {
        using var pictures = PictureViewportCache();
        using var h = new BoardHarness(pictures: pictures);
        h.Render(PictureViewportProject(dual));
        IEnumerable<Image> Images() => BoardRecords(h.Board, "boardCards").Keys.Cast<string>()
            .SelectMany(id => ContentControls(h.Board.Card(id)!)).OfType<Image>();
        await SettlePictures(Images, h.Window, () => h.Board.Card("note-0") is not null);
        Assert.InRange(h.Board.RealizedCardCount, 1, 32);
        var first = ContentControls(h.Board.Card("note-0")!).OfType<Image>().ToArray();
        Assert.All(first, image => Assert.NotNull(image.Source));
        if (dual) { PressContent(first[0]); Assert.True(first[1].IsVisible); }
        h.Board.UpdateSelection("note-95");
        h.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        await SettlePictures(Images, h.Window, () => h.Board.Card("note-95") is not null);
        Assert.NotNull(h.Board.Card("note-95"));
        Assert.All(first, image => Assert.Null(image.Source));
        Assert.InRange(h.Board.RealizedCardCount, 1, 32);
        Assert.InRange(pictures.DecodedCount, 1, h.Board.RealizedCardCount + 1);
        h.Board.UpdateSelection("note-0");
        h.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        await SettlePictures(Images, h.Window, () => h.Board.Card("note-0") is not null);
        var returned = ContentControls(h.Board.Card("note-0")!).OfType<Image>().ToArray();
        Assert.All(returned, image => Assert.NotNull(image.Source));
        if (dual) Assert.True(returned[1].IsVisible);
        h.Board.Clear();
        await WaitForConditionAsync(() => pictures.DecodedResidentBytes == 0, "Board leases should all retire.");
    }

    private static KastnPictureCache PictureViewportCache() => new((_, slip) =>
        Task.FromResult<ZetlPictureContent?>(ReaderPictureContent() with { Sha256 = slip.Picture!.Sha256, SlipId = slip.Id }), decodedBudget: 0);

    [AvaloniaTheory]
    [InlineData(false, false, "stay", false)]
    [InlineData(false, true, "stay", false)]
    [InlineData(true, false, "stay", false)]
    [InlineData(true, true, "stay", false)]
    [InlineData(false, false, "selection", false)]
    [InlineData(false, true, "scroll", false)]
    [InlineData(false, false, "stay", true)]
    [InlineData(false, true, "stay", true)]
    public async Task LateBoardPicturesPreserveVisibleSelectionAndRespectLaterNavigation(bool dual, bool reverse, string navigation, bool evict)
    {
        var replies = new Dictionary<string, TaskCompletionSource<ZetlPictureContent?>>();
        using var pictures = new KastnPictureCache((_, slip) =>
        {
            var reply = new TaskCompletionSource<ZetlPictureContent?>();
            replies.Add(slip.Id, reply);
            return reply.Task;
        }, decodedBudget: evict ? 0 : 64L * 1024 * 1024);
        using var h = new BoardHarness(pictures: pictures);
        h.Render(PictureViewportProject(dual));
        IEnumerable<Image> Images() => BoardRecords(h.Board, "boardCards").Keys.Cast<string>()
            .SelectMany(id => ContentControls(h.Board.Card(id)!)).OfType<Image>();
        foreach (var (id, reply) in replies.ToArray())
        {
            reply.SetResult(ReaderPictureContent() with { Sha256 = id, SlipId = id });
        }
        await SettlePictures(Images, h.Window);
        h.Board.UpdateSelection("note-95");
        SettleBoard(h);
        var column = ViewportColumnScroll(h, "render-bucket");

        void AssertVisible(string id)
        {
            var card = h.Board.Card(id);
            Assert.True(card is not null,
                $"Missing {id}; offset={column.Offset.Y}, realized={string.Join(',', BoardRecords(h.Board, "boardCards").Keys.Cast<string>())}");
            Assert.True(card!.TranslatePoint(default, column) is { } point
                && point.Y < column.Viewport.Height && point.Y + card.Bounds.Height > 0,
                $"{id} must remain in the visible viewport.");
        }

        AssertVisible("note-95");
        var pending = replies.Where(pair => !pair.Value.Task.IsCompleted)
            .OrderBy(pair => int.Parse(pair.Key[5..])).ToArray();
        Assert.NotEmpty(pending);
        if (reverse) Array.Reverse(pending);
        var expected = navigation == "stay" ? "note-95" : "note-0";
        if (navigation == "selection") h.Board.UpdateSelection(expected);
        else if (navigation == "scroll") column.Offset = default;
        SettleBoard(h);
        if (navigation != "stay") await SettlePictures(Images, h.Window);
        AssertVisible(expected);

        foreach (var (id, reply) in pending)
        {
            var load = h.Board.Card(id) is null ? Task.CompletedTask : BoardPictureLoad(h.Board, id);
            reply.SetResult(ReaderPictureContent() with { Sha256 = id, SlipId = id });
            await load.WaitAsync(TimeSpan.FromSeconds(5));
            SettleBoard(h);
        }
        await SettlePictures(Images, h.Window);
        SettleBoard(h);
        AssertVisible(expected);
        Assert.InRange(h.Board.RealizedCardCount, 1, 32);
        if (navigation != "stay") Assert.Null(h.Board.Card("note-95"));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BoardPictureCardsKeepTheirHeightAcrossLoadingAndCacheHits(bool dual)
    {
        var reply = new TaskCompletionSource<ZetlPictureContent?>();
        using var pictures = new KastnPictureCache((_, _) => reply.Task);
        using var h = new BoardHarness(pictures: pictures);
        var project = PictureViewportProject(dual);
        project = project with { Slips = project.Slips.Take(1).ToArray() };
        h.Render(project);
        SettleBoard(h);
        var card = h.Board.Card("note-0")!;
        var height = card.Bounds.Height;
        var images = ContentControls(card).OfType<Image>().ToArray();
        Assert.All(images, image => Assert.Null(image.Source));
        Assert.Equal(dual ? 44 : 120, images[0].Width);
        Assert.Equal(dual ? 44 : 120, images[0].Height);

        reply.SetResult(ReaderPictureContent() with { Sha256 = "note-0", SlipId = "note-0" });
        await BoardPictureLoad(h.Board, "note-0").WaitAsync(TimeSpan.FromSeconds(5));
        SettleBoard(h);
        Assert.All(images, image => Assert.NotNull(image.Source));
        Assert.Equal(height, card.Bounds.Height);

        h.Board.Clear();
        h.Render(project);
        SettleBoard(h);
        Assert.Equal(height, h.Board.Card("note-0")!.Bounds.Height);
        Assert.All(ContentControls(h.Board.Card("note-0")!).OfType<Image>(), image => Assert.NotNull(image.Source));
    }

    private static ZetlProjectSnapshot PictureViewportProject(bool dual = false)
    {
        var project = ViewportProject(96);
        return project with { Slips = project.Slips.Select(slip => slip with
        {
            Type = dual ? ZetlSlipType.Text : ZetlSlipType.Picture,
            Picture = new() { Sha256 = slip.Id, Width = 1, Height = 1 }
        }).ToArray() };
    }

    private static async Task SettlePictures(Func<IEnumerable<Image>> images, Window window, Func<bool>? ready = null)
    {
        await WaitForConditionAsync(() =>
        {
            window.UpdateLayout();
            var current = images().ToArray();
            return (ready?.Invoke() ?? true) && current.Length > 0 && current.All(image => image.Source is not null);
        }, "Live picture controls should finish loading.");
    }
}
