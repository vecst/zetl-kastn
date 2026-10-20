using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using ZETL;
using ZETL.Tools;

// Disposable real stores/assets, actual app windows, Skia decoding/rendering.
// No production host, keyboard hook, clipboard, IPC or user-profile access.
internal static class Entry
{
    internal static int[] Counts = [250, 1000, 5000];
    internal static int[] ImageCounts = [25, 100, 250];
    internal static int Repetitions = 3;
    internal static bool Native;
    internal static bool BoardOnly;
    internal static bool ScrollImages;
    internal static bool ExpandPreview;
    internal static bool Screenshots;
    internal static bool CompareFormatters;
    internal static bool MarkdownStages;
    internal static bool HtmlAssembly;
    internal static bool HtmlPreparation;
    internal static bool ParserStages;
    internal static bool ClassificationStages;
    internal static string Output = "artifacts/measurements/board-compose-loads.json";

    [STAThread]
    public static int Main(string[] args)
    {
        string? Value(string prefix) => args.FirstOrDefault(arg => arg.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];
        if (Value("--counts=") is { } counts) Counts = counts.Split(',').Select(int.Parse).ToArray();
        if (Value("--image-counts=") is { } images) ImageCounts = images.Split(',').Select(int.Parse).ToArray();
        if (Value("--repetitions=") is { } repetitions) Repetitions = int.Parse(repetitions);
        if (Value("--output=") is { } output) Output = output;
        Native = args.Contains("--native");
        BoardOnly = args.Contains("--board-only");
        ScrollImages = args.Contains("--scroll-images");
        ExpandPreview = args.Contains("--expand-preview");
        Screenshots = args.Contains("--screenshots");
        CompareFormatters = args.Contains("--compare-formatters");
        MarkdownStages = args.Contains("--markdown-stages");
        HtmlAssembly = args.Contains("--html-assembly");
        HtmlPreparation = args.Contains("--html-preparation");
        ParserStages = args.Contains("--parser-stages");
        ClassificationStages = args.Contains("--classification-stages");
        if (Counts.Length == 0 || Counts.Any(count => count is < 1 or > 10000)
            || ImageCounts.Any(count => count is < 1 or > 1000) || Repetitions is < 1 or > 5)
            throw new ArgumentException("Use 1-10000 slips, 1-1000 images and 1-5 repetitions.");
        var builder = AppBuilder.Configure<LoadApp>();
        builder = Native
            ? builder.UsePlatformDetect().With(ZETL.Program.CreateWindowsOptions())
            : builder.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseSkia();
        return builder.WithInterFont().StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
    }
}

public sealed class LoadApp : ZETL.App
{
    private readonly List<Sample> samples = [];
    private readonly List<ParserShapeSample> parserShapes = [];
    private static readonly FieldInfo ImagesField = typeof(BoardWindow).GetField("images", BindingFlags.Instance | BindingFlags.NonPublic)!;

    public override void OnFrameworkInitializationCompleted()
    {
        Dispatcher.UIThread.Post(async () =>
        {
            var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "ZetlBoardComposeLoadProbe"));
            var directory = Path.Combine(root, Guid.NewGuid().ToString("N"));
            var code = 0;
            try { await Run(directory); }
            catch (Exception exception) { Console.Error.WriteLine(exception); code = 1; }
            finally
            {
                Save();
                var cleanup = Path.GetFullPath(directory);
                if (!cleanup.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Cleanup escaped the disposable probe directory.");
                if (Directory.Exists(cleanup)) Directory.Delete(cleanup, recursive: true);
                ((IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!).Shutdown(code);
            }
        });
    }

