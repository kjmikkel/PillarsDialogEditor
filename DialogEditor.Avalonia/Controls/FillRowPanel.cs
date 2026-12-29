using Avalonia;
using Avalonia.Controls;

namespace DialogEditor.Avalonia.Controls;

/// <summary>
/// One row in which the child marked <see cref="IsFillProperty"/> takes the width the others leave.
/// When that would be less than <see cref="FillMinWidth"/>, the other children move to rows of their
/// own, those before the fill child first, and the declared order is kept from top to bottom.
///
/// GitHub issue 384: panes keep their width when the text size doubles. A DockPanel or Grid gives
/// the fixed children their width first, so the search box in the canvas toolbar shrank to nothing
/// and was then drawn over. Children keep their natural width when alone in a row, up to the
/// panel's, so a WrapPanel child still wraps in a very narrow pane.
/// </summary>
public sealed class FillRowPanel : Panel
{
    public static readonly AttachedProperty<bool> IsFillProperty =
        AvaloniaProperty.RegisterAttached<FillRowPanel, Control, bool>("IsFill");

    /// The least width the fill child may get while it shares its row. NaN: its natural width.
    public static readonly StyledProperty<double> FillMinWidthProperty =
        AvaloniaProperty.Register<FillRowPanel, double>(nameof(FillMinWidth), double.NaN);

    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<FillRowPanel, double>(nameof(ColumnSpacing));

    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<FillRowPanel, double>(nameof(RowSpacing));

    static FillRowPanel()
    {
        AffectsMeasure<FillRowPanel>(FillMinWidthProperty, ColumnSpacingProperty, RowSpacingProperty);
        AffectsParentMeasure<FillRowPanel>(IsFillProperty);
    }

    public double FillMinWidth  { get => GetValue(FillMinWidthProperty);  set => SetValue(FillMinWidthProperty, value); }
    public double ColumnSpacing { get => GetValue(ColumnSpacingProperty); set => SetValue(ColumnSpacingProperty, value); }
    public double RowSpacing    { get => GetValue(RowSpacingProperty);    set => SetValue(RowSpacingProperty, value); }

    public static bool GetIsFill(Control c)             => c.GetValue(IsFillProperty);
    public static void SetIsFill(Control c, bool value) => c.SetValue(IsFillProperty, value);

    protected override Size MeasureOverride(Size available)
    {
        var fill = Children.FirstOrDefault(c => c.IsVisible && GetIsFill(c));
        foreach (var c in Children)
            if (c != fill) c.Measure(available.WithHeight(double.PositiveInfinity));

        double fillMin = 0;
        if (fill is not null)
        {
            fill.Measure(Size.Infinity);
            fillMin = double.IsNaN(FillMinWidth) ? fill.DesiredSize.Width : FillMinWidth;
        }

        double width = 0, height = 0;
        var rows = Rows(available.Width, fill, fillMin);
        foreach (var row in rows)
        {
            var others = row.Where(c => c != fill).Sum(c => c.DesiredSize.Width) + ColumnSpacing * (row.Count - 1);
            if (fill is not null && row.Contains(fill))
                fill.Measure(new Size(Math.Max(0, available.Width - others), double.PositiveInfinity));
            width   = Math.Max(width, others + (fill is not null && row.Contains(fill) ? Math.Max(fillMin, fill.DesiredSize.Width) : 0));
            height += row.Max(c => c.DesiredSize.Height);
        }
        return new Size(Math.Min(width, available.Width), height + RowSpacing * Math.Max(0, rows.Count - 1));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var fill = Children.FirstOrDefault(c => c.IsVisible && GetIsFill(c));
        double y = 0;
        foreach (var row in _rows)
        {
            var h      = row.Max(c => c.DesiredSize.Height);
            var others = row.Where(c => c != fill).Sum(c => c.DesiredSize.Width) + ColumnSpacing * (row.Count - 1);
            double x = 0;
            foreach (var c in row)
            {
                var w = c == fill ? Math.Max(0, final.Width - others) : Math.Min(c.DesiredSize.Width, final.Width);
                c.Arrange(new Rect(x, y, w, h));
                x += w + ColumnSpacing;
            }
            y += h + RowSpacing;
        }
        return final;
    }

    // The rows of the last measure pass; arranging must not decide again with other widths.
    private List<List<Control>> _rows = [];

    private List<List<Control>> Rows(double available, Control? fill, double fillMin)
    {
        var visible = Children.Where(c => c.IsVisible).ToList();
        if (visible.Count == 0) return _rows = [];

        var shared = visible.ToList();
        bool Fits() => shared.Where(c => c != fill).Sum(c => c.DesiredSize.Width) + fillMin
                       + ColumnSpacing * (shared.Count - 1) <= available + 0.01;
        while (shared.Count > 1 && !Fits())
            shared.RemoveAt(shared[0] == fill ? shared.Count - 1 : 0);

        // The declared order, top to bottom: each child that left the shared row gets its own.
        var rows = new List<List<Control>>();
        foreach (var c in visible)
            if (!shared.Contains(c)) rows.Add([c]);
            else if (c == shared[0]) rows.Add(shared);
        return _rows = rows;
    }
}
