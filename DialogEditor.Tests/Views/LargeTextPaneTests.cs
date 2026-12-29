using DialogEditor.Avalonia.Controls;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using DialogEditor.Avalonia.Docking;
using DialogEditor.Avalonia.Shared.Services;
using DialogEditor.Avalonia.Shared.Theming;
using DialogEditor.Avalonia.Views;
using DialogEditor.Core.Conditions;
using DialogEditor.Core.Models;
using DialogEditor.Tests.Helpers;
using DialogEditor.Tests.Theming;
using DialogEditor.Tests.ViewModels;
using DialogEditor.ViewModels;
using DialogEditor.ViewModels.Resources;

namespace DialogEditor.Tests.Views;

/// <summary>
/// GitHub issue 384: the main window's panes keep their width when the text size doubles, so rows
/// that need a fixed amount of width drew over themselves or were cut off. NoClippedTextTests
/// leaves the main window out; this covers its panes, at the widths they get on a 1366x768 screen.
///
/// The content sits in a fixed-size Border because WindowSizing grows a window with the font scale,
/// which would hide the problem.
/// </summary>
public class LargeTextPaneTests
{
    // Measured in the running app at 1366x768: 18 %, 24 % and 58 % (EditorDockFactory) less the window frame.
    private const double LeftPane = 238, RightPane = 322, Canvas = 776;

    // The real strings: resource keys are longer than any real text.
    public LargeTextPaneTests() => Loc.Configure(new AvaloniaStringProvider());

    private static void Host(Control content, double width, double height, double scale, Action<Window> check)
    {
        var window = new Window
        {
            SizeToContent = SizeToContent.WidthAndHeight,
            Content = new Border { Width = width, Height = height, ClipToBounds = true, Child = content },
        };
        try
        {
            new FontScaleApplier().Apply(scale);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            check(window);
        }
        finally
        {
            window.Close();
            new FontScaleApplier().Apply(1.0);
        }
    }

    private static Rect In(Visual ancestor, Visual v) =>
        new Rect(v.Bounds.Size).TransformToAABB(v.TransformToVisual(ancestor)!.Value);

