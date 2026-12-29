using Avalonia.Controls;
using Line = Avalonia.Controls.Shapes.Line;
using Path = Avalonia.Controls.Shapes.Path;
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

namespace DialogEditor.Tests.Views;

/// GitHub issue 386: a link that can't fire was drawn at 35 % opacity, below 3:1 in every theme, and
/// faintness was the only sign. It now stays visible, and carries a mark.
public class FadedLinkTests
{
    private static (Window, ConversationView, ConnectionViewModel) Show()
    {
        Loc.Configure(new StubStringProvider());
        var vm = new ConversationViewModel(new StubDispatcher());
        var a = CanvasNavigationServiceTests.MakeNode(0, 0, 0);
        var b = CanvasNavigationServiceTests.MakeNode(1, 400, 200);
        vm.Nodes.Add(a); vm.Nodes.Add(b);
        var link = CanvasNavigationServiceTests.Connect(a, b);
        vm.Connections.Add(link);
        var view = new ConversationView { DataContext = vm };
        var window = new Window { Content = view, Width = 1000, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view, link);
    }

    // Each kind of link and the palette colour behind its brush (Tokens.axaml).
    public static TheoryData<string, string> Kinds => new()
    {
        { "",                   "Palette.Connection.Base" },
        { "always",             "Palette.Amber.500" },
        { "never",              "Palette.Connection.Never" },
        { "highlighted",        "Palette.Connection.Highlight" },
        { "highlighted always", "Palette.Amber.520" },
        { "highlighted never",  "Palette.Neutral.735" },
    };

    [AvaloniaTheory]
    [MemberData(nameof(Kinds))]
    public void ALinkThatCannotFire_IsStillVisibleInEveryTheme(string classes, string colour)
    {
        var (window, view, _) = Show();
        try
        {
            var link = view.GetVisualDescendants().OfType<CanvasConnection>().Single();
            foreach (var c in classes.Split(' ', StringSplitOptions.RemoveEmptyEntries)) link.Classes.Add(c);
            link.Classes.Add("cannotFire");
            Dispatcher.UIThread.RunJobs();

            var tooFaint = new List<string>();
            foreach (var theme in new[] { "Palette.Dark", "Palette.Light", "Palette.Colourblind", "Palette.HighContrast" })
            {
                var dict = PaletteHarness.Load(theme);
                var (line, canvas) = (PaletteHarness.Color(dict, colour), PaletteHarness.Color(dict, "Palette.Canvas.Base"));
                byte Mix(byte over, byte under) => (byte)Math.Round(link.Opacity * over + (1 - link.Opacity) * under);
                var drawn = Color.FromRgb(Mix(line.R, canvas.R), Mix(line.G, canvas.G), Mix(line.B, canvas.B));
                var ratio = Wcag.ContrastRatio(drawn, canvas);
                if (ratio < 3.0) tooFaint.Add($"{theme} {ratio:F2}:1");
            }
            Assert.True(tooFaint.Count == 0, $"'{classes}' at opacity {link.Opacity}: {string.Join(", ", tooFaint)}");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ALinkThatCannotFire_CarriesAMarkHalfwayAlong_AndOthersDoNot()
    {
        var (window, view, link) = Show();
        try
        {
            var mark = view.GetVisualDescendants().OfType<Path>().Single(p => p.Classes.Contains("cannotFireMark"));
            Assert.False(mark.IsVisible);

            link.ShadowedByNodeId = 7;   // ruled out by an earlier link; fades like a failing condition
            Dispatcher.UIThread.RunJobs();

            Assert.True(mark.IsVisible);
            var at = Assert.IsType<TranslateTransform>(mark.RenderTransform);
            Assert.Equal(link.CannotFireMarkPoint.X, at.X);
            Assert.Equal(link.CannotFireMarkPoint.Y, at.Y);
        }
        finally { window.Close(); }
    }

    // ShowNever is as strong a grey as ShowOnce on some themes, so the legend must show its dashes too.
    [AvaloniaTheory]
    [InlineData("always", "Brush.Connection.Always")]
    [InlineData("never", "Brush.Connection.Never")]
    public void TheLegend_DrawsTheSameDashesAsTheCanvas(string kind, string brush)
    {
        var (window, view, _) = Show();
        var legend = new LegendWindow();
        legend.Show();
        try
        {
            var link = view.GetVisualDescendants().OfType<CanvasConnection>().Single();
            link.Classes.Add(kind);
            Dispatcher.UIThread.RunJobs();
            var line = legend.GetVisualDescendants().OfType<Line>().Single(l => l.Classes.Contains(kind));
            Assert.Equal(link.StrokeDashArray, line.StrokeDashArray);
            Assert.Same(legend.FindResource(brush), line.Stroke);
        }
        finally { legend.Close(); window.Close(); }
    }

    [AvaloniaFact]
    public void TheLegend_ShowsTheSameFadeAndMark()
    {
        var (window, view, _) = Show();
        var legend = new LegendWindow();
        legend.Show();
        try
        {
            var link = view.GetVisualDescendants().OfType<CanvasConnection>().Single();
            link.Classes.Add("cannotFire");
            Dispatcher.UIThread.RunJobs();
            var mark = legend.GetVisualDescendants().OfType<Path>().Single(p => p.Classes.Contains("cannotFireMark"));
            var line = mark.GetVisualParent()!.GetVisualChildren().OfType<Border>().Single();
            Assert.Equal(link.Opacity, line.Opacity);
        }
        finally { legend.Close(); window.Close(); }
    }
}
