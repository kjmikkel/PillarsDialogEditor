using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DialogEditor.Avalonia.Shared.Theming;
using DialogEditor.Avalonia.Views;
using DialogEditor.Core.GameData;
using DialogEditor.Patch.Diff;
using DialogEditor.Tests.Helpers;
using DialogEditor.ViewModels;
using DialogEditor.ViewModels.Resources;
using DialogEditor.ViewModels.Services;

namespace DialogEditor.Tests.Theming;

/// <summary>
/// Text and marks in the states the control library colours for itself: a hovered row, a focused empty
/// box, a switched-on toggle under the pointer. Our tokens looked fine there because they weren't the
/// colours being drawn, so these tests measure the realised controls.
/// </summary>
public class ControlStateContrastTests
{
    public ControlStateContrastTests() => Loc.Configure(new StubStringProvider());

    private static readonly (string Theme, double Text, double Graphic)[] Themes =
        [("Dark", 4.5, 3.0), ("Light", 4.5, 3.0), ("Colourblind", 4.5, 3.0), ("HighContrast", 7.0, 4.5)];

    public static IEnumerable<object[]> ThemeCases() => Themes.Select(t => new object[] { t.Theme, t.Text, t.Graphic });

    private static readonly string[][] States = [[], [":pointerover"], [":focus"], [":pointerover", ":pressed"]];

    // ── Placeholders ─────────────────────────────────────────────────────

    [AvaloniaTheory]
    [MemberData(nameof(ThemeCases))]
    public void Placeholder_IsReadableInEveryState_AndQuieterThanTypedText(string theme, double text, double _) =>
        InTheme(theme, failures =>
        {
            // The fills the views give their boxes, and null for the control library's own.
            string?[] fills = ["Surface.Header", "Surface.Card", "Surface.Input", "Surface.Panel", null];
            foreach (var fill in fills)
                foreach (var make in new Func<TemplatedControl>[] { () => new TextBox { Watermark = "w" }, () => new AutoCompleteBox { Watermark = "w" } })
                {
                    var control = make();
                    if (fill is not null) control.Background = Token(fill);
                    using var host = Show(control);
                    var box = control as TextBox ?? control.GetVisualDescendants().OfType<TextBox>().First();
                    var mark = box.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_Watermark");
                    foreach (var state in States)
                        InState(box, state, () =>
                        {
                            var where = $"{control.GetType().Name} on {fill ?? "its own fill"} {string.Join("", state)}";
                            var ratio = RenderedContrast.OfText(mark);
                            if (ratio < text) failures.Add($"{where}: {ratio:F2} < {text:F1}");
                            var typed = RenderedContrast.Of(Typed(box), Token("Text.Secondary"));
                            if (ratio * 1.2 > typed) failures.Add($"{where}: placeholder {ratio:F2} looks like typed text ({typed:F2})");
                        });
                }
        });

    // Both of a note's boxes sit on the note's own colour rather than on a surface.
    [AvaloniaTheory]
    [MemberData(nameof(ThemeCases))]
    public void NoteBoxes_AreReadableWhileEditing(string theme, double text, double _) =>
        InTheme(theme, failures =>
        {
            foreach (var colour in new[] { "Yellow", "Red", "Green", "Blue", "Purple", "Teal", "Orange" })
            {
                var view = new AnnotationView { DataContext = new AnnotationViewModel { ColorKey = colour, IsEditing = true } };
                using var host = Show(new Border { Background = Token("Canvas.Background"), Child = view, Width = 300, Height = 200 });
                foreach (var box in view.GetVisualDescendants().OfType<TextBox>().ToList())
                {
                    var mark = box.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_Watermark");
                    foreach (var state in States)
                        InState(box, state, () =>
                        {
                            var min = Math.Min(text, 4.5); // as NoteTitlesAreReadable
                            if (RenderedContrast.Of(Typed(box), box.Foreground) is var typed && typed < min)
                                failures.Add($"{colour} {box.Name} {string.Join("", state)} typed: {typed:F2}");
                            if (RenderedContrast.OfText(mark) is var ghost && ghost < min)
                                failures.Add($"{colour} {box.Name} {string.Join("", state)} placeholder: {ghost:F2}");
                        });
                }
            }
        });