    private async Task Run(string directory)
    {
        Console.WriteLine($"Board/Compose load probe: {(Entry.Native ? "native" : "headless offscreen")} Skia, {Entry.Repetitions} samples, data seeding excluded.");
        var warmup = Fixture.Text(Path.Combine(directory, "warmup"), 10, 1);
        if (Entry.CompareFormatters || Entry.HtmlAssembly || Entry.HtmlPreparation || Entry.ParserStages || Entry.ClassificationStages) CoreSamples(warmup, 0);
        await WindowSample(warmup, "Board", 0);
        if (!Entry.BoardOnly) await WindowSample(warmup, "Compose", 0);
        samples.Clear();
        parserShapes.Clear();
        foreach (var count in Entry.Counts)
            await Case(Fixture.Text(Path.Combine(directory, $"text-{count}"), count, 1));
        await Case(Fixture.Text(Path.Combine(directory, "many-buckets"), Entry.Counts.Max(), 50));
        await Case(Fixture.Text(Path.Combine(directory, "long-text"), 250, 1, 4096));
        if (Entry.MarkdownStages || Entry.HtmlAssembly || Entry.HtmlPreparation || Entry.ParserStages || Entry.ClassificationStages) await Case(Fixture.Markdown(Path.Combine(directory, "markdown"), Entry.Counts.Max()));
        if (Entry.ClassificationStages) await Case(Fixture.IndentedMarkdown(Path.Combine(directory, "indented-markdown"), Entry.Counts.Max()));
        foreach (var count in Entry.ImageCounts)
        {
            Console.WriteLine($"Seeding {count} distinct 1024x576 images...");
            await Case(Fixture.Images(Path.Combine(directory, $"images-{count}"), count));
        }
        if (Entry.ImageCounts.Length > 0)
            await Case(Fixture.Images(Path.Combine(directory, "duplicate-images"), Entry.ImageCounts.Max(), duplicates: true));
        Console.WriteLine($"Saved {samples.Count} phase samples to {Path.GetFullPath(Entry.Output)}");
    }

    private async Task Case(Fixture fixture)
    {
        Console.WriteLine($"Measuring {fixture.Name}: {fixture.Count} slips, {fixture.BucketCount} buckets.");
        for (var repetition = 1; repetition <= Entry.Repetitions; repetition++)
        {
            if (!Entry.BoardOnly) CoreSamples(fixture, repetition);
            await WindowSample(fixture, "Board", repetition);
            if (!Entry.BoardOnly) await WindowSample(fixture, "Compose", repetition);
            if (!Entry.BoardOnly && fixture.Name == "text" && fixture.Count == Entry.Counts.Max())
            {
                await WindowSample(fixture, "Compose selection hidden", repetition);
                await WindowSample(fixture, "Compose preview empty", repetition);
                if (Entry.ExpandPreview) await WindowSample(fixture, "Compose full preview", repetition);
            }
            Save();
            Console.WriteLine($"  sample {repetition}/{Entry.Repetitions} complete");
        }
    }

    private void CoreSamples(Fixture fixture, int repetition)
    {
        IReadOnlyList<SlipDisplayItem> selected = [];
        Record(fixture, "Core", repetition, "Enumerate", () => selected = fixture.Store.GetSlipDisplayItems(fixture.Project));
        if (Entry.CompareFormatters)
        {
            Pair("Formatted text", () => ComposeFormatterBaseline.PlainText(fixture.Project, selected),
                () => ZetlComposeOutput.PlainText(fixture.Project, selected));
            Pair("Formatted HTML", () => ComposeFormatterBaseline.Html(fixture.Project, selected),
                () => ZetlComposeOutput.Html(fixture.Project, selected));
            var subset = selected.Take(10).ToArray();
            Pair("Subset HTML", () => ComposeFormatterBaseline.Html(fixture.Project, subset),
                () => ZetlComposeOutput.Html(fixture.Project, subset));
            if (subset.Length > 0 && fixture.Name == "text")
            {
                var first = subset[0].Slip;
                var original = first.Text;
                try
                {
                    first.Text += $" [[{selected[^1].Slip.Id}|unselected target]] [[missing|missing target]]";
                    Pair("Subset linked HTML", () => ComposeFormatterBaseline.Html(fixture.Project, subset),
                        () => ZetlComposeOutput.Html(fixture.Project, subset));
                }
                finally { first.Text = original; }
            }
        }
        else
        {
            Record(fixture, "Core", repetition, "Formatted text", () => _ = ZetlComposeOutput.PlainText(fixture.Project, selected));
            Record(fixture, "Core", repetition, "Formatted HTML", () => _ = ZetlComposeOutput.Html(fixture.Project, selected));
        }
        Record(fixture, "Core", repetition, "TSV text", () => _ = ZetlComposeOutput.Tsv(selected, 5));
        if (Entry.HtmlAssembly || Entry.HtmlPreparation)
        {
            // Snapshot creation stays outside the assembly-only intervals.
            var snapshot = ZetlProjectSnapshotMapper.ToSnapshot(fixture.Project);
            var view = new ZetlViewDocument { Id = "html-assembly", Name = "HTML", Kind = ZetlViewKinds.Html };
            if (Entry.HtmlAssembly)
            {
                Pair("HTML body assembly", () => HtmlAssemblyBaseline.RenderHtmlBody(snapshot, snapshot.Slips, view),
                    () => ZetlViewRenderer.RenderHtmlBody(snapshot, snapshot.Slips, view));
                Pair("HTML document assembly", () => HtmlAssemblyBaseline.Render(snapshot, snapshot.Slips, view),
                    () => ZetlViewRenderer.Render(snapshot, snapshot.Slips, view));
                Pair("Compose HTML assembly", () => HtmlAssemblyBaseline.ComposeHtml(fixture.Project, selected),
                    () => ZetlComposeOutput.Html(fixture.Project, selected));
            }
            if (Entry.HtmlPreparation)
                HtmlPreparationStages.Run(snapshot, view, (phase, action) => Record(fixture, "Core", repetition, phase, action));
        }
        if (Entry.MarkdownStages && selected.Count > 0)
            MarkdownAllocationStages.Run(selected.Select(item => item.Slip.Text).ToArray(),
                (phase, action) => Record(fixture, "Core", repetition, phase, action));
        if (Entry.ParserStages && selected.Count > 0)
        {
            var roots = MarkdownParserStages.Run(selected.Select(item => item.Slip.Text).ToArray(),
                (phase, action) => Record(fixture, "Core", repetition, phase, action));
            parserShapes.Add(new(fixture.Name, fixture.Count, repetition, roots.SingleBlock, roots.MultipleBlocks));
        }
        if (Entry.ClassificationStages && selected.Count > 0)
            MarkdownClassificationStages.Run(selected.Select(item => item.Slip.Text).ToArray(),
                (phase, action) => Record(fixture, "Core", repetition, phase, action));

        void Pair(string phase, Func<string> before, Func<string> after)
        {
            string previous = "", current = "";
            void Before() => Record(fixture, "Core", repetition, phase + " before", () => previous = before());
            void After() => Record(fixture, "Core", repetition, phase, () => current = after());
            if (repetition % 2 == 1) { Before(); After(); }
            else { After(); Before(); }
            if (!string.Equals(previous, current, StringComparison.Ordinal))
                throw new InvalidOperationException($"Formatter output changed: {fixture.Name}, {fixture.Count}, {phase}.");
        }
    }

