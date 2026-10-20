using ZETL.Contracts;
using static ZETL.ZetlViewRenderer;

namespace ZETL.Tools;

// Frozen list/string HTML assembly before document-buffer emission. Grouping,
// Markdown, styles and link policy stay shared where the helpers are public.
// This diagnostic implementation is compiled only by the probe and tests.
internal static class HtmlAssemblyBaseline
{
    public static string Render(ZetlProjectSnapshot project, IReadOnlyList<ZetlSlipSnapshot> slips,
        ZetlViewDocument view, IReadOnlyDictionary<string, ZetlPictureContent>? pictures = null,
        bool preferSlipKindOverBucketKind = false) =>
        RenderHtml(project, BuildGroups(project, slips, view), view, pictures, preferSlipKindOverBucketKind);

    private static string RenderHtml(
        ZetlProjectSnapshot project,
        IReadOnlyList<ZetlViewGroup> groups,
        ZetlViewDocument view,
        IReadOnlyDictionary<string, ZetlPictureContent>? pictures,
        bool preferSlipKindOverBucketKind)
    {
        var documentTitle = DocumentTitle(project, view);
        // The <title> tab label always needs a value, even when the on-page heading
        // is hidden; fall back to the project name there.
        var headTitle = ZetlHtml.Escape((documentTitle ?? project.Name).Trim());
        var parts = new List<string>
        {
            "<!DOCTYPE html>",
            "<html lang=\"en\">",
            "<head>",
            "<meta charset=\"utf-8\" />",
            "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src data:; style-src 'unsafe-inline'; form-action 'none'; base-uri 'none'\" />",
            $"<title>{headTitle}</title>",
            "<style>",
            "body { font-family: system-ui, -apple-system, sans-serif; max-width: 48rem; "
                + "margin: 2rem auto; padding: 0 1rem; line-height: 1.5; }",
            "figure { margin: 1rem 0 1.5rem; }",
            "img { display: block; max-width: 100%; height: auto; border-radius: .35rem; }",
            "figcaption { margin-top: .4rem; color: #666; font-size: .9rem; }",
            "section.kastn-group { border: 1px solid #ccc; border-radius: 6px; "
                + "padding: .1rem 1rem 1rem; margin: 1rem 0; }",
            ".kastn-blocked-link { color: #666; text-decoration: underline dotted; cursor: not-allowed; }",
            "</style>",
            "</head>",
            "<body>"
        };
        parts.AddRange(HtmlBodyParts(project, groups, view, pictures, preferSlipKindOverBucketKind));
        parts.Add("</body>");
        parts.Add("</html>");
        return string.Join(Environment.NewLine, parts);
    }

    // The document body alone (no <html>/<head>), for surfaces that embed
    // rendered slips in their own HTML, such as Zetl's rich Compose clipboard.
    // headings=false drops the bucket headings as well as the title.
    // A subset projection can supply a resolver covering unselected project IDs.
    public static string RenderHtmlBody(
        ZetlProjectSnapshot project,
        IReadOnlyList<ZetlSlipSnapshot> slips,
        ZetlViewDocument view,
        IReadOnlyDictionary<string, ZetlPictureContent>? pictures = null,
        bool preferSlipKindOverBucketKind = false,
        bool headings = true,
        Func<string, bool>? isResolvedSlip = null) =>
        string.Join(
            Environment.NewLine,
            HtmlBodyParts(project, BuildGroups(project, slips, view), view, pictures, preferSlipKindOverBucketKind, headings, isResolvedSlip));

