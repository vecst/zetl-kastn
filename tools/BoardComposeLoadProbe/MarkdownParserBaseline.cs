namespace ZETL.Tools;

// Frozen block/inline parser from cleanup checkpoint 850b302. AST types and
// wiki-token decoding remain shared; emission and style preparation are outside
// this baseline. Compiled only by the diagnostic probe and tests.
internal static class MarkdownParserBaseline
{
    public static IReadOnlyList<ZetlInline> ParseInlines(string text) =>
        ParseInlines(text ?? "", 0, (text ?? "").Length);

    private static IReadOnlyList<ZetlInline> ParseInlines(string s, int start, int end)
    {
        var result = new List<ZetlInline>();
        var textStart = start;
        var i = start;

        void FlushText(int upto)
        {
            if (upto > textStart)
            {
                result.Add(new ZetlTextRun(s[textStart..upto]));
            }
        }

        while (i < end)
        {
            var c = s[i];

            // Inline code: literal, no nested parsing.
            if (c == '`')
            {
                var close = s.IndexOf('`', i + 1);
                if (close >= 0 && close < end && close > i + 1)
                {
                    FlushText(i);
                    result.Add(new ZetlCodeRun(s[(i + 1)..close]));
                    i = close + 1;
                    textStart = i;
                    continue;
                }
            }
            // Wiki-link: [[targetId|cachedTitle]].
            else if (c == '[' && i + 1 < end && s[i + 1] == '[')
            {
                var close = s.IndexOf("]]", i + 2, StringComparison.Ordinal);
                if (close >= 0 && close < end)
                {
                    var sep = s.IndexOf('|', i + 2, close - i - 2);
                    if (sep > i + 2)
                    {
                        var targetId = s[(i + 2)..sep].Trim();
                        var cachedTitle = s[(sep + 1)..close].Trim();
                        if (targetId.Length > 0)
                        {
                            FlushText(i);
                            result.Add(new ZetlWikiLink(targetId, cachedTitle.Length == 0 ? "Untitled" : cachedTitle));
                            i = close + 2;
                            textStart = i;
                            continue;
                        }
                    }
                }
            }
            // Link: [text](url). Bracket text is parsed; the URL is literal.
            else if (c == '[')
            {
                var closeBracket = s.IndexOf(']', i + 1);
                if (closeBracket > i + 1
                    && closeBracket + 1 < end
                    && s[closeBracket + 1] == '(')
                {
                    var closeParen = s.IndexOf(')', closeBracket + 2);
                    if (closeParen >= 0 && closeParen < end)
                    {
                        FlushText(i);
                        var children = ParseInlines(s, i + 1, closeBracket);
                        var url = s[(closeBracket + 2)..closeParen].Trim();
                        result.Add(new ZetlLink(url, children));
                        i = closeParen + 1;
                        textStart = i;
                        continue;
                    }
                }
            }
            // Emphasis: ** bold **, * italic *, ~~ strike ~~.
            else if (c == '*' || c == '~')
            {
                var doubled = i + 1 < end && s[i + 1] == c;
                var kind = c == '*'
                    ? doubled ? "bold" : "italic"
                    : doubled ? "strike" : null;
                if (kind is not null)
                {
                    var width = doubled ? 2 : 1;
                    var close = IndexOf(s, c, width, i + width, end);
                    // A doubled marker opened by a run of three is the canonical
                    // bold+italic emission (`***text***`): the outer pair must close
                    // at the END of the closing run, so the run's remaining single
                    // marker stays inside the children and closes the inner style.
                    if (close > i + width && doubled && i + 2 < end && s[i + 2] == c)
                    {
                        while (close + width < end && s[close + width] == c)
                        {
                            close++;
                        }
                    }

                    if (close > i + width)
                    {
                        FlushText(i);
                        result.Add(new ZetlEmphasis(kind, ParseInlines(s, i + width, close)));
                        i = close + width;
                        textStart = i;
                        continue;
                    }
                }
            }

            i++;
        }

        FlushText(end);
        return result;
    }

    // Find the next run of `width` copies of `delimiter` within [from, end).
    private static int IndexOf(string s, char delimiter, int width, int from, int end)
    {
        for (var i = from; i + width <= end; i++)
        {
            var match = true;
            for (var j = 0; j < width; j++)
            {
                if (s[i + j] != delimiter)
                {
                    match = false;
                    break;
                }
            }

            // A single-char delimiter must not be the start of a doubled one
            // (so the closing `*` of italic is not the first `*` of a later `**`).
            if (match && width == 1 && i + 1 < end && s[i + 1] == delimiter)
            {
                i++;
                continue;
            }

            if (match)
            {
                return i;
            }
        }

        return -1;
    }