    private async Task WindowSample(Fixture fixture, string view, int repetition)
    {
        Collect();
        Window window = null!;
        fixture.ResetCounters();
        Record(fixture, view, repetition, "Construct", () =>
            window = view == "Board"
                ? new BoardWindow(fixture.Store,
                    templateStore: new ZetlTemplateStore(Path.Combine(fixture.Directory, "templates")),
                    readImage: fixture.ReadImage, decodeImage: fixture.DecodeImage)
                : new CompileWindow(fixture.Store, fixture.Project));
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        if (view == "Compose selection hidden") window.FindControl<ListBox>("selectionHost")!.IsVisible = false;
        if (view == "Compose preview empty") window.FindControl<TextBox>("previewBox")!.Text = "";
        if (view == "Compose full preview") Click(window, "fullPreviewButton");
        try
        {
            await RecordFrames(fixture, window, view, repetition, "Show and layout", () => window.Show());
            if (!Entry.Native)
            {
                using var frame = window.GetLastRenderedFrame();
                if (frame is null) throw new InvalidOperationException("No rendered Skia frame; this probe must not use the dummy headless renderer.");
                if (Entry.Screenshots && repetition == 1
                    && (fixture.Name is "text" or "long-text") && (view is "Compose" or "Compose full preview"))
                {
                    var directory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Entry.Output))!,
                        Path.GetFileNameWithoutExtension(Entry.Output) + "-screenshots");
                    Directory.CreateDirectory(directory);
                    frame.Save(Path.Combine(directory, $"{fixture.Name}-{fixture.Count}-{view.Replace(' ', '-')}.png"));
                }
            }
            if (view == "Board")
            {
                fixture.Store.UpdateProjectName(fixture.Other, $"Other {repetition}");
                await RecordFrames(fixture, window, view, repetition, "Unrelated refresh", () => { });
                if (Entry.ScrollImages && fixture.Name is "images" or "duplicate-images")
                {
                    var list = window.FindControl<ListBox>("noteList")!;
                    foreach (var (label, index) in new[] { ("middle", fixture.Count / 2), ("start", 0), ("end", fixture.Count - 1) })
                        await RecordFrames(fixture, window, view, repetition, $"Scroll {label}", () => list.ScrollIntoView(index));
                }
            }
            if (view == "Compose")
            {
                Record(fixture, view, repetition, "Select none", () => Click(window, "selectNoneButton"), window);
                await RecordFrames(fixture, window, view, repetition, "Empty preview layout", () => { });
                Record(fixture, view, repetition, "Select all", () => Click(window, "selectAllButton"), window);
                await RecordFrames(fixture, window, view, repetition, "Full preview layout", () => { });
                Record(fixture, view, repetition, "Session filter", () => window.FindControl<CheckBox>("sessionOnlyCheck")!.IsChecked = true, window);
                await RecordFrames(fixture, window, view, repetition, "Filtered layout", () => { });
            }
        }
        finally
        {
            Record(fixture, view, repetition, "Close", window.Close, window);
            Dispatcher.UIThread.RunJobs();
            if (window is BoardWindow board && Cache(board).Count != 0)
                throw new InvalidOperationException("Board retained image cache entries after close.");
        }
    }

    private void Record(Fixture fixture, string view, int repetition, string phase, Action action, Window? window = null)
    {
        fixture.ResetCounters();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var started = Stopwatch.GetTimestamp();
        action();
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Add(fixture, window, view, repetition, phase, elapsed, allocated);
    }

    private async Task RecordFrames(Fixture fixture, Window window, string view, int repetition, string phase, Action action)
    {
        fixture.ResetCounters();
        var thread = Environment.CurrentManagedThreadId;
        var before = GC.GetAllocatedBytesForCurrentThread();
        var started = Stopwatch.GetTimestamp();
        action();
        if (Entry.Native)
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.RequestAnimationFrame(_ => window.RequestAnimationFrame(_ => ready.TrySetResult()));
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        else
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
            Dispatcher.UIThread.RunJobs();
        }
        if (Environment.CurrentManagedThreadId != thread) throw new InvalidOperationException("Allocation interval crossed UI threads.");
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Add(fixture, window, view, repetition, phase, elapsed, allocated);
        if (window is BoardWindow board)
        {
            var thumbnails = board.FindControl<ListBox>("noteList")!.GetRealizedContainers()
                .SelectMany(container => container.GetVisualDescendants().OfType<Image>())
                .Where(image => image.DataContext is BoardNoteItem { IsImage: true }).ToArray();
            if (thumbnails.Any(image => image.Source is null) || Cache(board).Count > thumbnails.Length + 1)
                throw new InvalidOperationException("Board thumbnails did not load or the cache exceeded realized rows plus the selected preview.");
        }
    }

    private void Add(Fixture fixture, Window? window, string view, int repetition, string phase, double milliseconds, long allocated)
    {
        var board = window as BoardWindow;
        var notes = board?.FindControl<ListBox>("noteList");
        var selections = window?.FindControl<ListBox>("selectionHost");
        using var process = Process.GetCurrentProcess();
        samples.Add(new(fixture.Name, fixture.Count, fixture.BucketCount, view, repetition, phase,
            milliseconds, allocated, fixture.Reads, fixture.Decodes, fixture.ReadMilliseconds, fixture.DecodeMilliseconds,
            (notes ?? selections)?.ItemCount ?? 0, (notes ?? selections)?.GetRealizedContainers().Count() ?? 0,
            selections?.GetVisualDescendants().OfType<CheckBox>().Count() ?? 0,
            board is null ? 0 : Cache(board).Count, board is null ? 0 : Cache(board).DecodedBytes,
            window?.FindControl<TextBox>("previewBox")?.Text?.Length ?? 0,
            process.WorkingSet64, process.PrivateMemorySize64));
    }

    private void Save()
    {
        var path = Path.GetFullPath(Entry.Output);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            Backend = Entry.Native ? "native platform Skia (Win32 software rendering)" : "headless offscreen Skia (real decoding/rendering)",
            Configuration =
#if DEBUG
                "Debug",
#else
                "Release",
#endif
            Runtime = RuntimeInformation.FrameworkDescription,
            OS = RuntimeInformation.OSDescription,
            UIThreadAllocationOnly = true,
            Entry.Counts, Entry.ImageCounts, Entry.Repetitions, Entry.BoardOnly, Entry.ScrollImages, Entry.ExpandPreview, Entry.CompareFormatters, Entry.MarkdownStages, Entry.HtmlAssembly, Entry.HtmlPreparation, Entry.ParserStages, Entry.ClassificationStages,
            ComposePreviewCharacterBudget = ZetlComposePreview.MaxCharacters,
            ComposePreviewLineBudget = ZetlComposePreview.MaxLines,
            Warmup = Entry.BoardOnly ? "10 text slips; one Board; excluded" : "10 text slips; one Board and one Compose; excluded",
            Samples = samples,
            ParserShapes = parserShapes
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void Click(Window window, string name) => window.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static ZetlBoardImageCache Cache(BoardWindow board) => (ZetlBoardImageCache)ImagesField.GetValue(board)!;
    private static void Collect() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
}

