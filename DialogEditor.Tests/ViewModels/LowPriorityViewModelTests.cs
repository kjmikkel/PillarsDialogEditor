using System.Collections.Generic;
using System.IO;
using DialogEditor.Core.GameData;
using DialogEditor.Core.Models;
using DialogEditor.Patch;
using DialogEditor.Tests.Helpers;
using DialogEditor.ViewModels;
using DialogEditor.ViewModels.Resources;
using DialogEditor.ViewModels.Services;

namespace DialogEditor.Tests.ViewModels;

file sealed class StubFontScaleApplier : IFontScaleApplier
{
    public double? LastApplied { get; private set; }
    public void Apply(double scale) => LastApplied = scale;
}

// ── ConnectorViewModel ────────────────────────────────────────────────────────

public class ConnectorViewModelTests
{
    public ConnectorViewModelTests() => Loc.Configure(new StubStringProvider());

    [Fact]
    public void GetNodeId_WithoutOwner_ReturnsMinusOne()
    {
        var vm = new ConnectorViewModel();
        Assert.Equal(-1, vm.GetNodeId());
    }

    [Fact]
    public void GetNodeId_WhenOwnerSetViaCanvas_ReturnsOwnerNodeId()
    {
        var canvas = new ConversationViewModel(new StubDispatcher());
        var node   = MakeNode(42);
        canvas.AddNode(node, new LayoutPoint(0, 0));
        // AddNode wires Owner on Input and Output
        Assert.Equal(42, node.Input.GetNodeId());
        Assert.Equal(42, node.Output.GetNodeId());
    }

    private static NodeViewModel MakeNode(int id)
    {
        var n = new ConversationNode(id, false, SpeakerCategory.Npc, "", "", [], [], [],
                                     "Conversation", "None");
        return new NodeViewModel(n, new StringEntry(id, "text", ""));
    }
}

// ── ConversationItemViewModel ─────────────────────────────────────────────────

public class ConversationItemViewModelTests
{
    public ConversationItemViewModelTests() => Loc.Configure(new StubStringProvider());

    private static ConversationFile MakeFile(string name) =>
        new(name, $@"quests\{name}.conversation", "quests", $@"quests\{name}.stringtable");

    [Fact]
    public void Name_MatchesFileName()
    {
        var vm = new ConversationItemViewModel(MakeFile("intro_scene"));
        Assert.Equal("intro_scene", vm.Name);
    }

    [Fact]
    public void File_IsPreserved()
    {
        var file = MakeFile("intro_scene");
        var vm   = new ConversationItemViewModel(file);
        Assert.Same(file, vm.File);
    }

    [Fact]
    public void IsNew_FalseByDefault()
    {
        var vm = new ConversationItemViewModel(MakeFile("intro"));
        Assert.False(vm.IsNew);
    }

    [Fact]
    public void IsNew_TrueWhenPassedTrue()
    {
        var vm = new ConversationItemViewModel(MakeFile("intro"), isNew: true);
        Assert.True(vm.IsNew);
    }

    [Fact]
    public void DisplayName_WhenNotNew_EqualsName()
    {
        var vm = new ConversationItemViewModel(MakeFile("intro"));
        Assert.Equal("intro", vm.DisplayName);
    }

    [Fact]
    public void DisplayName_WhenNew_IsJustItsName()
    {
        var vm = new ConversationItemViewModel(MakeFile("intro"), isNew: true);
        // Issue 85 A: the (new) folder and the green colour already mark it, so the name is
        // not suffixed with "(new)" a second time.
        Assert.Equal("intro", vm.DisplayName);
    }
}

// ── ConversationFolderViewModel ───────────────────────────────────────────────

public class ConversationFolderViewModelTests
{
    public ConversationFolderViewModelTests() => Loc.Configure(new StubStringProvider());

    [Fact]
    public void FolderPath_IsPreserved()
    {
        var vm = new ConversationFolderViewModel("quests");
        Assert.Equal("quests", vm.FolderPath);
    }

    // Issue 85, part B: a folder shows its own (last) path segment, tidied; the raw path is
    // its tooltip.
    [Fact]
    public void DisplayName_IsTheTidiedLastSegment()
    {
        var vm = new ConversationFolderViewModel(@"07_neketaka_temple_district\07_animancer_one_offs");
        Assert.Equal("Animancer One Offs", vm.DisplayName);
        Assert.Equal(@"07_neketaka_temple_district\07_animancer_one_offs", vm.ToolTip);
    }

