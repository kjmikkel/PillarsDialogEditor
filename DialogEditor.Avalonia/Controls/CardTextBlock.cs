using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace DialogEditor.Avalonia.Controls;

/// <summary>
/// The canvas card's text: a <see cref="TextBlock"/> that always ends in "…" when <c>MaxLines</c> cuts it.
///
/// WHY THIS EXISTS (issue 82): Avalonia 11.3 only draws the "…" when the last visible line is itself
/// too wide. A line that wrapped short of the edge, or that ends its paragraph, got none, so a cut
/// line read as if it were complete. A custom <see cref="TextTrimming"/> can't cover both: Avalonia
/// doesn't consult it when the cut falls on a paragraph break.
/// </summary>
public class CardTextBlock : TextBlock
{
    /// <summary>Styled as an ordinary TextBlock.</summary>
    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override TextLayout CreateTextLayout(string? text)
    {
        var layout = base.CreateTextLayout(text);
        // Inlines (MarkupText) leave Text empty.
        var full = Inlines is { Count: > 0 } ? Inlines.Text : text;
        if (MaxLines <= 0 || string.IsNullOrEmpty(full) || layout.TextLines.Count < MaxLines) return layout;

        var last = layout.TextLines[^1];
        var end = last.FirstTextSourceIndex + last.Length;
        if (last.HasCollapsed || end >= full.Length || string.IsNullOrWhiteSpace(full[end..])) return layout;

        // Collapsing to just under the line's own width swaps its last characters for the "…". The
        // layout exposes its line array read-only; CanvasCardRenderTests fails if that changes.
        if (layout.TextLines is TextLine[] lines)
            lines[^1] = last.Collapse(TextTrimming.CharacterEllipsis.CreateCollapsingProperties(
                new TextCollapsingCreateInfo(
                    Math.Max(0, last.Width - 0.5),
                    new GenericTextRunProperties(new Typeface(FontFamily, FontStyle, FontWeight, FontStretch),
                                                 FontSize, foregroundBrush: Foreground),
                    FlowDirection)));
        return layout;
    }
}
