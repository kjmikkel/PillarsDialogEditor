using System.Globalization;
using Avalonia.Data.Converters;

namespace DialogEditor.Avalonia.Converters;

/// <summary>
/// The most width a dock pane's title may take: the pane header's width (first value) less its three
/// buttons, sized by <c>DockChromeButtonWidth</c> (second value). Dock's ToolChromeControl template
/// lays the title out first, so at large text sizes a long title pushed the Close button out of a
/// narrow pane (GitHub issue 384).
/// </summary>
public sealed class PaneTitleWidthConverter : IMultiValueConverter
{
    // x:Static rather than a resource: App.axaml's styles load before its resources.
    public static readonly PaneTitleWidthConverter Instance = new();

    // From Dock Fluent 11.3.12.1's template: 1 px grip margin and 8 px padding on each side, 8 px
    // after the title, and 2 px before each button.
    private const double Fixed = 2 * (1 + 8) + 8, ButtonGap = 2;
    private const int Buttons = 3;

    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [double header, double button] && header > 0
            ? Math.Max(0, header - Fixed - Buttons * (button + ButtonGap))
            : double.PositiveInfinity;   // not laid out yet
}
