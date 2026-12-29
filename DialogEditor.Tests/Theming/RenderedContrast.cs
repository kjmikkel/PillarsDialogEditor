using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace DialogEditor.Tests.Theming;

/// <summary>
/// The colours a realised control ends up with: what is painted behind it, and its own colour after every
/// opacity on the way up. Catches what no token test can, such as a control theme that fades its text.
/// </summary>
internal static class RenderedContrast
{
    public static double OfText(TextBlock text) => Of(text, text.Foreground);

    public static double Of(Visual visual, IBrush? brush)
    {
        var colour = Solid(brush) ?? throw new InvalidOperationException($"{visual} has no solid colour");
        var opacity = visual.GetSelfAndVisualAncestors().Aggregate(1.0, (o, v) => o * v.Opacity);
        var bg = Behind(visual);
        return Wcag.ContrastRatio(Wcag.Over(Fade(colour, opacity), bg), bg);
    }

    /// <summary>Everything painted behind <paramref name="visual"/>, blended down to an opaque colour.</summary>
    public static Color Behind(Visual visual)
    {
        var layers = new List<Color>(); // front to back
        for (Visual child = visual; child.GetVisualParent() is { } parent; child = parent)
        {
            // A sibling drawn earlier can be the background: a TextBox's border element is one.
            var siblings = parent.GetVisualChildren().TakeWhile(v => v != child).Reverse()
                .Where(v => v.IsVisible && v.Bounds.Contains(child.Bounds.Center));
            foreach (var v in siblings.Append(parent))
                if (Solid(Background(v)) is { A: > 0 } c)
                    layers.Add(Fade(c, v.Opacity));
        }
        if (layers.FindIndex(c => c.A == 255) is var opaque && opaque < 0)
            throw new InvalidOperationException("Nothing opaque behind the control");
        return layers.Take(opaque + 1).Reverse().Aggregate((under, over) => Wcag.Over(over, under));
    }

    private static IBrush? Background(Visual v) => v switch
    {
        Border b => b.Background,
        Panel p => p.Background,
        ContentPresenter c => c.Background,
        Window w => w.Background,
        _ => null, // a templated control paints its background through a part in its template
    };

    private static Color? Solid(IBrush? brush) =>
        brush is ISolidColorBrush s ? Fade(s.Color, s.Opacity) : null;

    private static Color Fade(Color c, double opacity) =>
        Color.FromArgb((byte)Math.Round(c.A * opacity), c.R, c.G, c.B);
}
