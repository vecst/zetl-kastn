using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using System.Globalization;
using ZETL;
using ZETL.Contracts;

namespace KASTN;

// Keep Avalonia's native TextBox editing behavior. Only its text layout changes:
// the text, caret, selection, clipboard and IME still use the original offsets.
internal sealed class KastnSlipTextEditor : TextBox
{
    private KastnSlipTextPresenter? presenter;
    private IReadOnlyList<ZetlInlineStyleRange> styles = [];
    private bool wholeSlipStrike;

    public bool WholeSlipStrike
    {
        get => wholeSlipStrike;
        set
        {
            wholeSlipStrike = value;
            presenter?.SetWholeSlipStrike(value);
        }
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    public void SetInlineStyles(IReadOnlyList<ZetlInlineStyleRange> value)
    {
        if (ReferenceEquals(styles, value)) return;
        styles = value;
        presenter?.SetInlineStyles(styles);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        presenter = e.NameScope.Find<KastnSlipTextPresenter>("PART_TextPresenter");
        presenter?.SetInlineStyles(styles);
        presenter?.SetWholeSlipStrike(wholeSlipStrike);
    }
}

internal sealed class KastnSlipTextPresenter : TextPresenter
{
    private static readonly TextDecorationCollection UnderlineAndStrike =
        new(TextDecorations.Underline.Concat(TextDecorations.Strikethrough));
    private IReadOnlyList<ZetlInlineStyleRange> styles = [];
    private Size constraint = Size.Infinity;
    private bool wholeSlipStrike;

    public void SetWholeSlipStrike(bool value)
    {
        if (wholeSlipStrike == value) return;
        wholeSlipStrike = value;
        InvalidateTextLayout();
    }

    public void SetInlineStyles(IReadOnlyList<ZetlInlineStyleRange> value)
    {
        styles = value;
        InvalidateTextLayout();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        constraint = availableSize;
        return base.MeasureOverride(availableSize);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var arranged = base.ArrangeOverride(finalSize);
        constraint = new Size(Math.Ceiling(arranged.Width), double.PositiveInfinity);
        return arranged;
    }

    protected override TextLayout CreateTextLayout()
    {
        if (Text is not { Length: > 0 } text || styles.Count == 0 && !wholeSlipStrike || !string.IsNullOrEmpty(PreeditText))
            return base.CreateTextLayout();

        var boundaries = new List<(int Index, ZetlInlineStyleRange? Style, bool Opens)> { (text.Length, null, false) };
        foreach (var style in styles)
        {
            if (style.Start < 0 || style.Start >= text.Length || style.Length <= 0) continue;
            boundaries.Add((style.Start, style, true));
            boundaries.Add((style.Start + Math.Min(style.Length, text.Length - style.Start), style, false));
        }
        if (ShowSelectionHighlight && SelectionForegroundBrush is not null && SelectionStart != SelectionEnd)
        {
            boundaries.Add((Math.Min(SelectionStart, SelectionEnd), null, true));
            boundaries.Add((Math.Max(SelectionStart, SelectionEnd), null, false));
        }
        boundaries.Sort((a, b) => a.Index.CompareTo(b.Index));

        var spans = new List<ValueSpan<TextRunProperties>>();
        var active = new List<ZetlInlineStyleRange>();
        var start = 0;
        var selected = false;
        foreach (var boundary in boundaries)
        {
            if (boundary.Index > start && (active.Count > 0 || selected || wholeSlipStrike))
                spans.Add(new(start, boundary.Index - start, CreateRunProperties(active, selected)));
            start = boundary.Index;
            if (boundary.Style is null) selected = boundary.Opens;
            else if (boundary.Opens) active.Add(boundary.Style);
            else active.Remove(boundary.Style);
        }

        return new TextLayout(text, new Typeface(FontFamily, FontStyle, FontWeight, FontStretch), FontFeatures,
            FontSize, Foreground, TextAlignment, TextWrapping,
            maxWidth: constraint.Width > 0 ? constraint.Width : double.PositiveInfinity,
            maxHeight: constraint.Height > 0 ? constraint.Height : double.PositiveInfinity,
            textStyleOverrides: spans, flowDirection: FlowDirection, lineHeight: LineHeight, letterSpacing: LetterSpacing);
    }

    private TextRunProperties CreateRunProperties(List<ZetlInlineStyleRange> active, bool selected)
    {
        var family = FontFamily;
        var size = FontSize;
        var color = Foreground;
        var weight = FontWeight;
        var slant = FontStyle;
        var underline = false;
        var strike = wholeSlipStrike;
        var code = false;
        foreach (var style in active)
        {
            switch (style.Kind)
            {
                case ZetlInlineStyleKinds.Bold: weight = FontWeight.Bold; break;
                case ZetlInlineStyleKinds.Italic: slant = FontStyle.Italic; break;
                case ZetlInlineStyleKinds.Strike: strike = true; break;
                case ZetlInlineStyleKinds.Underline:
                case ZetlInlineStyleKinds.Link:
                case ZetlInlineStyleKinds.WikiLink: underline = true; break;
                case ZetlInlineStyleKinds.Code: code = true; break;
                case ZetlInlineStyleKinds.FontFamily when style.Value is { } name:
                    family = ZetlFontFamilies.Resolve(name);
                    break;
                case ZetlInlineStyleKinds.FontSize when int.TryParse(style.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var points):
                    size = points;
                    break;
                case ZetlInlineStyleKinds.TextColor when ZetlSlipTypography.TextColorRgb(style.Value) is { } rgb:
                    color = new SolidColorBrush(Color.FromRgb(rgb.Red, rgb.Green, rgb.Blue));
                    break;
            }
        }
        if (code && this.TryFindResource("ZetlMonoFontFamily", out var mono) && mono is FontFamily monoFamily)
            family = monoFamily;
        var decorations = underline ? strike ? UnderlineAndStrike : TextDecorations.Underline
            : strike ? TextDecorations.Strikethrough : null;
        return new GenericTextRunProperties(new Typeface(family, slant, weight, FontStretch), FontFeatures, size,
            textDecorations: decorations, foregroundBrush: selected ? SelectionForegroundBrush : color);
    }
}
