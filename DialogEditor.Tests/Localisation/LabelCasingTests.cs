using System.Text.RegularExpressions;
using DialogEditor.Tests.Helpers;

namespace DialogEditor.Tests.Localisation;

/// <summary>
/// One capitalisation rule: Title Case for menu items, window titles and dock tabs (a tab carries
/// the name of its View menu item), sentence case for everything else. "Condition search" sat next
/// to "Reset Layout" in one menu, and "Save to Project" next to "Restore unsaved changes" on buttons.
///
/// The rule follows where a string is used, not what its key is called, so a string used both as
/// a menu item and as a button needs two keys.
/// </summary>
public partial class LabelCasingTests
{
    // Titles handed to a window, a confirm dialog or the system's file picker from code, where
    // markup can't show the use. Add a new one here.
    private static readonly string[] TitlesSetInCode =
    [
        "Dialog_NewProject", "Dialog_OpenProject", "Dialog_SaveProjectAs", "Dialog_MergeProjects",
        "Dialog_ImportConversation", "Dialog_NewConversation_Title", "Dialog_SelectFolder",
        "Dialog_SelectBackupFolder", "Settings_BackupDirectoryTitle", "Sample_SelectFolder",
        "UiImport_FolderTitle", "VoImport_PickerTitle", "Export_PickFileTitle", "Export_PickFolderTitle",
        "Localization_ExportPickerTitle", "Localization_ImportPickerTitle",
        "BranchName_NewTitle", "BranchName_RenameTitle",
        "RestoreUnrestored_Title", "TestOverPatcher_Title", "Schema_TooNew_Title",
        "BatchVoImport_Title_Single", "BatchVoImport_Title_All",
        "WindowTitle_ConditionEditor", "WindowTitle_ScriptEditor",
        "PatchManager_RemoveAllConfirm_Title", "PatchManager_ExternalChanges_Title",
        "PatchManager_GameUpdateHelp_Title", "PatchManager_AddProjects_PickerTitle",
        "PatchManager_SaveLoadOrder_PickerTitle", "PatchManager_LoadLoadOrder_PickerTitle",
    ];

    // Not a command but the note an empty submenu shows.
    private static readonly HashSet<string> NotACommand = ["Menu_RecentProjectsEmpty"];

    private static readonly HashSet<string> SmallWords =
        ["a", "an", "the", "and", "or", "but", "for", "to", "in", "on", "of", "by", "at", "as"];

    // Words that keep their capital in sentence case.
    private static readonly HashSet<string> Names =
        ["GUIDs", "GitHub", "LibreOffice", "Wwise", "Yarn", "Spinner", "Articy", "Draft", "Deadfire", "Git"];

    // Field labels and option names. Shown by bindings or TextBlocks, so listed by key.
    private static readonly Regex FieldLabels = new(
        "^(PropertyRow_|Option_(NpcLine|PlayerChoice)$|NodeDetail_(PlayerChoice|NpcLine)$|"
        + "BatchReplace_Field_(DefaultText|FemaleText)$|Theme_Name_|Label_BranchGroupTitle$)");

    // The docking library's own menus; it looks these keys up itself.
    private static readonly Regex DockMenus = new("^(DocumentTabStripItem|ToolPinItemControl|ToolChromeControl|ToolTabStripItem)");

    [GeneratedRegex(@"[\p{L}][\p{L}\p{N}'’]*")]
    private static partial Regex Word();

    private static List<string> Words(string text) =>
        Word().Matches(text.Replace("_", "")).Select(m => m.Value).ToList();

    private static bool IsTitleCase(string text)
    {
        // An em dash or a bracket starts a new phrase, whose first word is capitalised too.
        foreach (var phrase in text.Split('—', '(', ')'))
        {
            var words = Words(phrase);
            for (var i = 0; i < words.Count; i++)
            {
                var small = i > 0 && i < words.Count - 1 && SmallWords.Contains(words[i]);
                if (!small && !char.IsUpper(words[i][0])) return false;
            }
        }
        return true;
    }

    private static bool IsSentenceCase(string text)
    {
        var words = Words(text);
        return words.Skip(1).All(w =>
            !char.IsUpper(w[0]) || Names.Contains(w) || (w.Length > 1 && w.All(c => !char.IsLower(c))));
    }

    private static List<string> KeysUsedAs(string attribute, params string[] elements) =>
        UiMarkup.Views()
            .SelectMany(v => v.Doc.Descendants())
            .Where(e => elements.Contains(e.Name.LocalName))
            .Select(e => UiMarkup.ResourceKey(e, attribute))
            .OfType<string>().Distinct().ToList();

    private static void AssertEvery(IEnumerable<string> keys, Func<string, bool> rule, string message)
    {
        var strings = UiMarkup.Strings().ToLookup(s => s.Key, s => s.Text);
        var offenders = keys.Distinct().Where(k => !NotACommand.Contains(k))
            .SelectMany(k => strings.Contains(k)
                ? strings[k].Where(t => !rule(t)).Select(t => $"{k}: \"{t}\"")
                : [$"{k}: no such string"])
            .ToList();
        Assert.True(offenders.Count == 0, message + " Offenders:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void MenuItemsAreInTitleCase()
    {
        var keys = KeysUsedAs("Header", "MenuItem", "AccessibleMenuItem");
        Assert.True(keys.Count >= 50, $"Only {keys.Count} menu items found: the scan no longer sees the menus.");
        var dock = UiMarkup.Strings().Select(s => s.Key).Where(k => DockMenus.IsMatch(k));
        AssertEvery(keys.Concat(dock), IsTitleCase, "Menu items use Title Case.");
    }

    [Fact]
    public void WindowTitlesAndDockTabsAreInTitleCase()
    {
        var keys = KeysUsedAs("Title", "Window");
        Assert.True(keys.Count >= 30, $"Only {keys.Count} window titles found: the scan no longer sees the windows.");
        var tabs = UiMarkup.Strings().Select(s => s.Key).Where(k => k.StartsWith("Dock_"));
        AssertEvery(keys.Concat(tabs).Concat(TitlesSetInCode), IsTitleCase, "Window titles and dock tabs use Title Case.");
    }

    [Fact]
    public void ButtonsAndFieldLabelsAreInSentenceCase()
    {
        var keys = KeysUsedAs("Content", "Button", "ToggleButton", "CheckBox", "RadioButton");
        Assert.True(keys.Count >= 90, $"Only {keys.Count} button labels found: the scan no longer sees the buttons.");
        var labels = UiMarkup.Strings().Select(s => s.Key).Where(k => FieldLabels.IsMatch(k));
        AssertEvery(keys.Concat(labels), IsSentenceCase, "Buttons, checkboxes and field labels use sentence case.");
    }

    [Theory]
    [InlineData("Find in Project…", true, false)]
    [InlineData("Condition search", false, true)]
    [InlineData("Patch Manager — Settings", true, false)]
    [InlineData("Batch Import VO (All Conversations)…", true, false)]
    [InlineData("Report this error on GitHub", false, true)]
    [InlineData("Connect to…", false, true)]   // the last word is never a small one
    public void TheRulesTellTheTwoApart(string text, bool title, bool sentence)
    {
        Assert.Equal(title, IsTitleCase(text));
        Assert.Equal(sentence, IsSentenceCase(text));
    }
}