internal sealed record ParserShapeSample(string Scenario, int Slips, int Repetition, int SingleBlock, int MultipleBlocks);

internal sealed record Sample(string Scenario, int Slips, int Buckets, string View, int Repetition, string Phase,
    double Milliseconds, long UIAllocatedBytes, int ImageReads, int ImageDecodes, double ImageReadMilliseconds,
    double ImageDecodeMilliseconds, int Rows, int RealizedRows, int CheckBoxes, int Bitmaps, long EstimatedBitmapBytes,
    int PreviewChars, long WorkingSetBytes, long PrivateBytes);

internal sealed class Fixture
{
    public required string Directory { get; init; }
    public required string Name { get; init; }
    public required int Count { get; init; }
    public required int BucketCount { get; init; }
    public required ZetlStateStore Store { get; init; }
    public required ZetlProject Project { get; init; }
    public required ZetlProject Other { get; init; }
    public int Reads { get; private set; }
    public int Decodes { get; private set; }
    public double ReadMilliseconds { get; private set; }
    public double DecodeMilliseconds { get; private set; }

    public static Fixture Text(string directory, int count, int buckets, int characters = 100)
    {
        var fixture = Create(directory, buckets > 1 ? "many-buckets" : characters > 100 ? "long-text" : "text", count, buckets);
        var targets = fixture.Project.Buckets.Where(bucket => bucket.Name.StartsWith("Bucket ", StringComparison.Ordinal)).ToArray();
        foreach (var bucket in targets.Select((bucket, index) => (bucket, index)))
        {
            var texts = Enumerable.Range(0, count).Where(index => index % buckets == bucket.index)
                .Select(index => $"Slip {index:D5}: " + new string((char)('a' + index % 20), characters) + ".\nSecond line of captured text.");
            var slips = fixture.Store.AddSlips(bucket.bucket, texts, "load-probe");
            foreach (var slip in slips.Where((_, index) => index % 2 == 0)) slip.SessionId = "previous-session";
        }
        return fixture;
    }

