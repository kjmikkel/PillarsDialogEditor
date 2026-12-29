using System;
using Avalonia;
using Avalonia.Controls;

namespace DialogEditor.Avalonia.Shared;

/// <summary>
/// Stacks a main list (first child), anything between, and a summary (last child) so that both
/// ends stay usable in a short window. The summary takes the height it needs, but at most
/// <see cref="MaxSummaryShare"/> of the panel and never the list's <c>MinHeight</c>; the list
/// gets the rest. Both ends should scroll their own content.
///
/// A panel because no Grid row says this: an Auto row takes whatever its content wants (the
/// Patch Manager's conflict summary pushed Install mods out of the window, UI/UX pass
/// 2026-12-29, F-1), and a star row would leave a gap under a one-line summary.
/// </summary>
public sealed class ListWithSummaryPanel : Panel
{
    public const double MaxSummaryShare = 0.4;

    protected override Size MeasureOverride(Size available)
    {
        if (Children.Count < 2)
            throw new InvalidOperationException($"{nameof(ListWithSummaryPanel)} needs a list and a summary.");

        var list    = Children[0];
        var summary = Children[^1];

        double width = 0, between = 0;
        for (var i = 1; i < Children.Count - 1; i++)
        {
            Children[i].Measure(available.WithHeight(double.PositiveInfinity));
            between += Children[i].DesiredSize.Height;
            width = Math.Max(width, Children[i].DesiredSize.Width);
        }

        var free = Math.Max(0, available.Height - between);
        summary.Measure(available.WithHeight(
            Math.Min(Math.Max(0, free - list.MinHeight), available.Height * MaxSummaryShare)));
        list.Measure(available.WithHeight(Math.Max(0, free - summary.DesiredSize.Height)));

        width = Math.Max(width, Math.Max(list.DesiredSize.Width, summary.DesiredSize.Width));
        return new Size(width, list.DesiredSize.Height + between + summary.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        // Everything but the list keeps its measured height; the list fills what is left.
        double others = 0;
        for (var i = 1; i < Children.Count; i++) others += Children[i].DesiredSize.Height;

        double y = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            var height = i == 0 ? Math.Max(0, final.Height - others) : Children[i].DesiredSize.Height;
            Children[i].Arrange(new Rect(0, y, final.Width, height));
            y += height;
        }
        return final;
    }
}