    [Fact]
    public void DisplayName_CanBeGivenByTheCaller()
    {
        // The New conversations folder and the DLC groups have no real folder name to tidy.
        var vm = new ConversationFolderViewModel(string.Empty, displayName: "New conversations");
        Assert.Equal("New conversations", vm.DisplayName);
        Assert.Equal("New conversations", vm.ToolTip);
    }

    [Fact]
    public void IsExpanded_DefaultFalse()
    {
        var vm = new ConversationFolderViewModel("quests");
        Assert.False(vm.IsExpanded);
    }

    [Fact]
    public void IsExpanded_CanBeSetViaConstructor()
    {
        var vm = new ConversationFolderViewModel("quests", isExpanded: true);
        Assert.True(vm.IsExpanded);
    }

    [Fact]
    public void IsExpanded_SetTrue_RaisesPropertyChanged()
    {
        var vm = new ConversationFolderViewModel("x");
        var raised = false;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.IsExpanded)) raised = true;
        };
        vm.IsExpanded = true;
        Assert.True(raised);
    }

    [Fact]
    public void Items_StartsEmpty_WhenNoItemsProvided()
    {
        var vm = new ConversationFolderViewModel("quests");
        Assert.Empty(vm.Items);
    }

    [Fact]
    public void Items_PopulatedFromConstructorArgument()
    {
        var file = new ConversationFile("intro", @"quests\intro.conversation", "quests",
                                         @"quests\intro.stringtable");
        var item = new ConversationItemViewModel(file);
        var vm   = new ConversationFolderViewModel("quests", [item]);
        Assert.Single(vm.Items);
        Assert.Same(item, vm.Items[0]);
    }
}

// ── PatchEntryViewModel ───────────────────────────────────────────────────────

public class PatchEntryViewModelTests
{
    [Fact]
    public void IsLoaded_TrueForSuccessConstructor()
    {
        var entry = new PatchEntryViewModel(@"C:\mods\mymod.dialogproject",
                                            DialogProject.Empty("MyMod"));
        Assert.True(entry.IsLoaded);
        Assert.Null(entry.LoadError);
    }

    [Fact]
    public void IsLoaded_FalseForErrorConstructor()
    {
        var entry = new PatchEntryViewModel(@"C:\mods\bad.dialogproject", "File not found");
        Assert.False(entry.IsLoaded);
        Assert.Equal("File not found", entry.LoadError);
    }

    [Fact]
    public void DisplayPath_IsFileNameOnly()
    {
        var entry = new PatchEntryViewModel(@"C:\mods\mymod.dialogproject",
                                            DialogProject.Empty("MyMod"));
        Assert.Equal("mymod.dialogproject", entry.DisplayPath);
    }

    [Fact]
    public void ProjectName_MatchesProjectName()
    {
        var entry = new PatchEntryViewModel(@"C:\mods\mymod.dialogproject",
                                            DialogProject.Empty("MyMod"));
        Assert.Equal("MyMod", entry.ProjectName);
    }

    [Fact]
    public void PatchCount_ReflectsProjectPatchCount()
    {
        var project = DialogProject.Empty("MyMod").WithPatch(
            new DialogEditor.Patch.ConversationPatch(
                "conv1", DialogEditor.Patch.ConversationPatch.CurrentSchemaVersion, [], [], []));
        var entry = new PatchEntryViewModel(@"C:\mods\mymod.dialogproject", project);
        Assert.Equal(1, entry.PatchCount);
    }

    [Fact]
    public void HasConflict_FalseByDefault()
    {
        var entry = new PatchEntryViewModel(@"C:\mods\mymod.dialogproject",
                                            DialogProject.Empty("MyMod"));
        Assert.False(entry.HasConflict);
    }

    [Fact]
    public void HasConflict_TrueOnceThereIsAnOverlap()
    {
        var entry = new PatchEntryViewModel(@"C:\mods\mymod.dialogproject",
                                            DialogProject.Empty("MyMod"));
        entry.Overlap = PatchEntryOverlap.OrderDecides;
        Assert.True(entry.HasConflict);
    }
}

// ── SettingsViewModel ─────────────────────────────────────────────────────────

