using Avalonia;
using Avalonia.Controls;

namespace DialogEditor.Avalonia.Controls;

/// <summary>
/// A label (first child) and its field (second child): side by side in equal halves while each half
/// is at least <see cref="MinHalfWidth"/>, otherwise the label above the field at full width.
///
/// The choice depends only on the panel's width and that minimum, never on the text, so every row
/// of a list switches together and the fields stay aligned (GitHub issue 384).
/// </summary>
public sealed class LabelFieldPanel : Panel
{
    public static readonly StyledProperty<double> MinHalfWidthProperty =
        AvaloniaProperty.Register<LabelFieldPanel, double>(nameof(MinHalfWidth));

    static LabelFieldPanel() => AffectsMeasure<LabelFieldPanel>(MinHalfWidthProperty);

    public double MinHalfWidth { get => GetValue(MinHalfWidthProperty); set => SetValue(MinHalfWidthProperty, value); }

    private bool SideBySide(double width) => width / 2 >= MinHalfWidth;

    protected override Size MeasureOverride(Size available)
    {
        if (Children.Count != 2)
            throw new InvalidOperationException($"{nameof(LabelFieldPanel)} needs a label and a field.");

        var beside = SideBySide(available.Width);
        var each   = new Size(beside ? available.Width / 2 : available.Width, double.PositiveInfinity);
        foreach (var c in Children) c.Measure(each);

        var (label, field) = (Children[0].DesiredSize, Children[1].DesiredSize);
        return beside
            ? new Size(2 * Math.Max(label.Width, field.Width), Math.Max(label.Height, field.Height))
            : new Size(Math.Max(label.Width, field.Width), label.Height + field.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (SideBySide(final.Width))
        {
            var half = final.Width / 2;
            Children[0].Arrange(new Rect(0, 0, half, final.Height));
            Children[1].Arrange(new Rect(half, 0, half, final.Height));
        }
        else
        {
            var top = Children[0].DesiredSize.Height;
            Children[0].Arrange(new Rect(0, 0, final.Width, top));
            Children[1].Arrange(new Rect(0, top, final.Width, Children[1].DesiredSize.Height));
        }
        return final;
    }
}
