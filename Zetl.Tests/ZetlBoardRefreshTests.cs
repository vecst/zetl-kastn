extern alias ZetlApp;

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using System.Reflection;
using Xunit;
using Xunit.Abstractions;
using BoardWindow = ZetlApp::ZETL.BoardWindow;
using BoardNoteItem = ZetlApp::ZETL.BoardNoteItem;
using ZetlBoardImageCache = ZetlApp::ZETL.ZetlBoardImageCache;

namespace ZETL.Tests;

public sealed class ZetlBoardRefreshTests(ITestOutputHelper output)
{
    [AvaloniaFact]
    public void UnrelatedChangesCoalesceAndReuseImageRowsWithoutReadingOrDecoding()
    {
        using var fixture = new Fixture();
        var initialReads = fixture.Reads;
        var initialDecodes = fixture.Decodes;
        var projectBox = fixture.Window.FindControl<ComboBox>("projectBox")!;
        var notes = fixture.Window.FindControl<ListBox>("noteList")!;
        var rows = notes.ItemsSource;
        var preview = fixture.Preview.Source;
        var refreshes = 0;
        var replacements = 0;
        projectBox.PropertyChanged += (_, args) =>
        {
            if (args.Property == ItemsControl.ItemsSourceProperty) refreshes++;
        };
        notes.PropertyChanged += (_, args) =>
        {
            if (args.Property == ItemsControl.ItemsSourceProperty) replacements++;
        };

        fixture.ResetCounts();
        for (var i = 0; i < 30; i++) fixture.ChangeOtherProject();
        Dispatcher.UIThread.RunJobs();
        output.WriteLine($"Initial: reads={initialReads}, decodes={initialDecodes}");
        output.WriteLine($"30-event burst: refreshes={refreshes}, reads={fixture.Reads}, decodes={fixture.Decodes}, list replacements={replacements}");
        Assert.Equal(1, refreshes);
        Assert.Equal(0, fixture.Reads);
        Assert.Equal(0, fixture.Decodes);
        Assert.Equal(0, replacements);
        Assert.Same(rows, notes.ItemsSource);
        Assert.Same(preview, fixture.Preview.Source);

        fixture.ResetCounts();
        refreshes = replacements = 0;
        for (var i = 0; i < 20; i++)
        {
            fixture.ChangeOtherProject();
            Dispatcher.UIThread.RunJobs();
        }
        output.WriteLine($"20 separate events: refreshes={refreshes}, reads={fixture.Reads}, decodes={fixture.Decodes}, list replacements={replacements}");
        Assert.Equal(20, refreshes);
        Assert.Equal(0, fixture.Reads);
        Assert.Equal(0, fixture.Decodes);
        Assert.Equal(0, replacements);
        fixture.AssertCacheMatchesControls();
        Assert.Equal(8, notes.ItemCount);
    }

    [AvaloniaFact]
    public void CaptionChangesRefreshPresentationWithoutReplacingBitmaps()
    {
        using var fixture = new Fixture();
        var original = Assert.IsType<BoardNoteItem>(fixture.Notes.SelectedItem);
        var thumbnail = fixture.Thumbnail(original);
        var preview = fixture.Preview.Source;
        fixture.ResetCounts();
        fixture.Store.UpdateSlip(original.Slip, "updated caption");
        Dispatcher.UIThread.RunJobs();

        var current = Assert.IsType<BoardNoteItem>(fixture.Notes.SelectedItem);
        Assert.NotSame(original, current);
        Assert.Equal(original.Slip.DisplayText, current.DisplayText);
        Assert.Equal("updated caption", fixture.Window.FindControl<TextBox>("imageCaptionBox")!.Text);
        Assert.Same(thumbnail, fixture.Thumbnail(current));
        Assert.Same(preview, fixture.Preview.Source);
        Assert.Equal(0, fixture.Reads);
        Assert.Equal(0, fixture.Decodes);
    }