    public static IReadOnlyList<ZetlBlock> ParseBlocks(string text)
    {
        var blocks = new List<ZetlBlock>();
        var lines = (text ?? "").ReplaceLineEndings("\n").Split('\n');

        List<IReadOnlyList<ZetlInline>>? paragraph = null;
        List<IReadOnlyList<ZetlInline>>? quote = null;
        string? listKind = null;
        List<ZetlListItem>? items = null;
        var listStart = 1;
        List<string>? code = null;
        var codeLanguage = "";

        void FlushParagraph()
        {
            if (paragraph is { Count: > 0 })
            {
                blocks.Add(new ZetlParagraphBlock(paragraph));
            }

            paragraph = null;
        }

        void FlushQuote()
        {
            if (quote is { Count: > 0 })
            {
                blocks.Add(new ZetlQuoteBlock(quote));
            }

            quote = null;
        }

        void FlushList()
        {
            if (items is { Count: > 0 })
            {
                blocks.Add(new ZetlListBlock(listKind!, items, listStart));
            }

            items = null;
            listKind = null;
            listStart = 1;
        }

        // Close every open inline run before starting a different block kind.
        void FlushAll()
        {
            FlushParagraph();
            FlushQuote();
            FlushList();
        }

        foreach (var line in lines)
        {
            // Inside a fenced code block everything is literal until the closing fence.
            if (code is not null)
            {
                if (IsCodeFence(line, out _))
                {
                    blocks.Add(new ZetlCodeBlock(string.Join("\n", code), codeLanguage));
                    code = null;
                    codeLanguage = "";
                }
                else
                {
                    code.Add(line);
                }

                continue;
            }

            if (IsCodeFence(line, out var language))
            {
                FlushAll();
                code = [];
                codeLanguage = language;
            }
            else if (IsDivider(line))
            {
                FlushAll();
                blocks.Add(new ZetlDividerBlock());
            }
            else if (IsHeading(line, out var level, out var headingContent))
            {
                FlushAll();
                blocks.Add(new ZetlHeadingBlock(level, ParseInlines(headingContent)));
            }
            else if (IsQuote(line, out var quoteContent))
            {
                FlushParagraph();
                FlushList();
                quote ??= [];
                quote.Add(ParseInlines(quoteContent));
            }
            else if (TryClassifyListLine(line, out var kind, out var content, out var isChecked, out var number))
            {
                FlushParagraph();
                FlushQuote();
                if (items is null || listKind != kind)
                {
                    FlushList();
                    listKind = kind;
                    listStart = number;
                    items = [];
                }

                items.Add(new ZetlListItem(ParseInlines(content), isChecked));
            }
            else
            {
                FlushQuote();
                FlushList();
                paragraph ??= [];
                paragraph.Add(ParseInlines(line));
            }
        }

        // An unterminated fence still yields its accumulated content as a code block,
        // matching the inline parser's "unmatched delimiter stays literal" leniency.
        if (code is not null)
        {
            blocks.Add(new ZetlCodeBlock(string.Join("\n", code), codeLanguage));
        }

        FlushAll();
        return blocks;
    }

    // A fenced code block opens and closes on a line whose first non-space content is
    // three or more backticks. The opening fence may carry an info string (language
    // hint); a backtick in that string disqualifies it so inline `code` is never a fence.
    private static bool IsCodeFence(string line, out string language)
    {
        language = "";
        var trimmed = line.TrimStart();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return false;
        }

        var ticks = 0;
        while (ticks < trimmed.Length && trimmed[ticks] == '`')
        {
            ticks++;
        }

        var rest = trimmed[ticks..];
        if (rest.Contains('`'))
        {
            return false;
        }

        language = rest.Trim();
        return true;
    }

    // A thematic break: a line of three or more of -, *, or _ (one kind), nothing else.
    private static bool IsDivider(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length < 3)
        {
            return false;
        }

        var marker = trimmed[0];
        return marker is '-' or '*' or '_' && trimmed.All(ch => ch == marker);
    }

    // An ATX heading: 1-6 leading #, a space, then the heading text.
    private static bool IsHeading(string line, out int level, out string content)
    {
        level = 0;
        content = "";
        var trimmed = line.TrimStart();
        var hashes = 0;
        while (hashes < trimmed.Length && trimmed[hashes] == '#')
        {
            hashes++;
        }

        if (hashes is < 1 or > 6 || hashes >= trimmed.Length || trimmed[hashes] != ' ')
        {
            return false;
        }

        level = hashes;
        content = trimmed[(hashes + 1)..].Trim();
        return true;
    }

    // A blockquote line: "> " (or a bare ">"), with one optional space after the marker.
    private static bool IsQuote(string line, out string content)
    {
        content = "";
        var trimmed = line.TrimStart();
        if (!trimmed.StartsWith('>'))
        {
            return false;
        }

        var rest = trimmed[1..];
        content = rest.StartsWith(' ') ? rest[1..] : rest;
        return true;
    }

    private static bool TryClassifyListLine(
        string line,
        out string kind,
        out string content,
        out bool isChecked,
        out int number)
    {
        kind = "";
        content = "";
        isChecked = false;
        number = 1;
        var trimmed = line.TrimStart();

        // Task: "- [ ] …" or "- [x] …" (checked first so the bullet rule does not win).
        if (trimmed.Length >= 5
            && (trimmed[0] == '-' || trimmed[0] == '*')
            && trimmed[1] == ' '
            && trimmed[2] == '['
            && trimmed[4] == ']'
            && (trimmed[3] is ' ' or 'x' or 'X')
            && (trimmed.Length == 5 || trimmed[5] == ' '))
        {
            kind = "task";
            isChecked = trimmed[3] is 'x' or 'X';
            content = trimmed.Length > 6 ? trimmed[6..] : "";
            return true;
        }

        // Bullet: "- …" or "* …".
        if (trimmed.StartsWith("- ", StringComparison.Ordinal)
            || trimmed.StartsWith("* ", StringComparison.Ordinal))
        {
            kind = "bullet";
            content = trimmed[2..];
            return true;
        }

        // Ordered: "12. …".
        var dot = trimmed.IndexOf(". ", StringComparison.Ordinal);
        if (dot > 0 && trimmed[..dot].All(char.IsAsciiDigit))
        {
            kind = "ordered";
            content = trimmed[(dot + 2)..];
            number = int.TryParse(trimmed[..dot], out var parsed) ? parsed : 1;
            return true;
        }

        return false;
    }

}
