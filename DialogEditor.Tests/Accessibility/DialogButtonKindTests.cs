using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DialogEditor.Avalonia.Shared;
using DialogEditor.Tests.Helpers;

namespace DialogEditor.Tests.Accessibility;

/// <summary>
/// GitHub issue 388: a button's colour says what it risks, the same way in every dialog. Red loses
/// data, amber goes ahead despite a risk, blue is the ordinary action. The looks are style classes
/// (Resources/Buttons.axaml), and Enter always has a button to press that loses nothing.
/// </summary>
public class DialogButtonKindTests
{
    private static string[] Classes(XElement e) => ((string?)e.Attribute("Classes") ?? "").Split(' ');

    private static IEnumerable<(string File, XElement Button)> Buttons() =>
        UiMarkup.Views().SelectMany(v => v.Doc.Descendants()
            .Where(e => e.Name.LocalName == "Button").Select(b => (v.File, b)));

    [Theory]
    [InlineData("UnsavedChanges_Discard", "destructive")]
    [InlineData("AutosaveRestore_Discard", "destructive")]
    [InlineData("AutosaveRestore_ConfirmDiscardYes", "destructive")]
    [InlineData("ForceDelete_Confirm", "destructive")]
    [InlineData("RecentMissing_Remove", "destructive")]
    [InlineData("AliasImport_Overwrite", "destructive")]   // the recording other nodes share
    [InlineData("ConflictDialog_Force", "caution")]
    public void AButtonThatRisksSomething_HasItsKind(string contentKey, string kind)
    {
        var button = Assert.Single(Buttons(), b => UiMarkup.ResourceKey(b.Button, "Content") == contentKey).Button;
        Assert.Contains(kind, Classes(button));
    }

    [Fact]
    public void NoButtonPaintsItsKindByHand()
    {
        string[] fills = ["Brush.Button.Primary", "Brush.Button.Caution", "Brush.Button.Destructive"];
        bool Painted(string? value) => value is not null && fills.Any(value.Contains);

        var offenders = UiMarkup.Views()
            // Its sample buttons show a theme that is not the running one, so they can't use the app's styles.
            .Where(v => v.File != "ThemeOnboardingWindow.axaml")
            .SelectMany(v => v.Doc.Descendants().Where(e =>
                    e.Name.LocalName == "Button" && Painted((string?)e.Attribute("Background"))
                    || e.Name.LocalName == "Setter" && (string?)e.Attribute("Property") == "Background" && Painted((string?)e.Attribute("Value")))
                .Select(e => $"{v.File}: {(string?)e.Attribute("Content") ?? (string?)e.Parent?.Attribute("Selector")}"))
            .ToList();
        Assert.True(offenders.Count == 0,
            "Use Classes=\"primary\", \"caution\" or \"destructive\" (Resources/Buttons.axaml):\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void EveryDialogWithAWayOut_HasADefaultButton_ThatLosesNothing()
    {
        // Only a report to read, copy or send: a stray Enter must not close it.
        string[] noDefault = ["ExceptionReportWindow.axaml"];
        // Decided per use, in code: see ConfirmDialog_GivesEnterToTheSafeButton.
        string[] inCode = ["ConfirmDialog.axaml"];

        var problems = new List<string>();
        var dialogs = UiMarkup.Views().Where(v => v.Doc.Root!.Name.LocalName == "Window").ToList();
        var checkedDialogs = 0;
        foreach (var (file, doc) in dialogs)
        {
            var buttons = doc.Descendants().Where(e => e.Name.LocalName == "Button").ToList();
            var defaults = buttons.Where(b => (string?)b.Attribute("IsDefault") == "True").ToList();
            if (defaults.Any(b => Classes(b).Intersect(["caution", "destructive"]).Any()))
                problems.Add($"{file}: Enter would press a risky button");
            if (noDefault.Contains(file) || inCode.Contains(file)) continue;
            if (!buttons.Any(b => (string?)b.Attribute("IsCancel") == "True") && file != "ModeChooserWindow.axaml") continue;
            checkedDialogs++;
            if (defaults.Count != 1) problems.Add($"{file}: {defaults.Count} default buttons");
        }
        Assert.True(checkedDialogs >= 15, $"only {checkedDialogs} dialogs checked");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [AvaloniaTheory]
    [InlineData(ConfirmKind.Ordinary, "primary", true)]
    [InlineData(ConfirmKind.Risky, "caution", false)]
    [InlineData(ConfirmKind.LosesData, "destructive", false)]
    public void ConfirmDialog_ShowsItsKind_AndGivesEnterToTheSafeButton(ConfirmKind kind, string look, bool enterConfirms)
    {
        var dialog = new ConfirmDialog("Title", "Message", "Go", kind, details: null);
        var confirm = dialog.FindControl<Button>("ConfirmButton")!;
        var cancel = dialog.FindControl<Button>("CancelButton")!;
        Assert.Contains(look, confirm.Classes);
        Assert.Equal(enterConfirms, confirm.IsDefault);
        Assert.Equal(!enterConfirms, cancel.IsDefault);
        Assert.Contains("secondary", cancel.Classes);
    }

    private static Color Token(string key)
    {
        Assert.True(Application.Current!.TryGetResource(key, null, out var r), key);
        return ((ISolidColorBrush)r!).Color;
    }

    // Fluent repaints a button from its own pale brushes on hover and press, which would turn the red
    // to grey just as the pointer arrives.
    [AvaloniaTheory]
    [InlineData("primary", "Brush.Button.Primary.Background")]
    [InlineData("caution", "Brush.Button.Caution.Background")]
    [InlineData("destructive", "Brush.Button.Destructive.Background")]
    public void AKindKeepsItsColour_OnHoverAndPress(string kind, string fill)
    {
        var button = new Button { Content = "Go", Classes = { kind } };
        var window = new Window { Content = button };
        try
        {
            window.Show();
            foreach (var state in new[] { "", ":pointerover", ":pressed" })
            {
                if (state != "") ((IPseudoClasses)button.Classes).Add(state);
                Dispatcher.UIThread.RunJobs();
                var face = button.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");
                Assert.Equal(Token(fill), ((ISolidColorBrush)face.Background!).Color);
                Assert.Equal(Token("Brush.Text.OnAccent"), ((ISolidColorBrush)face.Foreground!).Color);
            }
        }
        finally { window.Close(); }
    }
}