    [AvaloniaFact]
    public void UnsavedImageCaptionSurvivesRefreshAndNewImageContent()
    {
        using var fixture = new Fixture();
        var original = Assert.IsType<BoardNoteItem>(fixture.Notes.SelectedItem);
        var oldThumbnail = fixture.Thumbnail(original);
        var caption = fixture.Window.FindControl<TextBox>("imageCaptionBox")!;
        caption.Text = "still typing a caption";
        fixture.ChangeOtherProject();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("still typing a caption", caption.Text);
        fixture.ResetCounts();
        var oldPreview = fixture.Preview.Source;
        fixture.Store.SetSlipImage(fixture.Project, original.Slip, Picture(20));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("still typing a caption", caption.Text);
        Assert.NotSame(oldThumbnail, fixture.Thumbnail(Assert.IsType<BoardNoteItem>(fixture.Notes.SelectedItem)));
        Assert.NotSame(oldPreview, fixture.Preview.Source);
        Assert.Equal(2, fixture.Reads);
        Assert.Equal(2, fixture.Decodes);
        fixture.AssertCacheMatchesControls();
        fixture.Window.Close();
        Assert.Equal("still typing a caption", original.Slip.Text);
        Assert.Equal(0, fixture.Cache.Count);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void RefreshPreservesExistingTextAndNewNoteDrafts(bool newNote)
    {
        using var fixture = new Fixture();
        var bucket = fixture.Store.GetActiveBucket()!;
        ZetlSlip? slip = null;
        if (newNote)
        {
            fixture.Window.FindControl<Button>("createNoteButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        else
        {
            slip = fixture.Store.AddSlip(bucket, "before", "manual");
            Dispatcher.UIThread.RunJobs();
            fixture.Notes.SelectedItem = fixture.Notes.Items.Cast<BoardNoteItem>().Single(item => item.Slip.Id == slip.Id);
        }
        fixture.Window.FindControl<TextBox>("noteEditor")!.Text = "unfinished Board draft";
        if (slip is not null) fixture.Store.UpdateSlip(slip, "another writer saved");
        fixture.ChangeOtherProject();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("unfinished Board draft", fixture.Window.FindControl<TextBox>("noteEditor")!.Text);
        if (newNote)
        {
            Assert.Null(fixture.Notes.SelectedItem);
            Assert.DoesNotContain(bucket.Slips, item => item.Text == "unfinished Board draft");
        }
        fixture.Window.Close();
        Assert.Contains(bucket.Slips, item => item.Text == "unfinished Board draft");
        Assert.Equal(0, fixture.Cache.Count);
    }

    [AvaloniaFact]
    public void BrowsingPreviewsKeepsOnlyRealizedThumbnailsAndOnePreview()
    {
        using var fixture = new Fixture();
        var items = fixture.Notes.Items.Cast<BoardNoteItem>().ToArray();
        for (var i = 0; i < 24; i++)
        {
            fixture.Notes.SelectedItem = items[i % items.Length];
            fixture.Layout();
            fixture.AssertCacheMatchesControls();
        }
        var projectBox = fixture.Window.FindControl<ComboBox>("projectBox")!;
        projectBox.SelectedItem = fixture.Other;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, fixture.Cache.Count);
        Assert.Null(fixture.Preview.Source);
        projectBox.SelectedItem = fixture.Project;
        Dispatcher.UIThread.RunJobs();
        fixture.AssertCacheMatchesControls();
    }

    [AvaloniaFact]
    public void DuplicateAssetsShareThumbnailsAcrossRealizedRowsAndRefreshes()
    {
        using var fixture = new Fixture(duplicateAssets: true);
        var first = fixture.Notes.Items.Cast<BoardNoteItem>().First();
        var thumbnail = fixture.ThumbnailControls.First().Source;
        var bucket = fixture.Store.GetActiveBucket()!;
        fixture.ResetCounts();
        var duplicate = fixture.Store.AddImageSlip(fixture.Project, bucket, Picture(0), "copy");
        Dispatcher.UIThread.RunJobs();
        var shared = fixture.Notes.Items.Cast<BoardNoteItem>().Single(item => item.Slip.Id == duplicate.Id);
        Assert.Same(thumbnail, fixture.Thumbnail(shared));
        Assert.All(fixture.ThumbnailControls, image => Assert.Same(thumbnail, image.Source));
        Assert.Equal(0, fixture.Reads);
        Assert.Equal(0, fixture.Decodes);
        fixture.Notes.SelectedItem = shared;
        fixture.ResetCounts();
        fixture.Store.DeleteSlip(bucket, first.Slip.Id);
        Dispatcher.UIThread.RunJobs();

        Assert.Same(thumbnail, fixture.Thumbnail(Assert.IsType<BoardNoteItem>(fixture.Notes.SelectedItem)));
        Assert.Equal(2, fixture.Cache.Count);
        Assert.Equal(0, fixture.Reads);
        Assert.Equal(0, fixture.Decodes);
        fixture.Store.DeleteSlip(bucket, duplicate.Id);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, fixture.Cache.Count);
    }

    [AvaloniaFact]
    public void CloseDetachesImagesAndQueuedOrLaterChangesCannotRepopulateThem()
    {
        using var fixture = new Fixture();
        fixture.ChangeOtherProject();
        fixture.Window.Close();
        fixture.ResetCounts();
        Dispatcher.UIThread.RunJobs();
        fixture.ChangeOtherProject();
        Dispatcher.UIThread.RunJobs();
        fixture.Window.ShowActiveProject();

        Assert.Equal(0, fixture.Reads);
        Assert.Equal(0, fixture.Decodes);
        Assert.Equal(0, fixture.Cache.Count);
        Assert.Equal(0, fixture.Cache.DecodedBytes);
        Assert.Null(fixture.Notes.ItemsSource);
        Assert.Null(fixture.Preview.Source);
    }

    [AvaloniaFact]
    public void MissingAndUndecodableImagesRetryAndCacheIdentityIncludesProjectAndWidth()
    {
        using var fixture = new Fixture();
        var slip = fixture.Project.Buckets.SelectMany(bucket => bucket.Slips).First();
        byte[]? bytes = null;
        var reads = 0;
        using var cache = new ZetlBoardImageCache((_, _) => { reads++; return bytes; }, Decode);
        Assert.Null(cache.Get(fixture.Project, slip, 144));
        Assert.Equal(0, cache.Count);
        bytes = [1, 2, 3];
        Assert.Null(cache.Get(fixture.Project, slip, 144));
        Assert.Equal(0, cache.Count);
        bytes = fixture.Store.ReadImageAsset(fixture.Project, slip);
        var thumbnail = cache.Get(fixture.Project, slip, 144);
        Assert.NotNull(thumbnail);
        Assert.Same(thumbnail, cache.Get(fixture.Project, slip, 144));
        var preview = cache.Get(fixture.Project, slip, 900);
        var other = cache.Get(fixture.Other, slip, 144);
        Assert.NotSame(thumbnail, preview);
        Assert.NotSame(thumbnail, other);
        Assert.Equal(5, reads);
        Assert.Equal(3, cache.Count);
        cache.Retain([thumbnail, preview]);
        Assert.Equal(2, cache.Count);
        cache.Dispose();
        Assert.Equal(0, cache.Count);
        Assert.Null(cache.Get(fixture.Project, slip, 144));
        Assert.Equal(5, reads);
    }

    [AvaloniaFact]
    public void LargeBucketLoadsOnlyRealizedThumbnailsAndReleasesRecycledSources()
    {
        using var fixture = new Fixture(count: 250);
        var rows = fixture.Notes.Items.Cast<BoardNoteItem>().ToArray();
        var preview = fixture.Preview.Source;
        Assert.NotNull(preview);
        Assert.Equal(1, fixture.ReadsBeforeShow);
        Assert.InRange(fixture.Reads, 2, 20);
        Assert.Equal(fixture.Reads, fixture.Decodes);
        fixture.AssertCacheMatchesControls();
        var unseen = rows.First(row => !fixture.ReadIds.Contains(row.Slip.Id));
        var oldControls = fixture.ThumbnailControls;
        fixture.ResetCounts();
        Assert.NotNull(fixture.Thumbnail(unseen));
        Assert.Contains(unseen.Slip.Id, fixture.ReadIds);
        Assert.Same(preview, fixture.Preview.Source);
        foreach (var old in oldControls.Except(fixture.ThumbnailControls)) Assert.Null(old.Source);

        foreach (var index in new[] { 0, 50, 100, 150, 200, 249, 100, 0, 249 })
        {
            Assert.NotNull(fixture.Thumbnail(rows[index]));
            fixture.AssertCacheMatchesControls();
            Assert.InRange(fixture.Cache.Count, 2, 20);
        }
        output.WriteLine($"250 rows: construction reads={fixture.ReadsBeforeShow}, settled cache={fixture.Cache.Count}, realized thumbnails={fixture.ThumbnailControls.Length}");
        var finalControls = fixture.ThumbnailControls;
        fixture.Window.Close();
        Assert.All(finalControls, image => Assert.Null(image.Source));
        Assert.Equal(0, fixture.Cache.Count);
    }

    [AvaloniaFact]
    public void ReplacingAnOffscreenAssetWaitsUntilItsRowIsRealized()
    {
        using var fixture = new Fixture(count: 250);
        var unseen = fixture.Notes.Items.Cast<BoardNoteItem>().First(row => !fixture.ReadIds.Contains(row.Slip.Id));
        var preview = fixture.Preview.Source;
        fixture.ResetCounts();
        fixture.Store.SetSlipImage(fixture.Project, unseen.Slip, Picture(253));
        fixture.Layout();
        Assert.DoesNotContain(unseen.Slip.Id, fixture.ReadIds);
        Assert.Same(preview, fixture.Preview.Source);
        var current = fixture.Notes.Items.Cast<BoardNoteItem>().Single(row => row.Slip.Id == unseen.Slip.Id);
        Assert.NotSame(unseen, current);
        Assert.NotEqual(unseen.ImageSha, current.ImageSha);
        Assert.NotNull(fixture.Thumbnail(current));
        Assert.Contains(unseen.Slip.Id, fixture.ReadIds);
        fixture.AssertCacheMatchesControls();
    }

    [AvaloniaFact]
    public void FailedThumbnailWaitsForRefreshBeforeRetryingARepairedAsset()
    {
        using var fixture = new Fixture(missingThumbnails: true);
        Assert.NotEmpty(fixture.ThumbnailControls);
        Assert.All(fixture.ThumbnailControls, image => Assert.Null(image.Source));
        Assert.Equal(1, fixture.Cache.Count);
        fixture.ResetCounts();
        for (var i = 0; i < 5; i++)
        {
            fixture.Window.Width += 1;
            fixture.Layout();
        }
        Assert.Equal(0, fixture.Reads);
        fixture.MissingThumbnails = false;
        fixture.ChangeOtherProject();
        fixture.Layout();
        Assert.InRange(fixture.Decodes, 1, 20);
        fixture.AssertCacheMatchesControls();
    }

    private static Bitmap Decode(byte[] bytes, int width)
    {
        // Check real encoded bytes before asking the headless renderer for a
        // bitmap: its placeholder decoder can otherwise accept malformed input.
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null) throw new ArgumentException("Not an image.");
        using var stream = new MemoryStream(bytes, writable: false);
        return Bitmap.DecodeToWidth(stream, width);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TempStateFile temp = new();
        private int change;
        public ZetlStateStore Store { get; }
        public ZetlProject Project { get; }
        public ZetlProject Other { get; }
        public BoardWindow Window { get; }
        public ListBox Notes => Window.FindControl<ListBox>("noteList")!;
        public Image Preview => Window.FindControl<Image>("imagePreview")!;
        public ZetlBoardImageCache Cache => (ZetlBoardImageCache)typeof(BoardWindow)
            .GetField("images", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Window)!;
        public int Reads { get; private set; }
        public int Decodes { get; private set; }
        public int ReadsBeforeShow { get; }
        public List<string> ReadIds { get; } = [];
        public bool MissingThumbnails { get; set; }
        public Image[] ThumbnailControls => Notes.GetRealizedContainers()
            .SelectMany(container => container.GetVisualDescendants().OfType<Image>())
            .Where(image => image.DataContext is BoardNoteItem { IsImage: true }).ToArray();

        public void Layout()
        {
            Dispatcher.UIThread.RunJobs();
            Window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }

        public Bitmap? Thumbnail(BoardNoteItem row)
        {
            Notes.ScrollIntoView(row);
            Layout();
            return ThumbnailControls.Single(image => ReferenceEquals(image.DataContext, row)).Source as Bitmap;
        }

        public void AssertCacheMatchesControls()
        {
            var sources = ThumbnailControls.Select(image => image.Source).Append(Preview.Source).OfType<Bitmap>().ToHashSet();
            Assert.Equal(sources.Count, Cache.Count);
            Assert.All(ThumbnailControls, image => Assert.NotNull(image.Source));
        }

        public Fixture(int count = 8, bool duplicateAssets = false, bool missingThumbnails = false)
        {
            MissingThumbnails = missingThumbnails;
            Store = new ZetlStateStore(temp.Path);
            Project = Store.CreateProject("Pictures", ["Inbox"], "Inbox");
            var bucket = Store.GetActiveBucket()!;
            for (var i = 0; i < count; i++)
                Store.AddImageSlip(Project, bucket, Picture(duplicateAssets ? 0 : i), "probe");
            Other = Store.CreateProject("Other", ["Inbox"], "Inbox");
            Store.SetActiveProject(Project.Id);
            Window = new BoardWindow(Store,
                templateStore: new ZetlTemplateStore(Path.Combine(Path.GetDirectoryName(temp.Path)!, "templates")),
                readImage: (project, slip) => { Reads++; ReadIds.Add(slip.Id); return Store.ReadImageAsset(project, slip); },
                decodeImage: (bytes, width) =>
                {
                    Decodes++;
                    if (MissingThumbnails && width == 144) throw new ArgumentException("Temporarily undecodable thumbnail.");
                    return Decode(bytes, width);
                });
            ReadsBeforeShow = Reads;
            Window.ShowActivated = false;
            Window.Show();
            Layout();
        }

        public void ChangeOtherProject() => Store.UpdateProjectName(Other, $"Other {++change}");
        public void ResetCounts() { Reads = Decodes = 0; ReadIds.Clear(); }

        public void Dispose()
        {
            if (Window.IsVisible) Window.Close();
            Dispatcher.UIThread.RunJobs();
            temp.Dispose();
        }
    }

    private static ZetlClipboardImage Picture(int color)
    {
        using var bitmap = new SKBitmap(32, 24);
        bitmap.Erase(new SKColor((byte)(color * 19), 120, 180));
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return new(png.ToArray(), 32, 24);
    }
}