    private static void AssertNothingCut(Window w)
    {
        var cut = NoClippedTextTests.Clipped(w).Select(c => $"\"{c.Text}\": {c.Why}")
            .Concat(w.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible && t.TextLayout.TextLines.Any(l => l.HasCollapsed))
                .Select(t => $"\"{t.Text}\": ends in an ellipsis"))
            .ToList();
        Assert.True(cut.Count == 0, string.Join("\n", cut));
    }

    // ── Canvas toolbar ────────────────────────────────────────────────────

    private static ConversationView CanvasView()
    {
        var vm = new ConversationViewModel(new StubDispatcher()) { IsEditable = true };
        for (var i = 0; i < 13; i++) vm.Nodes.Add(CanvasNavigationServiceTests.MakeNode(i, i * 300));
        return new ConversationView { DataContext = vm };
    }

    private static List<(string Name, Rect Rect)> ToolbarParts(ConversationView view)
    {
        var toolbar = view.FindControl<Border>("Toolbar")!;
        return toolbar.GetVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible
                        && (c is TextBox || c is TextBlock { Name: "StatisticsLabel" }
                            // not the ✕, which belongs on top of the search box
                            || c is Button b && b.Command is null))
            .Select(c => (c is TextBlock ? "count" : AutomationProperties.GetName(c) ?? (c as Button)?.Content?.ToString() ?? "?",
                          In(toolbar, c)))
            .ToList();
    }

    [AvaloniaTheory]
    [InlineData(1.0, Canvas)]
    [InlineData(1.0, 420)]
    [InlineData(2.0, Canvas)]
    [InlineData(2.0, 420)]
    public void CanvasToolbar_NothingOverlapsOrLeavesTheToolbar(double scale, double width)
    {
        var view = CanvasView();
        Host(view, width, 500, scale, _ =>
        {
            var parts = ToolbarParts(view);
            Assert.Equal(7, parts.Count);   // count, search, Fit, +, −, + Note / Region, ⌂
            var toolbar = new Rect(view.FindControl<Border>("Toolbar")!.Bounds.Size).Inflate(0.5);
            foreach (var (name, r) in parts)
                Assert.True(r.Width > 0 && toolbar.Contains(r), $"{name} at {r} is outside the toolbar {toolbar}");
            for (var i = 0; i < parts.Count; i++)
                for (var j = i + 1; j < parts.Count; j++)
                {
                    var overlap = parts[i].Rect.Intersect(parts[j].Rect);
                    Assert.False(overlap is { Width: > 0.5, Height: > 0.5 },
                        $"{parts[i].Name} {parts[i].Rect} overlaps {parts[j].Name} {parts[j].Rect}");
                }
        });
    }

    [AvaloniaTheory]
    [InlineData(1.0, Canvas)]
    [InlineData(1.0, 420)]
    [InlineData(2.0, Canvas)]
    [InlineData(2.0, 420)]
    public void CanvasToolbar_CutsNoText(double scale, double width)
    {
        var view = CanvasView();
        Host(view, width, 500, scale, _ =>
        {
            foreach (var t in view.FindControl<Border>("Toolbar")!.GetVisualDescendants().OfType<TextBlock>()
                         .Where(t => t.IsEffectivelyVisible))
                Assert.True(t.TextWrapping != global::Avalonia.Media.TextWrapping.NoWrap
                            || t.TextLayout.WidthIncludingTrailingWhitespace <= t.Bounds.Width + 0.5,
                    $"\"{t.Text}\" needs {t.TextLayout.WidthIncludingTrailingWhitespace:0}, has {t.Bounds.Width:0}");
        });
    }

    [AvaloniaFact]
    public void CanvasToolbar_StaysOnOneRow_AtNormalTextSize()
    {
        var view = CanvasView();
        Host(view, Canvas, 500, 1.0, _ =>
        {
            var centres = ToolbarParts(view).Select(p => p.Rect.Center.Y).ToList();
            Assert.True(centres.Max() - centres.Min() < 2, string.Join(", ", centres));
        });
    }

    // ── Game State ────────────────────────────────────────────────────────

    private static GameStateView GameState()
    {
        static ConditionLeaf Leaf(string fullName, params string[] p) => new(fullName, p, false, "And");
        var vm = new GameStateViewModel(new GameState(), (_, _) => null);
        vm.Load([[
            // Two names that differ only at the end, as the game's often do.
            Leaf("Boolean IsGlobalValue(String, Operator, Int32)", "b_neketaka_radiant_court_met_the_queen_first", "EqualTo", "1"),
            Leaf("Boolean IsGlobalValue(String, Operator, Int32)", "b_neketaka_radiant_court_met_the_queen_again", "EqualTo", "1"),
            Leaf("Boolean IsCompanionActiveInParty(Guid)", "b1a7e803-0000-0000-0000-000000000000"),
            Leaf("Boolean HasConversationNodeBeenPlayed(String, Int32)", "companion_eder_hub", "3"),
            Leaf("Boolean IsQuestActive(String)", "00_q_neketaka_a_very_long_quest_name"),
            Leaf("Boolean IsInCombat()")]], "poe2");
        return new GameStateView { DataContext = vm };
    }

    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void GameState_ShowsNamesAndButtonsInFull(double scale)
        => Host(GameState(), LeftPane, 2000, scale, AssertNothingCut);

    // Stacking is for large text. At normal size the default pane keeps name and field on one line.
    [AvaloniaFact]
    public void GameState_NamesSitBesideTheirFields_AtNormalSize()
    {
        var view = GameState();
        Host(view, LeftPane, 2000, 1.0, _ =>
        {
            var rows = view.GetVisualDescendants().OfType<LabelFieldPanel>().Where(r => r.IsEffectivelyVisible).ToList();
            Assert.NotEmpty(rows);
            Assert.All(rows, r => Assert.True(r.Children[1].Bounds.X > 0, $"stacked at row width {r.Bounds.Width:0}"));
        });
    }

    [AvaloniaTheory]
    [InlineData(1.0, LeftPane)]
    [InlineData(1.0, 230)]   // the narrowest pane that still keeps name and field side by side
    [InlineData(2.0, LeftPane)]
    public void GameState_EveryChoiceFitsItsBox(double scale, double pane)
    {
        var view = GameState();
        Host(view, pane, 2000, scale, w =>
        {
            var boxes = view.GetVisualDescendants().OfType<ComboBox>().Where(c => c.IsEffectivelyVisible).ToList();
            Assert.Equal(4, boxes.Count);
            for (var option = 0; option < boxes.Max(b => b.ItemCount); option++)
            {
                foreach (var box in boxes.Where(b => option < b.ItemCount)) box.SelectedIndex = option;
                Dispatcher.UIThread.RunJobs();
                w.UpdateLayout();
                AssertNothingCut(w);
            }
        });
    }

    // A name that wraps over three lines must not stretch the box beside it.
    [AvaloniaFact]
    public void GameState_FieldsKeepTheirHeight_BesideAWrappedName()
    {
        var view = GameState();
        Host(view, LeftPane, 2000, 1.0, _ =>
        {
            var fields = view.GetVisualDescendants().OfType<TextBox>().Where(t => t.IsEffectivelyVisible).ToList();
            Assert.Equal(2, fields.Count);
            foreach (var f in fields)
            {
                var name = view.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == AutomationProperties.GetName(f));
                Assert.True(name.TextLayout.TextLines.Count > 1, "the name does not wrap, so this proves nothing");
                Assert.True(f.Bounds.Height <= f.MinHeight + 1, $"field is {f.Bounds.Height:0} high, wants {f.MinHeight:0}");
            }
        });
    }

    [AvaloniaFact]
    public void GameState_StackedButtonsDoNotTouch()
    {
        var view = GameState();
        Host(view, LeftPane, 2000, 2.0, _ =>
        {
            Rect Of(string key) => In(view, view.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == Loc.Get(key)));
            var (clear, undo) = (Of("GameState_ClearAll"), Of("GameState_UndoClear"));
            Assert.True(undo.Y >= clear.Bottom + 4, $"Clear all ends at {clear.Bottom:0}, Undo clear starts at {undo.Y:0}");
        });
    }

    // ── Conversations and Node Details ────────────────────────────────────

    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void ConversationsFilter_ShowsItsPlaceholder(double scale)
        => Host(new GameBrowserView { DataContext = new GameBrowserViewModel(new StubDispatcher()) },
                LeftPane, 600, scale, w =>
        {
            var text = Loc.Get("Placeholder_Filter");
            Assert.DoesNotContain(NoClippedTextTests.Clipped(w), c => c.Text == text);
            // ...nor may the ✕ on top of the box cover its end.
            var hint = w.GetVisualDescendants().OfType<TextBlock>().Single(t => t.IsEffectivelyVisible && t.Text == text);
            var clear = w.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == Loc.Get("AutomationName_ClearFilter"));
            var end = In(w, hint).X + hint.TextLayout.WidthIncludingTrailingWhitespace;
            Assert.True(end <= In(w, clear).X + 0.5, $"placeholder ends at {end:0}, ✕ starts at {In(w, clear).X:0}");
        });

    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void ConversationsFooter_ShowsTheWholeGameName(double scale)
        => Host(new GameBrowserView
                {
                    DataContext = new GameBrowserViewModel(new StubDispatcher()) { GameName = "Pillars of Eternity II: Deadfire" },
                }, LeftPane, 600, scale, AssertNothingCut);

    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void LinkRow_ShowsEveryDisplayValueInFull(double scale)
    {
        var link = new ConnectionViewModel(new ConnectorViewModel(), new ConnectorViewModel());
        var vm   = new NodeDetailViewModel { ActiveGameId = "poe2" };
        var view = new NodeDetailView { DataContext = vm };
        Host(view, RightPane, 900, scale, w =>
        {
            vm.Load(CanvasNavigationServiceTests.MakeNode(1));
            vm.RefreshLinks([link]);
            Dispatcher.UIThread.RunJobs();
            var box = view.GetVisualDescendants().OfType<ComboBox>()
                .Single(c => AutomationProperties.GetName(c) == Loc.Get("AutomationName_LinkQTD"));
            var weight = view.GetVisualDescendants().OfType<NumericUpDown>()
                .Single(c => AutomationProperties.GetName(c) == Loc.Get("Label_LinkWeight"));
            Assert.True(box.ItemCount >= 3);
            for (var i = 0; i < box.ItemCount; i++)
            {
                box.SelectedIndex = i;
                Dispatcher.UIThread.RunJobs();
                w.UpdateLayout();
                var shown = box.GetVisualDescendants().OfType<TextBlock>()
                    .Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToHashSet();
                Assert.NotEmpty(shown);
                Assert.Empty(NoClippedTextTests.Clipped(w).Where(c => shown.Contains(c.Text)).Select(c => $"\"{c.Text}\": {c.Why}"));
                foreach (var c in new Control[] { box, weight })
                    Assert.True(In(view, c) is var r && r.X >= 0 && r.Right <= RightPane, $"{c.GetType().Name} at {In(view, c)}");
                Assert.False(In(view, box).Intersect(In(view, weight)) is { Width: > 0.5, Height: > 0.5 }, "Display and weight overlap");
            }
        });
    }

    // ── Dock chrome ───────────────────────────────────────────────────────

    [AvaloniaTheory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void DockTabsAndPaneButtons_StayInsideTheirPane(double scale)
    {
        var factory = new EditorDockFactory(
            new GameBrowserViewModel(new StubDispatcher()), new ConversationViewModel(new StubDispatcher()),
            new NodeDetailViewModel(), new ConditionSearchViewModel("poe2", () => null, _ => { }, () => { }));
        var layout = factory.CreateLayout();
        factory.InitLayout(layout);
        Host(new DockControl { Factory = factory, Layout = layout }, 1366, 700, scale, w =>
        {
            var panes = w.GetVisualDescendants().OfType<ToolControl>().ToList();
            Assert.Equal(2, panes.Count);
            foreach (var pane in panes)
            {
                var tabs = pane.GetVisualDescendants().OfType<ToolTabStripItem>().ToList();
                Assert.Equal(2, tabs.Count);
                foreach (var tab in tabs)
                {
                    var r = In(pane, tab);
                    Assert.True(r.X >= -0.5 && r.Right <= pane.Bounds.Width + 0.5 && r.Bottom <= pane.Bounds.Height + 0.5,
                        $"tab {tab.DataContext} at {r}, pane {pane.Bounds.Size}");
                }
            }
            var chromes = w.GetVisualDescendants().OfType<ToolChromeControl>().ToList();
            Assert.Equal(2, chromes.Count);
            foreach (var chrome in chromes)
            {
                var title = chrome.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_Title");
                foreach (var name in new[] { "PART_MenuButton", "PART_PinButton", "PART_CloseButton" })
                {
                    var r = In(chrome, chrome.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name));
                    Assert.True(r.Width > 0 && r.Right <= chrome.Bounds.Width + 0.5, $"{name} at {r}, pane {chrome.Bounds.Width:0} wide");
                    Assert.True(In(chrome, title).Right <= r.X + 0.5, $"title {In(chrome, title)} runs into {name} {r}");
                }
            }
        });
    }
}