    private static List<string> HtmlBodyParts(
        ZetlProjectSnapshot project,
        IReadOnlyList<ZetlViewGroup> groups,
        ZetlViewDocument view,
        IReadOnlyDictionary<string, ZetlPictureContent>? pictures,
        bool preferSlipKindOverBucketKind,
        bool headings = true,
        Func<string, bool>? isResolvedSlip = null)
    {
        var documentTitle = DocumentTitle(project, view);
        var parts = new List<string>();
        if (documentTitle is not null)
        {
            parts.Add($"<h1>{ZetlHtml.Escape(documentTitle)}</h1>");
        }

        // One id set for the whole render: the wiki-link resolver runs per link,
        // so a per-call scan of project.Slips would go quadratic on big projects.
        isResolvedSlip ??= project.Slips.Select(s => s.Id).ToHashSet(StringComparer.Ordinal).Contains;
        foreach (var group in groups)
        {
            // A container bucket ("group") wraps its heading and slips in a bordered box.
            var isGroup = group.RenderKind == ZetlBucketRenderKinds.Group;
            if (isGroup)
            {
                parts.Add("<section class=\"kastn-group\">");
            }

            var level = group.EffectiveLevel;
            if (headings)
            {
                parts.Add($"<h{level}{HeadingStyleAttribute(group)}>{ZetlHtml.Escape(HeadingText(group, view))}</h{level}>");
            }

            if (group.Slips.Count == 0)
            {
                if (isGroup)
                {
                    parts.Add("</section>");
                }

                continue;
            }

            // The open list's kind ("bullet"/"ordered"/"task"), or null when no list is
            // open. Each note carries its own kind, so a run of same-kind notes shares
            // one <ul>/<ol> and a kind change (or a paragraph/picture) closes it.
            string? openKind = null;
            void CloseList()
            {
                if (openKind is not null)
                {
                    parts.Add(openKind == ZetlBlockKinds.Ordered ? "</ol>" : "</ul>");
                    openKind = null;
                }
            }

            foreach (var slip in group.Slips)
            {
                if (slip.Type == ZetlSlipType.Picture)
                {
                    CloseList();
                    var caption = PictureCaption(slip);
                    var typographyStyle = SlipStyleAttribute(slip, includeAlignment: false);
                    if (pictures?.TryGetValue(slip.Id, out var picture) == true)
                    {
                        parts.Add($"<figure id=\"{slip.Id}\"{typographyStyle}>");
                        parts.Add($"<img src=\"{DataUri(picture)}\" alt=\"{ZetlHtml.EscapeAttribute(caption)}\" />");
                        if (!string.IsNullOrWhiteSpace(slip.Text))
                        {
                            parts.Add($"<figcaption>{ZetlHtml.Escape(slip.Text.Trim())}</figcaption>");
                        }
                        parts.Add("</figure>");
                    }
                    else
                    {
                        parts.Add($"<p id=\"{slip.Id}\"{typographyStyle}>[Picture: {ZetlHtml.Escape(caption)}]</p>");
                    }

                    continue;
                }

                var text = SlipText(slip);
                var listKinds = ResolveListKinds(project, slip, preferSlipKindOverBucketKind);
                var kind = listKinds.Block;

                // A whole-note block (heading/quote/code/divider) renders its synthesized
                // block on its own; a divider carries no text, so it is handled before the
                // empty-text skip.
                if (kind is ZetlBlockKinds.Heading or ZetlBlockKinds.Quote
                    or ZetlBlockKinds.Code or ZetlBlockKinds.Divider)
                {
                    CloseList();
                    var typographyStyle = SlipStyleAttribute(slip, includeAlignment: false);
                    parts.Add($"<div id=\"{slip.Id}\"{typographyStyle}>" + ZetlMarkdown.BlocksToHtml(ZetlMarkdown.BlocksForNote(kind, text, EffectiveInlineStyles(slip, text)), isResolvedSlip) + "</div>");
                    continue;
                }

                if (text.Trim().Length == 0)
                {
                    continue;
                }

                // Slip text is Markdown; render its paragraph/list blocks to inline
                // HTML (the parser escapes literal runs). Literal views stay verbatim.
                var style = SlipStyleAttribute(slip, includeAlignment: true);
                var styledText = ZetlMarkdown.ApplyInlineStyleMarkers(text, EffectiveInlineStyles(slip, text));
                var inner = ZetlMarkdown.BlocksToHtml(styledText, isResolvedSlip);
                if (FirstContentLineStartsWithMarkdownListMarker(text))
                {
                    CloseList();
                    parts.Add($"<div id=\"{slip.Id}\"{style}>{inner}</div>");
                    continue;
                }

                var listKind = listKinds.Outer;
                if (listKind.Length == 0)
                {
                    CloseList();
                    parts.Add($"<div id=\"{slip.Id}\"{style}>{inner}</div>");
                    continue;
                }

                if (openKind != listKind)
                {
                    CloseList();
                    parts.Add(listKind switch
                    {
                        ZetlBlockKinds.Ordered => "<ol>",
                        ZetlBlockKinds.Task => "<ul style=\"list-style:none;padding-left:1.1em\">",
                        _ => "<ul>"
                    });
                    openKind = listKind;
                }

                var marker = HtmlListItemMarker(listKind, listKinds.Inner, slip.Checked);
                parts.Add($"<li id=\"{slip.Id}\"{style}>{marker}{inner}</li>");
            }

            CloseList();
            if (isGroup)
            {
                parts.Add("</section>");
            }
        }

        return parts;
    }

