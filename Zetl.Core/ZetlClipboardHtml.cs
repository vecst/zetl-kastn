using System.Globalization;
using System.Text;

namespace ZETL;

// Windows CF_HTML byte envelopes. No clipboard access or native ownership.
internal static class ZetlClipboardHtml
{
    private const string Prefix = "<html><body><!--StartFragment-->";
    private const string Suffix = "<!--EndFragment--></body></html>";
    private const string HeaderTemplate = "Version:0.9\r\n"
        + "StartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\n"
        + "StartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
    private static readonly int HeaderLength = FormatHeader(0, 0, 0, 0).Length;

    internal static bool TryExtractFragment(
        byte[] clipboardBytes,
        out string? fragment)
    {
        fragment = null;
        if (clipboardBytes.Length == 0)
        {
            return false;
        }

        // CF_HTML offsets are byte offsets into the UTF-8 payload, not string
        // indexes. Read only the ASCII header to locate them, then decode the
        // exact fragment slice so non-ASCII formatting content stays intact.
        var headerLength = Math.Min(clipboardBytes.Length, 4096);
        var header = Encoding.ASCII.GetString(clipboardBytes, 0, headerLength);
        if (TryReadHtmlOffset(header, "StartFragment:", out var start)
            && TryReadHtmlOffset(header, "EndFragment:", out var end)
            && start >= 0
            && end >= start
            && end <= clipboardBytes.Length)
        {
            fragment = Encoding.UTF8.GetString(clipboardBytes, start, end - start);
            return true;
        }

        // A few producers emit missing or unusable offsets but include the
        // standard fragment markers. Keep this fallback byte-safe by finding
        // the ASCII marker bytes before decoding the UTF-8 slice.
        ReadOnlySpan<byte> bytes = clipboardBytes;
        ReadOnlySpan<byte> startMarker = "<!--StartFragment-->"u8;
        ReadOnlySpan<byte> endMarker = "<!--EndFragment-->"u8;
        var markerStart = bytes.IndexOf(startMarker);
        if (markerStart < 0)
        {
            return false;
        }

        markerStart += startMarker.Length;
        var markerEnd = bytes[markerStart..].IndexOf(endMarker);
        if (markerEnd < 0)
        {
            return false;
        }

        fragment = Encoding.UTF8.GetString(bytes.Slice(markerStart, markerEnd));
        return true;
    }

    private static bool TryReadHtmlOffset(
        string header,
        string label,
        out int offset)
    {
        offset = 0;
        var labelIndex = header.IndexOf(label, StringComparison.OrdinalIgnoreCase);
        if (labelIndex < 0)
        {
            return false;
        }

        var index = labelIndex + label.Length;
        while (index < header.Length && char.IsWhiteSpace(header[index]))
        {
            index++;
        }

        var digitStart = index;
        while (index < header.Length && char.IsAsciiDigit(header[index]))
        {
            var digit = header[index] - '0';
            if (offset > (int.MaxValue - digit) / 10)
            {
                return false;
            }

            offset = offset * 10 + digit;
            index++;
        }

        return index > digitStart;
    }

    internal static byte[] EncodeFragment(string fragment)
    {
        // Encode directly into the final envelope. Building html and then
        // header + html would copy the entire fragment into two UTF-16 strings.
        var startFragment = HeaderLength + Prefix.Length;
        var endFragment = checked(startFragment + Encoding.UTF8.GetByteCount(fragment));
        var endHtml = checked(endFragment + Suffix.Length);
        var bytes = new byte[endHtml];
        Encoding.ASCII.GetBytes(FormatHeader(HeaderLength, endHtml, startFragment, endFragment), bytes);
        Encoding.ASCII.GetBytes(Prefix, bytes.AsSpan(HeaderLength));
        Encoding.UTF8.GetBytes(fragment, bytes.AsSpan(startFragment));
        Encoding.ASCII.GetBytes(Suffix, bytes.AsSpan(endFragment));
        return bytes;
    }

    private static string FormatHeader(int startHtml, int endHtml, int startFragment, int endFragment) =>
        string.Format(CultureInfo.InvariantCulture, HeaderTemplate, startHtml, endHtml, startFragment, endFragment);
}