    public static Fixture Markdown(string directory, int count)
    {
        var fixture = Create(directory, "markdown", count, 1);
        fixture.Store.AddSlips(fixture.Store.GetActiveBucket()!, MarkdownAllocationStages.Corpus(count), "load-probe");
        return fixture;
    }

    public static Fixture IndentedMarkdown(string directory, int count)
    {
        var fixture = Create(directory, "indented-markdown", count, 1);
        fixture.Store.AddSlips(fixture.Store.GetActiveBucket()!, MarkdownClassificationStages.IndentedCorpus(count), "load-probe");
        return fixture;
    }

    public static Fixture Images(string directory, int count, bool duplicates = false)
    {
        var fixture = Create(directory, duplicates ? "duplicate-images" : "images", count, 1);
        var bucket = fixture.Store.GetActiveBucket()!;
        for (var index = 0; index < count; index++)
        {
            using var bitmap = new SKBitmap(1024, 576);
            var seed = duplicates ? 0 : index;
            bitmap.Erase(new SKColor((byte)seed, (byte)(seed >> 8), 140));
            using var image = SKImage.FromBitmap(bitmap);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            fixture.Store.AddImageSlip(fixture.Project, bucket, new(png.ToArray(), 1024, 576), "load-probe", caption: $"Image {index}");
        }
        return fixture;
    }

    private static Fixture Create(string directory, string name, int count, int buckets)
    {
        var store = new ZetlStateStore(Path.Combine(directory, "state.json"), "load-probe");
        var project = store.CreateProject("Load probe", Enumerable.Range(0, buckets).Select(index => $"Bucket {index}"), "Bucket 0");
        var other = store.CreateProject("Other", ["Inbox"], "Inbox");
        store.SetActiveProject(project.Id);
        return new() { Directory = directory, Name = name, Count = count, BucketCount = buckets, Store = store, Project = project, Other = other };
    }

    public byte[]? ReadImage(ZetlProject project, ZetlSlip slip)
    {
        Reads++;
        var started = Stopwatch.GetTimestamp();
        var bytes = Store.ReadImageAsset(project, slip);
        ReadMilliseconds += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return bytes;
    }

    public Bitmap DecodeImage(byte[] bytes, int width)
    {
        Decodes++;
        var started = Stopwatch.GetTimestamp();
        using var stream = new MemoryStream(bytes, writable: false);
        var bitmap = Bitmap.DecodeToWidth(stream, width);
        DecodeMilliseconds += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return bitmap;
    }

    public void ResetCounters() { Reads = Decodes = 0; ReadMilliseconds = DecodeMilliseconds = 0; }
}