    // ── Rows ─────────────────────────────────────────────────────────────

    [AvaloniaTheory]
    [MemberData(nameof(ThemeCases))]
    public void HoveredListRow_KeepsItsTextReadable(string theme, double text, double _) =>
        InTheme(theme, failures =>
        {
            foreach (var window in new Window[] { new FindInProjectWindow(), new SpeakerLineBrowserWindow() })
            {
                var list = window.FindControl<ListBox>("ResultsList")!;
                list.ItemsSource = new[] { "first", "second" };
                using var host = Show(window);
                var row = list.ContainerFromIndex(0)!;
                foreach (var state in States)
                    InState(row, state, () =>
                    {
                        foreach (var label in row.GetVisualDescendants().OfType<TextBlock>())
                            if (RenderedContrast.OfText(label) is var ratio && ratio < text)
                                failures.Add($"{window.GetType().Name} {string.Join("", state)} {string.Join(".", label.Classes)}: {ratio:F2} < {text:F1}");
                    });
            }
        });

    [AvaloniaTheory]
    [MemberData(nameof(ThemeCases))]
    public void ConversationRow_IsReadableHoveredAndSelected(string theme, double text, double graphic) =>
        InTheme(theme, failures =>
        {
            var plain  = Conversation("companion_eder_hub", isNew: false);
            var fresh  = Conversation("my_new_conversation", isNew: true);
            var folder = new ConversationFolderViewModel("companions", [plain, fresh], isExpanded: true);
            var vm = new GameBrowserViewModel(new StubDispatcher());
            vm.Folders.Add(folder);
            var view = new GameBrowserView { DataContext = vm };
            using var host = Show(view);
            var tree = view.GetVisualDescendants().OfType<TreeView>().Single();

            foreach (object item in new object[] { folder, plain, fresh })
                foreach (var selected in new[] { false, true })
                {
                    vm.SelectedTreeItem = selected ? item : null;
                    Dispatcher.UIThread.RunJobs();
                    var row  = (TreeViewItem)tree.TreeContainerFromItem(item)!;
                    var root = row.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_LayoutRoot");
                    foreach (var state in new string[][] { [], [":pointerover"] })
                        InState(root, state, () =>
                        {
                            var name = $"{(item as ConversationItemViewModel)?.DisplayName ?? "folder"}{(selected ? " selected" : "")} {string.Join("", state)}";
                            // The "changed in this project" dot is measured although it is hidden here.
                            foreach (var t in root.GetVisualDescendants().OfType<TextBlock>())
                                if (RenderedContrast.OfText(t) is var ratio && ratio < (t.Classes.Contains("editedMark") ? graphic : text))
                                    failures.Add($"{name} '{t.Text}': {ratio:F2}");
                        });
                }
        });

