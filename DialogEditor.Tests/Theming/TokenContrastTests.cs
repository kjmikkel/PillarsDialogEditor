using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using DialogEditor.Avalonia.Shared.Theming;

namespace DialogEditor.Tests.Theming;

/// <summary>
/// Contrast of the Brush.* tokens on the surfaces they are really drawn on, in every theme.
/// PaletteContrastTests compares primitives, so it can't see a token pointed at the wrong primitive or
/// a half-transparent colour. Here each background is a stack, front to back, that is blended first.
/// </summary>
public class TokenContrastTests
{
    private sealed record Pair(string Fg, bool Text, params string[] Backgrounds)
    {
        public override string ToString() => $"{Fg} on {string.Join(" over ", Backgrounds)}";
    }

    private static readonly string[] Surfaces =
        ["Surface.Window", "Surface.Panel", "Surface.Card", "Surface.Input", "Surface.Inset"];

    // Coloured text says something (missing, changed, failed), so it has to be readable wherever a view
    // puts it, not only on the card it was first tuned for.
    private static readonly string[] ColouredText =
    [
        "Severity.Warning", "Severity.Error",
        "Text.Status.New", "Text.Status.Added", "Text.Status.Changed", "Text.Status.Removed",
        "Text.Status.Success", "Text.Status.Error", "Text.Status.Pending",
        "Text.Meta.Commit", "Text.Info", "Text.Highlight", "Text.Link", "Text.Link.Subtle",
        "Syntax.Condition", "Syntax.Script", "Syntax.Code",
    ];

    private static readonly string[] NoteColours = ["Yellow", "Red", "Green", "Blue", "Purple", "Teal", "Orange"];

    private static IEnumerable<Pair> Pairs()
    {
        foreach (var fg in ColouredText)
            foreach (var surface in Surfaces)
                yield return new(fg, true, surface);

        foreach (var kind in new[] { "Added", "Changed", "Removed" })
        {
            yield return new($"Diff.{kind}.Fill", false, "Canvas.Background"); // outline round a node
            yield return new($"Diff.{kind}.Fill", false, "Surface.Panel");     // list swatch, colour key
            yield return new($"Diff.{kind}.Fill", false, "Surface.Window");    // help window's colour key
            yield return new("Diff.Glyph", true, $"Diff.{kind}.Fill");         // + ~ − in the node's badge
        }

        yield return new("Text.OnSeverity", true, "Severity.Warning");
        yield return new("Text.OnSeverity", true, "Severity.Error");

        // Conversations tree, and any other list, with the pointer on a row.
        foreach (var fg in new[] { "Text.Primary", "Text.Secondary", "Text.Status.New" })
            yield return new(fg, true, "Row.Hover", "Surface.Subtle");
        yield return new("Text.Status.Changed", false, "Row.Hover", "Surface.Subtle");
        foreach (var fg in new[] { "Text.Primary", "Text.Secondary", "Text.Muted.Light" })
            foreach (var surface in Surfaces)
                yield return new(fg, true, "Row.Hover", surface);

        yield return new("Text.Hint", true, "Conflict.Mine.Background");
        yield return new("Text.Hint", true, "Conflict.Theirs.Background");
        yield return new("Text.Hint", true, "Canvas.Background");
        yield return new("Text.Female.Dim", true, "Surface.Card");
        yield return new("Text.Female.Dim", true, "Surface.Panel");
        yield return new("Validation.Text", true, "Validation.Background");
    }

    [AvaloniaTheory]
    [InlineData("Dark", 4.5, 3.0)]
    [InlineData("Light", 4.5, 3.0)]
    [InlineData("Colourblind", 4.5, 3.0)]
    [InlineData("HighContrast", 7.0, 4.5)]
    public void TokensAreReadableWhereTheyAreDrawn(string theme, double textMin, double graphicMin)
    {
        AssertPairs(theme, Pairs(), p => p.Text ? textMin : graphicMin);
    }

    // The title bar is a tint over the note's own tint over the canvas. HighContrast keeps its tints
    // light so nodes show through, so it is held to AA here and not to the 7:1 it uses elsewhere.
    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    [InlineData("Colourblind")]
    [InlineData("HighContrast")]
    public void NoteTitlesAreReadable(string theme) =>
        AssertPairs(theme, NoteColours.Select(c => new Pair("Text.OnAccent", true,
            $"Annotation.{c}.Header", $"Annotation.{c}.Fill", "Canvas.Background")), _ => 4.5);

    private static void AssertPairs(string theme, IEnumerable<Pair> pairs, Func<Pair, double> min)
    {
        try
        {
            new ThemeApplier().Apply(theme);
            var failures = new List<string>();
            foreach (var p in pairs)
            {
                if (p.Backgrounds.Append(p.Fg).FirstOrDefault(k => Token(k) is null) is { } missing)
                {
                    failures.Add($"{p}: Brush.{missing} is not defined");
                    continue;
                }
                var bg = p.Backgrounds.Reverse().Select(k => Token(k)!.Value).Aggregate((under, over) => Wcag.Over(over, under));
                var ratio = Wcag.ContrastRatio(Wcag.Over(Token(p.Fg)!.Value, bg), bg);
                if (ratio < min(p)) failures.Add($"{p}: {ratio:F2} < {min(p):F1}");
            }
            Assert.True(failures.Count == 0, $"{theme} contrast failures:\n" + string.Join("\n", failures));
        }
        finally { new ThemeApplier().Apply("Dark"); }
    }

    private static Color? Token(string key) =>
        Application.Current!.TryGetResource("Brush." + key, Application.Current!.ActualThemeVariant, out var v)
            ? (v as ISolidColorBrush)?.Color : null;
}