    private static string HeadingStyleAttribute(ZetlViewGroup group)
    {
        var rules = new List<string>();
        var align = NormalizeHeadingAlign(group.HeadingAlign);
        if (align is "center" or "right")
        {
            rules.Add($"text-align:{align}");
        }

        if (group.HeadingBold)
        {
            rules.Add("font-weight:700");
        }

        return rules.Count == 0 ? "" : $" style=\"{string.Join(';', rules)}\"";
    }

    private static bool StartsWithMarkdownListMarker(string line)
    {
        var text = line.TrimStart();
        if (text.StartsWith("- ", StringComparison.Ordinal)
            || text.StartsWith("* ", StringComparison.Ordinal)
            || text.StartsWith("+ ", StringComparison.Ordinal))
        {
            return true;
        }

        var digits = 0;
        while (digits < text.Length && char.IsDigit(text[digits]))
        {
            digits++;
        }

        return digits > 0
            && digits + 1 < text.Length
            && (text[digits] == '.' || text[digits] == ')')
            && text[digits + 1] == ' ';
    }

    private static bool FirstContentLineStartsWithMarkdownListMarker(IEnumerable<string> lines) =>
        lines.FirstOrDefault(line => line.Trim().Length > 0) is { } first
        && StartsWithMarkdownListMarker(first);

    public static bool FirstContentLineStartsWithMarkdownListMarker(string text) =>
        FirstContentLineStartsWithMarkdownListMarker(
            (text ?? "").ReplaceLineEndings("\n").Split('\n'));

    public static string SlipStyleAttribute(ZetlSlipSnapshot slip, bool includeAlignment)
    {
        var rules = new List<string>();
        if (includeAlignment)
        {
            var align = SlipAlignment(slip);
            if (align != "left")
            {
                rules.Add($"text-align:{align}");
            }
        }

        var fontFamily = SlipFontFamily(slip);
        if (fontFamily.Length > 0)
        {
            rules.Add($"font-family:{fontFamily}");
        }

        var fontSize = SlipFontSize(slip);
        if (fontSize > 0)
        {
            rules.Add($"font-size:{fontSize}pt");
        }

        var textColor = SlipTextColor(slip);
        if (textColor.Length > 0)
        {
            rules.Add($"color:{textColor}");
        }

        return rules.Count == 0
            ? ""
            : $" style=\"{ZetlHtml.EscapeAttribute(string.Join(';', rules))}\"";
    }

    public static string ComposeHtml(
        ZetlProject project,
        IEnumerable<SlipDisplayItem> selectedNotes,
        bool headings = true)
    {
        var selected = selectedNotes
            .Where(item => !item.Slip.IsImage)
            .Select(item => ZetlProjectSnapshotMapper.ToSnapshot(item.Bucket, item.Slip))
            .ToList();
        var context = ZetlProjectSnapshotMapper.ToMetadataSnapshot(project) with
        {
            Buckets = project.Buckets.Select(ZetlProjectSnapshotMapper.ToSnapshot).ToList(),
            Slips = selected
        };
        // Only wiki links need unselected slips, and only their identities. Build
        // the whole-project id set once, on demand, without copying their content.
        HashSet<string>? slipIds = null;
        bool IsResolved(string id) => (slipIds ??= project.Buckets.SelectMany(bucket => bucket.Slips)
            .Select(slip => slip.Id).ToHashSet(StringComparer.Ordinal)).Contains(id);
        var html = RenderHtmlBody(
            context,
            selected,
            new ZetlViewDocument
            {
                Id = "compile-formatted-html",
                Name = "Formatted",
                Kind = ZetlViewKinds.Html,
                ShowTitle = headings
            },
            headings: headings,
            isResolvedSlip: IsResolved);
        return PrintableTaskBoxes(html);
    }

    // Clipboard targets such as word processors drop form inputs, so a quick
    // worksheet prints its task boxes as characters instead.
    private static string PrintableTaskBoxes(string html) =>
        html
            .Replace(ZetlMarkdown.TaskCheckboxHtml(isChecked: true), "☑ ", StringComparison.Ordinal)
            .Replace(ZetlMarkdown.TaskCheckboxHtml(isChecked: false), "☐ ", StringComparison.Ordinal);

    private static string SlipText(ZetlSlipSnapshot slip) =>
        slip.Type == ZetlSlipType.Picture
            ? $"[Picture: {PictureCaption(slip)}]"
            : TextOrTitle(slip);

    private static string PictureCaption(ZetlSlipSnapshot slip) =>
        !string.IsNullOrWhiteSpace(slip.Text)
            ? slip.Text.Trim()
            : string.IsNullOrWhiteSpace(slip.Title) ? "Picture" : slip.Title.Trim();

    private static string DataUri(ZetlPictureContent picture) =>
        $"data:image/png;base64,{Convert.ToBase64String(picture.Bytes)}";
}
