using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace ZETL;

// UI-thread ownership follows realized containers, including the list's small
// virtualization buffer. Clear recycled sources before releasing their bitmaps.
internal sealed class ZetlBoardThumbnailViewport(ListBox list, Image preview, ZetlBoardImageCache cache)
{
    private HashSet<Image> thumbnails = [];
    private readonly Dictionary<Image, (string Project, string? Path, string? Sha)> failed = [];

    public void Refresh(ZetlProject? project)
    {
        var visible = list.GetRealizedContainers()
            .SelectMany(container => container.GetVisualDescendants().OfType<Image>())
            .Where(image => image.DataContext is BoardNoteItem { IsImage: true })
            .ToHashSet();
        foreach (var image in thumbnails.Except(visible))
        {
            image.Source = null;
            failed.Remove(image);
        }
        thumbnails = visible;
        foreach (var image in thumbnails)
        {
            var row = (BoardNoteItem)image.DataContext!;
            if (project is null) { image.Source = null; continue; }
            var key = (project.Id, row.ImagePath, row.ImageSha);
            if (failed.TryGetValue(image, out var previous) && previous == key) continue;
            image.Source = cache.Get(project, row.Slip, 144);
            if (image.Source is null) failed[image] = key;
            else failed.Remove(image);
        }
        Retain();
    }

    public void SetPreview(ZetlProject? project, ZetlSlip? slip)
    {
        preview.Source = project is not null && slip is not null ? cache.Get(project, slip, 900) : null;
        Retain();
    }

    private void Retain() => cache.Retain(thumbnails.Select(image => image.Source as Bitmap).Append(preview.Source as Bitmap));

    // A store refresh or returning to a row can retry a repaired asset. A failed
    // thumbnail must not trigger repeated file reads on every layout pass.
    public void RetryMissing() => failed.Clear();

    public void Clear()
    {
        foreach (var image in thumbnails) image.Source = null;
        thumbnails.Clear();
        failed.Clear();
        preview.Source = null;
        cache.Clear();
    }
}
