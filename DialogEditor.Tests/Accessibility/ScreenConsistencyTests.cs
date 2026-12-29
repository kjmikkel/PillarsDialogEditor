using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DialogEditor.Avalonia.Shared;
using DialogEditor.Tests.Helpers;

namespace DialogEditor.Tests.Accessibility;

/// <summary>
/// GitHub issue 389: small differences between screens, each harmless alone, that together make the app
/// feel like several apps. Where a rule can be stated for every window it is checked for every window.
/// </summary>
public class ScreenConsistencyTests
{
    private static readonly ILookup<string, string> Texts = UiMarkup.Strings().ToLookup(s => s.Key, s => s.Text);
    private static string Text(string key) => Assert.Single(Texts[key].Distinct());

    // First: the Patcher has a MainWindow.axaml too, and the editor's project is read first.
    private static XDocument View(string file) => UiMarkup.Views().First(v => v.File == file).Doc;
    private static IEnumerable<XElement> All(XDocument doc, string tag) => doc.Descendants().Where(e => e.Name.LocalName == tag);
    private static string[] Classes(XElement e) => ((string?)e.Attribute("Classes") ?? "").Split(' ');

    // ── Help ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void EveryMenuShortcut_IsInTheLegend()
    {
        var legend = All(View("LegendWindow.axaml"), "TextBlock")
            .Select(t => UiMarkup.ResourceKey(t, "Text")).OfType<string>().Select(Text).ToHashSet();
        var gestures = All(View("MainWindow.axaml"), "AccessibleMenuItem")
            .Select(m => (string?)m.Attribute("InputGesture")).OfType<string>().ToList();
        Assert.True(gestures.Count > 10);
        Assert.Empty(gestures.Where(g => !legend.Contains(g)));
    }

    [Fact]
    public void EveryMenuItem_ExplainsItself()
    {
        var tips = All(View("MainWindow.axaml"), "AccessibleMenuItem")
            .Select(m => UiMarkup.ResourceKey(m, "ToolTip.Tip")).OfType<string>().ToList();
        Assert.Empty(tips.GroupBy(t => t).Where(g => g.Count() > 1).Select(g => g.Key));
        // Nor borrows the help of a button inside the window it opens.
        var inside = All(View("RepDispositionBalanceWindow.axaml"), "Button")
            .Select(b => UiMarkup.ResourceKey(b, "ToolTip.Tip")).ToList();
        Assert.Empty(tips.Intersect(inside));
    }

