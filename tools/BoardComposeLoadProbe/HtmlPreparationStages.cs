using System.Text;
using ZETL.Contracts;

namespace ZETL.Tools;

internal static class HtmlPreparationStages
{
    public static void Run(ZetlProjectSnapshot project, ZetlViewDocument view, Action<string, Action> measure)
    {
        var slips = project.Slips;
        var styleBuffer = new StringBuilder(256);
        measure("HTML first-line scan before", () => { foreach (var slip in slips) _ = HtmlAssemblyBaseline.FirstContentLineStartsWithMarkdownListMarker(slip.Text); });
        measure("HTML first-line scan", () => { foreach (var slip in slips) _ = ZetlViewRenderer.FirstContentLineStartsWithMarkdownListMarker(slip.Text); });
        measure("HTML slip style before", () => { foreach (var slip in slips) _ = HtmlAssemblyBaseline.SlipStyleAttribute(slip, true); });
        measure("HTML slip style append", () => { foreach (var slip in slips) { styleBuffer.Clear(); ZetlViewRenderer.AppendSlipStyleAttribute(styleBuffer, slip, true); } });

        // Render and seed the mutable buffer outside conversion-only intervals.
        // Each path still includes materializing its converted result string.
        var html = ZetlViewRenderer.RenderHtmlBody(project, slips, view);
        var taskBuffer = new StringBuilder(html);
        string oldResult = "", newResult = "";
        measure("Printable task strings", () => oldResult = PrintableTaskBoxes(html));
        measure("Printable task buffer", () =>
        {
            ZetlMarkdown.MakeTaskCheckboxesPrintable(taskBuffer);
            newResult = taskBuffer.ToString();
        });
        if (!string.Equals(oldResult, newResult, StringComparison.Ordinal))
            throw new InvalidOperationException("Printable task conversion changed.");
        foreach (var slip in slips)
        {
            if (HtmlAssemblyBaseline.FirstContentLineStartsWithMarkdownListMarker(slip.Text)
                != ZetlViewRenderer.FirstContentLineStartsWithMarkdownListMarker(slip.Text))
                throw new InvalidOperationException("First-line marker detection changed.");
            styleBuffer.Clear();
            ZetlViewRenderer.AppendSlipStyleAttribute(styleBuffer, slip, true);
            if (!string.Equals(HtmlAssemblyBaseline.SlipStyleAttribute(slip, true), styleBuffer.ToString(), StringComparison.Ordinal))
                throw new InvalidOperationException("Slip style emission changed.");
        }
    }

    public static string PrintableTaskBoxes(string html) => html
        .Replace(ZetlMarkdown.TaskCheckboxHtml(true), "☑ ", StringComparison.Ordinal)
        .Replace(ZetlMarkdown.TaskCheckboxHtml(false), "☐ ", StringComparison.Ordinal);
}
