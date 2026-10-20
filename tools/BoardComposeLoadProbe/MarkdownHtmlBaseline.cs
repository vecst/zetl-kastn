using System.Text;

namespace ZETL.Tools;

// Frozen HTML emission before shared-buffer optimization. Parsing and link policy
// stay shared; escape helpers below retain the previous replacement semantics.
internal static class MarkdownHtmlBaseline
{
    public static string BlocksToHtml(string text, Func<string, bool>? isResolved = null) =>
        BlocksToHtml(ZetlMarkdown.ParseBlocks(text), isResolved);

    public static string BlocksToHtml(IReadOnlyList<ZetlBlock> blocks, Func<string, bool>? isResolved = null)
    {
        var builder = new StringBuilder();
        foreach (var block in blocks)
        {
            switch (block)
            {
                case ZetlParagraphBlock paragraph:
                    builder.Append(string.Join("<br />", paragraph.Lines.Select(lines => InlinesToHtml(lines, isResolved))));
                    break;
                case ZetlHeadingBlock heading:
                    // Softened: a bold, slightly larger lead — never a real <h*> — so it
                    // stays out of the document outline and any future table of contents.
                    var headingSize = heading.Level <= 1 ? "1.15em" : heading.Level == 2 ? "1.05em" : "1em";
                    builder.Append($"<p style=\"font-weight:700;font-size:{headingSize};margin:0.5em 0 0.2em\">")
                        .Append(InlinesToHtml(heading.Inlines, isResolved))
                        .Append("</p>");
                    break;
                case ZetlQuoteBlock quote:
                    builder.Append("<blockquote>")
                        .Append(string.Join("<br />", quote.Lines.Select(lines => InlinesToHtml(lines, isResolved))))
                        .Append("</blockquote>");
                    break;
                case ZetlCodeBlock code:
                    builder.Append("<pre><code>").Append(Escape(code.Text)).Append("</code></pre>");
                    break;
                case ZetlDividerBlock:
                    builder.Append("<hr />");
                    break;
                case ZetlListBlock { Kind: "ordered" } ordered:
                    builder.Append(ordered.Start > 1 ? $"<ol start=\"{ordered.Start}\">" : "<ol>");
                    foreach (var item in ordered.Items)
                    {
                        builder.Append("<li>").Append(InlinesToHtml(item.Inlines, isResolved)).Append("</li>");
                    }
                    builder.Append("</ol>");
                    break;
                case ZetlListBlock { Kind: "task" } task:
                    builder.Append("<ul style=\"list-style:none;padding-left:1.1em\">");
                    foreach (var item in task.Items)
                    {
                        builder.Append("<li>")
                            .Append(TaskCheckboxHtml(item.Checked))
                            .Append(InlinesToHtml(item.Inlines, isResolved))
                            .Append("</li>");
                    }
                    builder.Append("</ul>");
                    break;
                case ZetlListBlock bullet:
                    builder.Append("<ul>");
                    foreach (var item in bullet.Items)
                    {
                        builder.Append("<li>").Append(InlinesToHtml(item.Inlines, isResolved)).Append("</li>");
                    }
                    builder.Append("</ul>");
                    break;
            }
        }

        return builder.ToString();
    }

    public static string InlinesToHtml(IReadOnlyList<ZetlInline> inlines) => InlinesToHtml(inlines, null);

    public static string InlinesToHtml(IReadOnlyList<ZetlInline> inlines, Func<string, bool>? isResolved)
    {
        var builder = new StringBuilder();
        foreach (var inline in inlines)
        {
            AppendHtml(builder, inline, isResolved);
        }

        return builder.ToString();
    }

    public static string InlinesToHtml(string text, Func<string, bool>? isResolved = null) => InlinesToHtml(ZetlMarkdown.ParseInlines(text), isResolved);

    public static string TaskCheckboxHtml(bool isChecked) =>
        isChecked
            ? "<input type=\"checkbox\" checked /> "
            : "<input type=\"checkbox\" /> ";

    private static void AppendHtml(StringBuilder builder, ZetlInline inline, Func<string, bool>? isResolved)
    {
        switch (inline)
        {
            case ZetlTextRun run:
                builder.Append(Escape(run.Text));
                break;
            case ZetlCodeRun code:
                builder.Append("<code>").Append(Escape(code.Text)).Append("</code>");
                break;
            case ZetlEmphasis emphasis:
                var tag = emphasis.Kind switch
                {
                    "bold" => "strong",
                    "italic" => "em",
                    "strike" => "del",
                    _ => "span"
                };
                builder.Append('<').Append(tag).Append('>');
                foreach (var child in emphasis.Children)
                {
                    AppendHtml(builder, child, isResolved);
                }
                builder.Append("</").Append(tag).Append('>');
                break;
            case ZetlLink link:
                if (ZetlLinkSafety.TryNormalizeTarget(link.Url, out var safeTarget))
                {
                    builder.Append("<a href=\"").Append(EscapeAttribute(safeTarget)).Append("\">");
                    foreach (var child in link.Children)
                    {
                        AppendHtml(builder, child, isResolved);
                    }
                    builder.Append("</a>");
                }
                else
                {
                    builder.Append("<span class=\"kastn-blocked-link\" title=\"Link target omitted: unsupported scheme\">");
                    foreach (var child in link.Children)
                    {
                        AppendHtml(builder, child, isResolved);
                    }
                    builder.Append("</span>");
                }
                break;
            case ZetlWikiLink wiki:
                var resolved = isResolved?.Invoke(wiki.TargetId) ?? false;
                if (resolved)
                {
                    builder.Append("<a href=\"#").Append(EscapeAttribute(wiki.TargetId)).Append("\">")
                        .Append(Escape(wiki.CachedTitle))
                        .Append("</a>");
                }
                else
                {
                    builder.Append("<span class=\"kastn-unresolved-link\" style=\"color:#666;text-decoration:underline;cursor:help;\" title=\"Slip not found\">")
                        .Append(Escape(wiki.CachedTitle))
                        .Append("</span>");
                }
                break;
        }
    }

    private static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    private static string EscapeAttribute(string text) => Escape(text).Replace("\"", "&quot;");
}
