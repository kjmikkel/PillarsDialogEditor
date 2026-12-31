using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DialogEditor.Avalonia.Controls;
using DialogEditor.Avalonia.Views;
using DialogEditor.Tests.Helpers;
using DialogEditor.Tests.Theming;
using DialogEditor.Tests.ViewModels;
using DialogEditor.ViewModels;
using DialogEditor.ViewModels.Resources;
using Line = Avalonia.Controls.Shapes.Line;

namespace DialogEditor.Tests.Views;

/// GitHub issue 414: Compare Versions draws the old links of removed nodes. They must not look like links that
/// still exist, and colour can't be the only sign.
public class RemovedLinkTests
{
    private static (Window, ConversationView, ConnectionViewModel) Show(bool removed, string display = "")
    {
        Loc.Configure(new StubStringProvider());
        var vm = new ConversationViewModel(new StubDispatcher());
        var a = CanvasNavigationServiceTests.MakeNode(0, 0, 0);
        var b = CanvasNavigationServiceTests.MakeNode(1, 400, 200);
        vm.Nodes.Add(a); vm.Nodes.Add(b);
        var link = new ConnectionViewModel(a.Output, b.Input, display) { IsRemoved = removed };
        vm.Connections.Add(link);
        var view = new ConversationView { DataContext = vm };
        var window = new Window { Content = view, Width = 1000, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view, link);
    }

    private static CanvasConnection Drawn(ConversationView view) =>
        view.GetVisualDescendants().OfType<CanvasConnection>().Single();

    private static Panel Badge(Visual root) =>
        root.GetVisualDescendants().OfType<Panel>().Single(b => b.Classes.Contains("removedLinkMark"));

    // Whatever kind the link was, and selected or not, it reads as removed first.
    [AvaloniaTheory]
    [InlineData("", false)]
    [InlineData("", true)]
    [InlineData("ShowAlways", false)]
    [InlineData("ShowAlways", true)]
    [InlineData("ShowNever", false)]
    [InlineData("ShowNever", true)]
    public void ARemovedLink_HasItsOwnColourAndDots(string display, bool highlighted)
    {
        var (window, view, link) = Show(removed: true, display);
        try
        {
            link.IsHighlighted = highlighted;
            Dispatcher.UIThread.RunJobs();
            var line = Drawn(view);
            Assert.Same(view.FindResource("Brush.Diff.Removed.Fill"), line.Stroke);
            Assert.Same(line.Stroke, line.Fill);   // the arrowhead, which Nodify fills blue
            Assert.Equal([1, 3], line.StrokeDashArray!);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyARemovedLink_CarriesTheRemovedBadge_HalfwayAlong(bool removed)
    {
        var (window, view, link) = Show(removed);
        try
        {
            var badge = Badge(view);
            Assert.Equal(removed, badge.IsVisible);
            Assert.Equal("−", badge.Children.OfType<TextBlock>().Single().Text);
            var at = Assert.IsType<TranslateTransform>(badge.RenderTransform);
            Assert.Equal(link.MidPoint.X, at.X);
            Assert.Equal(link.MidPoint.Y, at.Y);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ALiveLink_LooksAsItDid()
    {
        var (window, view, _) = Show(removed: false);
        try
        {
            var line = Drawn(view);
            Assert.Same(view.FindResource("Brush.Connection.Default"), line.Stroke);
            Assert.True(line.StrokeDashArray is null or { Count: 0 });
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ARemovedLink_IsNamedAsRemoved()
    {
        var (window, view, _) = Show(removed: true);
        try
        {
            var line = Drawn(view);
            Assert.Equal("Automation_RemovedLinkName", AutomationProperties.GetName(line));
            Assert.Equal("ToolTip_LinkRemoved", AutomationProperties.GetHelpText(line));
            Assert.Equal("ToolTip_LinkRemoved", ToolTip.GetTip(line));
        }
        finally { window.Close(); }
    }

    // Brush.Diff.Removed.Fill is Palette.Maroon.800, its glyph Palette.Ink.OnSignal (Tokens.axaml).
    [AvaloniaTheory]
    [InlineData("Palette.Dark")]
    [InlineData("Palette.Light")]
    [InlineData("Palette.Colourblind")]
    [InlineData("Palette.HighContrast")]
    public void ARemovedLink_IsVisibleInEveryTheme(string theme)
    {
        var dict = PaletteHarness.Load(theme);
        var red  = PaletteHarness.Color(dict, "Palette.Maroon.800");
        Assert.True(Wcag.ContrastRatio(red, PaletteHarness.Color(dict, "Palette.Canvas.Base")) >= 3.0);
        Assert.True(Wcag.ContrastRatio(PaletteHarness.Color(dict, "Palette.Ink.OnSignal"), red) >= 4.5);
    }

    [AvaloniaFact]
    public void TheHelp_ShowsTheSameLineAndBadge()
    {
        var (window, view, _) = Show(removed: true);
        var help = new DiffHelpWindow();
        help.Show();
        try
        {
            var link = Drawn(view);
            var line = help.GetVisualDescendants().OfType<Line>().Single(l => l.Classes.Contains("removed"));
            Assert.Equal(link.StrokeDashArray, line.StrokeDashArray);
            Assert.Same(link.Stroke, line.Stroke);
            Assert.Equal("−", Badge(help).Children.OfType<TextBlock>().Single().Text);
            // The dots are half the explanation, so the badge must leave enough of them in view on each side.
            Assert.True(line.Bounds.Width >= 2.5 * Badge(help).Bounds.Width, $"line {line.Bounds.Width} wide");
            var text = Assert.IsType<string>(help.FindResource("DiffHelp_RemovedLink"));
            Assert.Contains(help.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == text);
        }
        finally { help.Close(); window.Close(); }
    }
}