    [AvaloniaFact]
    public void ThemePreview_ShowsItsButtonsInColour_ButTheyDoNothing()
    {
        var window = new ThemeOnboardingWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var samples = window.GetVisualDescendants().OfType<Button>()
                .Where(b => b.FindAncestorOfType<Border>() is not null && b.Name is null && b.IsEffectivelyVisible
                            && b.Content is string s && s.Length > 0 && b.FindAncestorOfType<ComboBox>() is null).ToList();
            Assert.Equal(3, samples.Count);
            Assert.All(samples, b =>
            {
                Assert.True(b.IsEffectivelyEnabled, $"{b.Content} is greyed out");
                Assert.False(b.Focusable);
                Assert.False(b.IsHitTestVisible);
            });
        }
        finally { window.Close(); }
    }

    // ── Names ────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Menu_TagReference", "TagRef_Title")]
    [InlineData("Menu_History", "HistoryWindow_Title")]
    [InlineData("Menu_Attribution", "BlameWindow_Title")]
    [InlineData("Menu_ValidateVO", "VoValidation_Title")]
    [InlineData("Menu_ValidateTextTags", "TextTagValidation_Title")]
    [InlineData("Menu_BrowseSpeakerLines", "SpeakerLines_Title")]
    [InlineData("Menu_ExportConversation", "ExportConversations_Title")]
    [InlineData("Menu_View_ConditionSearch", "CondSearch_Title")]
    [InlineData("Menu_FindReplace", "FindReplace_Title")]
    [InlineData("Menu_BatchReplace", "BatchReplace_Title")]
    [InlineData("Menu_FindInProject", "FindInProject_Title")]
    [InlineData("Menu_FlowAnalytics", "FlowAnalytics_Title")]
    [InlineData("Menu_RepDispositionBalance", "RepBalance_Title")]
    [InlineData("Menu_Changelog", "Changelog_Title")]
    [InlineData("Menu_About", "About_Title")]
    public void AMenuItem_AndWhatItOpens_ShareAName(string menu, string title) =>
        Assert.Equal(Text(menu).TrimEnd('…'), Text(title));

    [Fact]
    public void BatchVoiceOver_HasOneName()
    {
        Assert.StartsWith(Text("Menu_BatchImportVo").TrimEnd('…') + " — ", Text("BatchVoImport_Title_Single"));
        Assert.StartsWith(Text("Menu_BatchImportVo").TrimEnd('…') + " — ", Text("BatchVoImport_Title_All"));
    }

    [Fact]
    public void NodeDetailsGroups_AreAllInCapitals()
    {
        var groups = Texts.Where(g => g.Key.StartsWith("Label_Group")).Select(g => g.First()).ToList();
        Assert.True(groups.Count >= 6);
        Assert.Empty(groups.Where(t => t != t.ToUpperInvariant()));
    }

    [Fact]
    public void SpeakerLines_CallsALineALine()
    {
        var headers = All(View("SpeakerLineBrowserWindow.axaml"), "TextBlock").Where(t => Classes(t).Contains("col-header"))
            .Select(t => UiMarkup.ResourceKey(t, "Text")).OfType<string>().Select(Text).ToList();
        Assert.Contains("Line", headers);
        Assert.DoesNotContain("Match", headers);
    }

    // "Keep" and "Decide later" stay: those dialogs ask a question, and that is one of its answers.
    [Theory]
    [InlineData("UnsavedChanges_Cancel")]
    [InlineData("ConflictDialog_Cancel")]
    public void NotGoingAhead_IsCalledCancel(string key) => Assert.Equal("Cancel", Text(key));

    [Fact]
    public void ImportingVoiceOver_HasALabel_NotOnlyAPicture()
    {
        var button = Assert.Single(All(View("NodeDetailView.axaml"), "Button"),
            b => ((string?)b.Attribute("Command"))?.Contains("ImportVoCommand") == true);
        Assert.Equal("Import voice-over…", Text(UiMarkup.ResourceKey(button, "Content")!));
    }

    // ── Settings ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Settings_AreGroupedUnderHeadings_AsInThePatcher()
    {
        string[] Headings(string file) => All(View(file), "TextBlock").Where(t => Classes(t).Contains("sectionHeader"))
            .Select(t => Text(UiMarkup.ResourceKey(t, "Text")!)).ToArray();
        var patcher = Headings("PatchManagerSettingsWindow.axaml");
        Assert.Contains("Text size", patcher);
        // Privacy mode is a View menu item in the editor.
        Assert.Empty(patcher.Except(Headings("SettingsWindow.axaml")).Except(["Privacy"]));
    }

    // ── Windows and buttons ──────────────────────────────────────────────────────

    // The mode chooser opens before there is an app window to belong to, and asks for a choice.
    private static List<(string File, XDocument Doc)> ToolWindows() => UiMarkup.Views()
        .Where(v => v.File != "ModeChooserWindow.axaml" && v.Doc.Root!.Attributes()
            .Any(a => a.Name.LocalName == "EscapeCloses.IsEnabled" && a.Value == "True")).ToList();

    [Fact]
    public void EveryToolWindow_HasACloseButton()
    {
        var tools = ToolWindows();
        Assert.True(tools.Count >= 18, $"{tools.Count} tool windows found");
        Assert.Empty(tools.Where(v => !All(v.Doc, "Button").Any(b =>
                UiMarkup.ResourceKey(b, "Content") is { } key && Text(key) == "Close"))
            .Select(v => v.File));
    }

    [Fact]
    public void ToolWindows_AreDeclaredCentredOnTheirOwner()
    {
        Assert.Empty(ToolWindows()
            .Where(v => v.File != "LegendWindow.axaml")   // reopens where it was left
            .Where(v => (string?)v.Doc.Root!.Attribute("WindowStartupLocation") != "CenterOwner")
            .Select(v => v.File));
    }

    [Fact]
    public void EveryTextButton_HasAStyledKind()
    {
        // The default grey is Fluent's, not the theme's. A button with a picture for a label, or a fill
        // of its own (green Search, the red Restore bar), is not a plain text button.
        var offenders = UiMarkup.Views().SelectMany(v => All(v.Doc, "Button")
            .Where(b => b.Attribute("Background") is null
                        && !Classes(b).Intersect(["primary", "secondary", "caution", "destructive"]).Any()
                        && (UiMarkup.ResourceKey(b, "Content") is not null || (((string?)b.Attribute("Content"))?.EndsWith("Label}") ?? false)))
            .Select(b => $"{v.File}: {(string?)b.Attribute("Content")}")).ToList();
        Assert.True(offenders.Count == 0, "Add Classes=\"secondary\" (Resources/Buttons.axaml):\n" + string.Join("\n", offenders));
    }
}
