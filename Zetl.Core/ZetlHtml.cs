using System.Text;

namespace ZETL;

// HTML escaping shared by the Markdown and view renderers.
internal static class ZetlHtml
{
    public static string Escape(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    public static string EscapeAttribute(string text) =>
        Escape(text).Replace("\"", "&quot;");

    // Append escaped segments directly into a renderer's buffer. The string
    // helpers keep their existing contract for callers that need a string.
    public static void AppendEscaped(StringBuilder output, string text, bool attribute = false)
    {
        var remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            var index = remaining.IndexOfAny(attribute ? "&<>\"" : "&<>");
            if (index < 0) { output.Append(remaining); return; }
            output.Append(remaining[..index]);
            output.Append(remaining[index] switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                _ => "&quot;"
            });
            remaining = remaining[(index + 1)..];
        }
    }
}
