using Avalonia.Media.Imaging;

namespace ZETL;

// UI-thread bitmap owner scoped to realized Board thumbnails and the selected preview.
// Asset files are content-addressed; captions/revisions do not change image identity.
internal sealed class ZetlBoardImageCache(
    Func<ZetlProject, ZetlSlip, byte[]?> read,
    Func<byte[], int, Bitmap> decode) : IDisposable
{
    private readonly record struct Key(string Project, string Path, string Sha, int Width);
    private readonly Dictionary<Key, Bitmap> images = [];
    private bool disposed;

    internal int Count => images.Count;
    internal long DecodedBytes => images.Values.Sum(image => (long)image.PixelSize.Width * image.PixelSize.Height * 4);

    public Bitmap? Get(ZetlProject project, ZetlSlip slip, int width)
    {
        if (disposed || !slip.IsImage || slip.Image is not { } asset) return null;
        var key = new Key(project.Id, asset.RelativePath, asset.Sha256, width);
        if (images.TryGetValue(key, out var cached)) return cached;
        if (read(project, slip) is not { } bytes) return null;
        try
        {
            var bitmap = decode(bytes, width);
            images.Add(key, bitmap);
            return bitmap;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
            // Do not retain failures: a repaired/missing asset can be retried.
            return null;
        }
    }

    // Call after controls have switched to their new sources. No idle history or
    // encoded bytes are retained; only realized thumbnails and one preview stay live.
    public void Retain(IEnumerable<Bitmap?> used)
    {
        var retained = new HashSet<Bitmap>(used.OfType<Bitmap>());
        foreach (var pair in images.ToArray())
        {
            if (retained.Contains(pair.Value)) continue;
            images.Remove(pair.Key);
            pair.Value.Dispose();
        }
    }

    public void Clear()
    {
        foreach (var bitmap in images.Values) bitmap.Dispose();
        images.Clear();
    }

    public void Dispose()
    {
        disposed = true;
        Clear();
    }
}
