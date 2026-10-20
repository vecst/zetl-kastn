namespace ZETL.Tools;

// Frozen classification/style-target helpers from checkpoint 3ea1569.
// Compiled only by the probe/tests; block/inline parser storage is not included.
internal static class MarkdownClassificationBaseline
{
    public static bool IsCodeFenceLine(string line) => IsCodeFence(line, out _);

    public static (int Start, int Length)? StyleTargetWithinLine(string line)
    {
        if (IsCodeFence(line, out _) || IsDivider(line))
        {
            return null;
        }

        var contentStart = IndentLength(line);
        if (IsHeading(line, out _, out _))
        {
            var i = contentStart;
            while (i < line.Length && line[i] == '#')
            {
                i++;
            }

            contentStart = i + 1;
        }
        else if (IsQuote(line, out _))
        {
            var i = contentStart + 1;
            if (i < line.Length && line[i] == ' ')
            {
                i++;
            }

            contentStart = i;
        }
        else if (TryClassifyListLine(line, out var kind, out _, out _, out _))
        {
            var i = contentStart;
            if (kind == ZetlBlockKinds.Task)
            {
                i += 5;
                if (i < line.Length && line[i] == ' ')
                {
                    i++;
                }
            }
            else if (kind == ZetlBlockKinds.Bullet)
            {
                i += 2;
            }
            else
            {
                i = line.IndexOf(". ", i, StringComparison.Ordinal) + 2;
            }

            contentStart = i;
        }

        var start = contentStart;
        while (start < line.Length && char.IsWhiteSpace(line[start]))
        {
            start++;
        }

        var end = line.Length;
        while (end > start && char.IsWhiteSpace(line[end - 1]))
        {
            end--;
        }

        return end > start ? (start, end - start) : null;
    }

    private static int IndentLength(string line)
    {
        var i = 0;
        while (i < line.Length && char.IsWhiteSpace(line[i]))
        {
            i++;
        }

        return i;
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

    public static IReadOnlyList<string> SoftenHeadingsForMarkdown(IEnumerable<string> lines)
    {
        var result = new List<string>();
        var inCode = false;
        foreach (var line in lines)
        {
            if (IsCodeFence(line, out _))
            {
                inCode = !inCode;
                result.Add(line);
            }
            else if (!inCode && IsHeading(line, out _, out var content))
            {
                result.Add(content.Length == 0 ? "" : $"**{content}**");
            }
            else
            {
                result.Add(line);
            }
        }

        return result;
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