public class SettingsViewModelTests : IDisposable
{
    public SettingsViewModelTests()
    {
        AppSettings.SettingsPathOverride = Path.GetTempFileName();
        Loc.Configure(new StubStringProvider());
    }

    public void Dispose()
    {
        var path = AppSettings.SettingsPathOverride;
        AppSettings.SettingsPathOverride = null;
        if (path is not null) File.Delete(path);
    }

    [Fact]
    public async Task BrowseBackupDirectory_WhenPickerReturnsPath_SetsBackupDirectory()
    {
        var picker = new StubFolderPicker(@"C:\Backups");
        var vm     = new SettingsViewModel(string.Empty, picker);
        await vm.BrowseBackupDirectoryCommand.ExecuteAsync(null);
        Assert.Equal(@"C:\Backups", vm.BackupDirectory);
    }

    [Fact]
    public async Task BrowseBackupDirectory_WhenPickerCancelled_DoesNotChangeBackupDirectory()
    {
        var picker = new StubFolderPicker(result: null);
        var vm     = new SettingsViewModel(string.Empty, picker);
        var before = vm.BackupDirectory;
        await vm.BrowseBackupDirectoryCommand.ExecuteAsync(null);
        Assert.Equal(before, vm.BackupDirectory);
    }

    [Fact]
    public void Constructor_BackupDirectory_InitialisedFromAppSettings()
    {
        var expected = AppSettings.GetBackupPath("/game") ?? string.Empty;
        var vm = new SettingsViewModel("/game", new StubFolderPicker());
        Assert.Equal(expected, vm.BackupDirectory);
    }

    [Fact]
    public void LocalizationFormat_DefaultIsCsv()
    {
        var vm = new SettingsViewModel("/game", new StubFolderPicker());
        Assert.Equal("Csv", vm.LocalizationFormat);
    }

    [Fact]
    public void LocalizationFormat_RoundTripsViaAppSettings()
    {
        var vm = new SettingsViewModel("/game", new StubFolderPicker());
        vm.LocalizationFormat = "Json";
        Assert.Equal("Json", AppSettings.DefaultLocalizationFormat);
    }

    [Fact]
    public void FontScaleOptions_ContainsExpectedPresets()
    {
        var vm = new SettingsViewModel("/game", new StubFolderPicker());
        Assert.Equal([1.0, 1.25, 1.5, 1.75, 2.0], vm.FontScaleOptions);
    }

    [Fact]
    public void SelectedFontScale_DefaultsToAppSettingsValue()
    {
        AppSettings.FontScale = 1.5;
        var vm = new SettingsViewModel("/game", new StubFolderPicker());
        Assert.Equal(1.5, vm.SelectedFontScale);
    }

    [Fact]
    public void SelectedFontScale_RoundTripsViaAppSettings()
    {
        var vm = new SettingsViewModel("/game", new StubFolderPicker());
        vm.SelectedFontScale = 1.75;
        Assert.Equal(1.75, AppSettings.FontScale);
    }

    [Fact]
    public void PreviewFontSizes_ScaleWithSelectedFontScale()
    {
        var vm = new SettingsViewModel("/game", new StubFolderPicker());
        vm.SelectedFontScale = 1.5;
        Assert.Equal(18, vm.PreviewBodyFontSize);
        Assert.Equal(21, vm.PreviewSubtitleFontSize);
        Assert.Equal(27, vm.PreviewTitleFontSize);
    }

    [Fact]
    public void SelectedFontScale_Change_CallsApplier()
    {
        var applier = new StubFontScaleApplier();
        var vm = new SettingsViewModel("/game", new StubFolderPicker(), applier);
        vm.SelectedFontScale = 1.5;
        Assert.Equal(1.5, applier.LastApplied);
    }

    [Fact]
    public void SelectedFontScale_Change_RaisesPreviewNotifications()
    {
        var vm = new SettingsViewModel("/game", new StubFolderPicker());
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.SelectedFontScale = 1.25;

        Assert.Contains(nameof(SettingsViewModel.PreviewBodyFontSize), raised);
        Assert.Contains(nameof(SettingsViewModel.PreviewSubtitleFontSize), raised);
        Assert.Contains(nameof(SettingsViewModel.PreviewTitleFontSize), raised);
    }
}
