using System.Text;
using ZETL.Contracts;

namespace ZETL;

/// <summary>
/// The shared plain-text tree vocabulary: tab-indented bucket headings and slip
/// bodies at a bucket's nesting depth. Zetl's quick Compile, Kastn's viewer
/// text, and the Formatted/Plain views all speak this one format, so an indent
/// or depth change can never make them drift apart.
/// </summary>
internal static class ZetlTreeText
{
    public static string IndentedLine(string text, int depth) =>
        $"{new string('\t', Math.Max(0, depth))}{text.Trim()}";

    public static string IndentedText(string text, int depth)
    {
        var output = new StringBuilder(text.Length);
        AppendIndentedText(output, text, depth);
        return output.ToString();
    }

    // Compose and document views share document assembly. Append note lines to
    // one buffer instead of allocating split arrays and an indented string per note.
    public static string Formatted(string title,
        IEnumerable<(string Heading, int Depth, IEnumerable<string> Texts)> groups)
    {
        var output = new StringBuilder().AppendLine(title.Trim()).AppendLine();
        foreach (var (heading, depth, texts) in groups)
        {
            if (heading.Length > 0) output.AppendLine(IndentedLine(heading, depth));
            foreach (var text in texts)
            {
                AppendIndentedText(output, text, depth + 1);
                output.AppendLine();
            }
            output.AppendLine();
        }
        // Trim before materializing the final string. Chunk spans avoid a second
        // document-sized string or repeatedly walking StringBuilder's chunk chain.
        var length = 0;
        var offset = 0;
        foreach (var chunk in output.GetChunks())
        {
            var trimmed = chunk.Span.TrimEnd();
            if (!trimmed.IsEmpty) length = offset + trimmed.Length;
            offset += chunk.Length;
        }
        output.Length = length;
        return output.ToString();
    }

    private static void AppendIndentedText(StringBuilder output, string text, int depth)
    {
        var first = true;
        foreach (var line in text.ReplaceLineEndings("\n").AsSpan().EnumerateLines())
        {
            if (!first) output.AppendLine();
            output.Append('\t', Math.Max(0, depth)).Append(line.TrimEnd());
            first = false;
        }
    }

    public static int BucketDepth(
        ZetlBucketSnapshot bucket,
        IReadOnlyList<ZetlBucketSnapshot> allBuckets) =>
        Depth(bucket.ParentBucketId, allBuckets.Count,
            id => allBuckets.FirstOrDefault(item => item.Id == id)?.ParentBucketId);

    public static int BucketDepth(
        ZetlBucketSnapshot bucket,
        Dictionary<string, ZetlBucketSnapshot> bucketsById) =>
        Depth(bucket.ParentBucketId, bucketsById.Count,
            id => bucketsById.TryGetValue(id, out var parent) ? parent.ParentBucketId : null);

    public static int BucketDepth(ZetlBucket bucket, IReadOnlyList<ZetlBucket> allBuckets) =>
        Depth(bucket.ParentBucketId, allBuckets.Count,
            id => allBuckets.FirstOrDefault(item => item.Id == id)?.ParentBucketId);

    // Walk to the root, capped at the bucket count so a corrupt parent cycle
    // terminates instead of hanging.
    private static int Depth(string? parentId, int bucketCount, Func<string, string?> parentOf)
    {
        var depth = 0;
        while (parentId is not null && depth < bucketCount)
        {
            depth++;
            parentId = parentOf(parentId);
        }

        return depth;
    }
}
