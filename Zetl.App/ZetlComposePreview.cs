namespace ZETL;

// Bound text-box shaping/layout, not the compiled result. Small output retains
// the original string without a copy.
internal readonly record struct ZetlComposePreview(string Text, int FullLength)
{
    internal const int MaxCharacters = 16_384;
    internal const int MaxLines = 200;
    public bool IsLimited => Text.Length < FullLength;

    public static ZetlComposePreview Create(string text)
    {
        var end = Math.Min(text.Length, MaxCharacters);
        var lines = 1;
        for (var i = 0; i < end; i++)
        {
            if (text[i] is not ('\r' or '\n')) continue;
            if (lines++ == MaxLines) { end = i; break; }
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
        }
        // Keep the prefix valid UTF-16 and do not leave half of a CRLF pair.
        if (end > 0 && end < text.Length
            && ((char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
                || (text[end - 1] == '\r' && text[end] == '\n'))) end--;
        return new(end == text.Length ? text : text[..end], text.Length);
    }
}