    [AvaloniaTheory]
    [MemberData(nameof(ThemeCases))]
    public void CheckBox_ShowsInAListRow(string theme, double _, double __) =>
        InTheme(theme, failures =>
        {
            var list = new ListBox
            {
                ItemsSource = new[] { "a", "b" },
                ItemTemplate = new global::Avalonia.Controls.Templates.FuncDataTemplate<string>((_, _) => new CheckBox()),
                SelectedIndex = 0,
            };
            using var host = Show(list);
            foreach (var index in new[] { 0, 1 })
            {
                var box = list.ContainerFromIndex(index)!.GetVisualDescendants().OfType<CheckBox>().Single();
                var outline = box.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "NormalRectangle");
                var tick = box.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Path>().First(p => p.Name == "CheckGlyph");
                foreach (var on in new bool?[] { false, true, null })
                {
                    box.IsChecked = on;
                    foreach (var state in new string[][] { [], [":pointerover"] })
                        InState(box, state, () =>
                        {
                            // Empty, the outline is all there is to see. Ticked, it is the tick on its fill.
                            var ratio = on is false ? RenderedContrast.Of(outline, outline.BorderBrush) : RenderedContrast.Of(tick, tick.Fill);
                            if (ratio < 3.0)
                                failures.Add($"row {index} IsChecked={on?.ToString() ?? "null"} {string.Join("", state)}: {ratio:F2} < 3.0");
                        });
                }
            }
        });

    // A switched-on control is told from a switched-off one by its fill, so the fill has to show against
    // whatever it sits on (WCAG 1.4.11), not only carry a readable mark. It also keeps one colour in every
    // state: a tick that changed from white to black under the pointer looked like a change of setting.
    [AvaloniaTheory]
    [MemberData(nameof(ThemeCases))]
    public void SwitchedOnFill_StandsOutFromEverySurface(string theme, double _, double graphic) =>
        InTheme(theme, failures =>
        {
            foreach (var surface in new[] { "Surface.Window", "Surface.Panel", "Surface.Card", "Surface.Subtle", "Surface.Header" })
            {
                var toggle = new ToggleButton { Content = "t", IsChecked = true };
                var ticked = new CheckBox { IsChecked = true };
                var partly = new CheckBox { IsThreeState = true, IsChecked = null };
                var radio  = new RadioButton { IsChecked = true };
                using var host = Show(new Border { Background = Token(surface), Child = new StackPanel { Children = { toggle, ticked, partly, radio } } });
                var behind = ColourOf(surface);
                var switchedOn = ((ISolidColorBrush)Application.Current!.FindResource("ToggleButtonBackgroundChecked")!).Color;

                void Check(string what, Control control, Func<IBrush?> fill, Func<IBrush?>? rim, Func<IBrush?>? mark)
                {
                    foreach (var state in States)
                        InState(control, state, () =>
                        {
                            var where = $"{what} on {surface} {string.Join("", state)}";
                            var on = ((ISolidColorBrush)fill()!).Color;
                            if (on != switchedOn) failures.Add($"{where}: fill is {on}");
                            if (rim is not null && ((ISolidColorBrush)rim()!).Color is var edgeColour && edgeColour != on)
                                failures.Add($"{where}: rim is {edgeColour}, fill {on}");
                            if (Wcag.ContrastRatio(Wcag.Over(on, behind), behind) is var edge && edge < graphic)
                                failures.Add($"{where}: fill {edge:F2} < {graphic:F1}");
                            if (mark is not null && Wcag.ContrastRatio(((ISolidColorBrush)mark()!).Color, on) is var ink && ink < graphic)
                                failures.Add($"{where}: mark {ink:F2} < {graphic:F1}");
                        });
                }

                var face = Part<global::Avalonia.Controls.Presenters.ContentPresenter>(toggle, "PART_ContentPresenter");
                Check("toggle", toggle, () => face.Background, null, null); // its text is measured below
                foreach (var (name, box) in new[] { ("ticked box", ticked), ("part-ticked box", partly) })
                    Check(name, box, () => Part<Border>(box, "NormalRectangle").Background, () => Part<Border>(box, "NormalRectangle").BorderBrush,
                          () => Part<global::Avalonia.Controls.Shapes.Path>(box, "CheckGlyph").Fill);
                Check("radio button", radio, () => Part<global::Avalonia.Controls.Shapes.Ellipse>(radio, "CheckOuterEllipse").Fill,
                      () => Part<global::Avalonia.Controls.Shapes.Ellipse>(radio, "CheckOuterEllipse").Stroke,
                      () => Part<global::Avalonia.Controls.Shapes.Ellipse>(radio, "CheckGlyph").Fill);
            }
        });

    // Compare Versions shows an expanded conversation as a switched-on chip. On the selected row the chip
    // has to show against the highlight, by its fill or by an edge of its own.
    [AvaloniaTheory]
    [MemberData(nameof(ThemeCases))]
    public void ExpandedConversation_ShowsOnTheSelectedRow(string theme, double _, double graphic) =>
        InTheme(theme, failures =>
        {
            AppSettings.DiffWindowSeen = true; // or the window opens its help on top
            var window = new DiffWindow();
            var list = window.FindControl<ListBox>("ChangedList")!;
            list.ItemsSource = new[] { new ConversationChangeViewModel(new ConversationChange("conv", [1], [], [])) { IsExpanded = true } };
            using var host = Show(window);
            list.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            var chip = list.ContainerFromIndex(0)!.GetVisualDescendants().OfType<ToggleButton>().Single(t => t.Classes.Contains("diff-conversation"));
            var face = Part<global::Avalonia.Controls.Presenters.ContentPresenter>(chip, "PART_ContentPresenter");
            var row = ColourOf("Selection.Background");
            double Against(IBrush? brush) => brush is ISolidColorBrush b ? Wcag.ContrastRatio(Wcag.Over(b.Color, row), row) : 1;
            foreach (var state in States)
                InState(chip, state, () =>
                {
                    var best = Math.Max(Against(face.Background), face.BorderThickness.Left >= 1 ? Against(face.BorderBrush) : 1);
                    if (best < graphic) failures.Add($"{string.Join("", state)}: {best:F2} < {graphic:F1}");
                });
        });

    // ── Toggles and links ────────────────────────────────────────────────

    [AvaloniaTheory]
    [MemberData(nameof(ThemeCases))]
    public void SwitchedOnToggle_IsReadableInEveryState(string theme, double text, double _) =>
        EveryState(theme, text, () => new ToggleButton { Content = new TextBlock { Text = "t" }, IsChecked = true });

    [AvaloniaTheory]
    [MemberData(nameof(ThemeCases))]
    public void Link_IsReadableInEveryState(string theme, double text, double _) =>
        EveryState(theme, text, () => new HyperlinkButton { Content = new TextBlock { Text = "t" } });

    private static void EveryState(string theme, double min, Func<Control> make) =>
        InTheme(theme, failures =>
        {
            foreach (var surface in new[] { "Surface.Window", "Surface.Panel" })
            {
                var control = make();
                using var host = Show(new Border { Background = Token(surface), Child = control });
                var label = control.GetVisualDescendants().OfType<TextBlock>().First();
                foreach (var state in States)
                    InState(control, state, () =>
                    {
                        if (RenderedContrast.OfText(label) is var ratio && ratio < min)
                            failures.Add($"{surface} {string.Join("", state)}: {ratio:F2} < {min:F1}");
                    });
            }
        });

    // ── Which colour goes on which surface ───────────────────────────────

    // Reads the markup, so it also covers windows no test opens. A Transparent background is see-through,
    // and a background or colour that is bound isn't known here; the tests above cover those.
    [AvaloniaTheory]
    [MemberData(nameof(ThemeCases))]
    public void EveryTextColour_IsReadableOnTheSurfaceItIsNestedIn(string theme, double text, double graphic) =>
        InTheme(theme, failures =>
        {
            foreach (var (file, element) in MarkupScan.Elements())
            {
                if (TokenName(Attr(element, "Foreground")) is not { } fg) continue;
                var own = Attr(element, "Background");
                if (TokenName(own is "" or "Transparent" ? NearestBackground(element) : own) is not { } bg) continue;

                var under = Wcag.Over(ColourOf(bg), ColourOf("Canvas.Background"));
                var ratio = Wcag.ContrastRatio(Wcag.Over(ColourOf(fg), under), under);
                var label = Attr(element, "Text") + Attr(element, "Content");
                if (ratio < (label.Length is 1 or 2 ? graphic : text)) // "●", "✕": a mark, not text
                    failures.Add($"{file}: {fg} on {bg} {ratio:F2}  {element.Name.LocalName} {label}");
            }
        });

    // White only reads on the dark accent fills. The severity and diff fills are bright in most themes,
    // so they come with a text colour of their own.
    [Fact]
    public void WhiteText_IsNotUsedOnSeverityOrDiffFills()
    {
        string[] bright = ["Severity", "DiffStatusToBrush", "Brush.Diff."];
        var offenders = MarkupScan.Elements()
            .Where(m => Attr(m.Element, "Foreground").Contains("Brush.Text.OnAccent}"))
            .Where(m => bright.Any(s => (Attr(m.Element, "Background") is { Length: > 0 } own ? own : NearestBackground(m.Element)).Contains(s)))
            .Select(m => $"{m.File}: {m.Element.Name.LocalName} {Attr(m.Element, "Text")}{Attr(m.Element, "Content")}");
        Report("Brush.Text.OnAccent on a bright fill (use Brush.Text.OnSeverity or Brush.Diff.Glyph)", offenders);
    }

    // A colour key is only a key if its squares are the colours it explains.
    [Theory]
    [InlineData("DiffWindow.axaml")]
    [InlineData("DiffHelpWindow.axaml")]
    public void CompareVersionsColourKey_UsesTheDiffFills(string file)
    {
        var squares = MarkupScan.Elements()
            .Where(m => m.File == file && m.Element.Name.LocalName == "Border" && Attr(m.Element, "Width") is "10" or "12")
            .Where(m => m.File == file && m.Element.Name.LocalName == "Border")
            .Select(m => Attr(m.Element, "Background")).ToList();
        Assert.Equal(new[] { "Added", "Changed", "Removed" }.Select(k => $"{{DynamicResource Brush.Diff.{k}.Fill}}"), squares);
    }

    // The shared styles do nothing in an app that doesn't include them.
    [Fact]
    public void ThePatcherIncludesEverySharedStyleTheEditorDoes()
    {
        static List<string> Shared(string project) => XDocument
            .Load(Path.Combine(MarkupScan.SolutionRoot(), project, "App.axaml")).Descendants()
            .Where(e => e.Name.LocalName == "StyleInclude").Select(e => (string)e.Attribute("Source")!)
            .Where(s => s.StartsWith("avares://DialogEditor.Avalonia.Shared/")).ToList();
        Assert.Contains(Shared("DialogEditor.Avalonia"), s => s.EndsWith("/ControlStates.axaml"));
        Assert.Equal(Shared("DialogEditor.Avalonia"), Shared("DialogEditor.PatchManager"));
    }

    private static string? TokenName(string value) =>
        System.Text.RegularExpressions.Regex.Match(value, @"^\{(?:Dynamic|Static)Resource Brush\.([^}]+)\}$") is { Success: true } m ? m.Groups[1].Value : null;

    private static Color ColourOf(string token) => ((ISolidColorBrush)Token(token)).Color;

    private static string Attr(XElement e, string name) => (string?)e.Attribute(name) ?? "";

    /// <summary>The background an element is drawn on: the closest ancestor that sets one, also as a property element.</summary>
    private static string NearestBackground(XElement e) => e.Ancestors()
        .Select(a => Attr(a, "Background") is { Length: > 0 } b ? b
            : a.Elements().FirstOrDefault(c => c.Name.LocalName == a.Name.LocalName + ".Background")?.ToString() ?? "")
        .FirstOrDefault(b => b.Length > 0 && b != "Transparent") ?? "";

    private static void Report(string rule, IEnumerable<string> offenders)
    {
        var list = offenders.ToList();
        Assert.True(list.Count == 0, rule + ":\n" + string.Join("\n", list));
    }

    // ── Plumbing ─────────────────────────────────────────────────────────

    private static void InTheme(string theme, Action<List<string>> check)
    {
        try
        {
            new ThemeApplier().Apply(theme);
            var failures = new List<string>();
            check(failures);
            Assert.True(failures.Count == 0, $"{theme} contrast failures:\n" + string.Join("\n", failures));
        }
        finally { new ThemeApplier().Apply("Dark"); }
    }

    /// <summary>Puts the control in a state the headless platform can't reach with a real pointer, then measures.</summary>
    private static void InState(Control control, string[] state, Action measure)
    {
        void Set(bool on) { foreach (var s in state) ((IPseudoClasses)control.Classes).Set(s, on); Dispatcher.UIThread.RunJobs(); }
        Set(true);
        try { measure(); } finally { Set(false); }
    }

    private sealed record Host(Window Window) : IDisposable { public void Dispose() => Window.Close(); }

    private static Host Show(Control control)
    {
        var window = control as Window ?? new Window { Content = control, Width = 400, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return new Host(window);
    }

    private static T Part<T>(Control control, string name) where T : Control =>
        control.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static Visual Typed(TextBox box) =>
        box.GetVisualDescendants().OfType<global::Avalonia.Controls.Presenters.TextPresenter>().Single();

    private static IBrush Token(string key) => (IBrush)Application.Current!.FindResource("Brush." + key)!;

    private static ConversationItemViewModel Conversation(string name, bool isNew) =>
        new(new ConversationFile(name, $@"companions\{name}.conversation", "companions", $@"companions\{name}.stringtable"), isNew: isNew);
}
