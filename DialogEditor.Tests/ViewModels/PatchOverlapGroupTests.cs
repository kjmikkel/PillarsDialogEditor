using Avalonia.Headless.XUnit;
using DialogEditor.Avalonia.Shared.Services;
using DialogEditor.Core.Editing;
using DialogEditor.Core.Models;
using DialogEditor.Patch;
using DialogEditor.Tests.Helpers;
using DialogEditor.ViewModels;
using DialogEditor.ViewModels.Resources;

namespace DialogEditor.Tests.ViewModels;

/// <summary>
/// Issue 390: the Patch Manager listed every overlap as "node 3 · SpeakerGuid". Someone installing mods
/// needs to know which two mods clash, how much, and which one wins; the single lines are the details.
/// </summary>
public class PatchOverlapGroupTests
{
    public PatchOverlapGroupTests() => Loc.Configure(new AvaloniaStringProvider());

    private static ConversationPatch Changes(string conversation, params int[] nodes) =>
        new(conversation, ConversationPatch.CurrentSchemaVersion, [], [],
            [.. nodes.Select(id => new NodeModification(id,
                new Dictionary<string, FieldChange> { ["SpeakerGuid"] = new("\"a\"", "\"b\"") }, [], []))]);

    private static ConversationPatch Removes(string conversation, params int[] nodes) =>
        new(conversation, ConversationPatch.CurrentSchemaVersion, [], nodes, []);

    private static PatchManagerViewModel Vm(params (string Name, ConversationPatch[] Patches)[] mods)
    {
        var vm = new PatchManagerViewModel(new StubFolderPicker(), new StubFilePicker());
        foreach (var (name, patches) in mods)
            vm.Entries.Add(new PatchEntryViewModel(name + ".dialogpack",
                patches.Aggregate(DialogProject.Empty(name), (project, patch) => project.WithPatch(patch))));
        return vm;
    }

    [AvaloniaFact]
    public void TwoMods_OneGroupSaysWhoWinsAndHowOften()
    {
        var vm = Vm(("First", [Changes("eder", 1, 2), Changes("aloth", 7)]),
                    ("Second", [Changes("eder", 1, 2), Changes("aloth", 7)]));

        var group = Assert.Single(vm.OverlapGroups);
        Assert.Equal("'Second' wins over 'First' in 3 places.", group.Heading);
        Assert.Equal(["eder: 2 places", "aloth: 1 place"], group.Conversations);
        Assert.Equal(["eder, line 1: who says it", "eder, line 2: who says it", "aloth, line 7: who says it"],
                     group.Rows.Select(r => r.Description));
        Assert.Equal("Details: 'Second' and 'First'", group.DetailsName);
    }

    [AvaloniaFact]
    public void MovingAModLower_MakesItWin()
    {
        var vm = Vm(("First", [Changes("eder", 1)]), ("Second", [Changes("eder", 1)]));
        vm.Entries.Move(0, 1);
        Assert.Equal("'First' wins over 'Second' in 1 place.", Assert.Single(vm.OverlapGroups).Heading);
    }

    // The last of three wins over both. The detector used to compare only the first two, so it named the
    // middle mod as the winner and left the real one unmarked.
    [AvaloniaFact]
    public void ThreeModsOnOneLine_TheLastWinsOverEachOther_AndItCountsAsOnePlace()
    {
        var vm = Vm(("A", [Changes("eder", 1)]), ("B", [Changes("eder", 1)]), ("C", [Changes("eder", 1)]));

        Assert.Equal(["'C' wins over 'A' in 1 place.", "'C' wins over 'B' in 1 place."],
                     vm.OverlapGroups.Select(g => g.Heading));
        Assert.All(vm.Entries, e => Assert.True(e.HasConflict));
        Assert.Equal(Loc.FormatCount("PatchManager_ConflictsFound", 1), vm.StatusText);
    }

    // PatchMerger keeps every deletion, so here the order in the list decides nothing.
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARemovedLine_StaysRemoved_WhicheverModIsLower(bool removerLast)
    {
        var remover = ("Remover", new[] { Removes("eder", 4) });
        var changer = ("Changer", new[] { Changes("eder", 4) });
        var vm = removerLast ? Vm(changer, remover) : Vm(remover, changer);

        var group = Assert.Single(vm.OverlapGroups);
        Assert.Equal("'Remover' removes 1 line that 'Changer' changes. It stays removed in any order.", group.Heading);
        Assert.Equal(["eder, line 4: the whole line"], group.Rows.Select(r => r.Description));
        Assert.DoesNotContain("lower", vm.StatusText);
    }

    // Moving either mod can't bring the line back, so neither row may say that it does.
    [AvaloniaFact]
    public void ARemovedLine_ModRowsDontSuggestMovingThem()
    {
        var vm = Vm(("Remover", [Removes("eder", 4)]), ("Changer", [Changes("eder", 4)]));

        Assert.Equal(["Removes lines another mod changes. They stay removed in any order.",
                      "Changes lines another mod removes. They stay removed in any order."],
                     vm.Entries.Select(e => e.StatusText));
        Assert.All(vm.Entries, e => Assert.True(e.HasConflict));
    }

    [AvaloniaFact]
    public void AModWithAnOverlapThatOrderDecides_StillSaysToMoveIt()
    {
        var vm = Vm(("A", [Changes("eder", 1, 4)]), ("B", [Changes("eder", 1)]), ("Remover", [Removes("eder", 4)]));

        Assert.Equal([Loc.Get("PatchManager_EntryConflictDetail"), Loc.Get("PatchManager_EntryConflictDetail"),
                      "Removes lines another mod changes. They stay removed in any order."],
                     vm.Entries.Select(e => e.StatusText));
    }

    // Nothing is left to win once a third mod removes the line.
    [AvaloniaFact]
    public void ALineAThirdModRemoves_HasNoWinnerBetweenTheOthers()
    {
        var vm = Vm(("A", [Changes("eder", 4)]), ("B", [Changes("eder", 4)]), ("Remover", [Removes("eder", 4)]));

        Assert.All(vm.OverlapGroups, g => Assert.Equal("Remover", g.Winner));
        Assert.Equal(["A", "B"], vm.OverlapGroups.Select(g => g.Loser));
        Assert.Equal(Loc.FormatCount("PatchManager_RemovalsFound", 1), vm.StatusText);
    }

    [AvaloniaFact]
    public void ARemovalAndAChange_BetweenTheSameMods_AreSeparateGroups()
    {
        var both = new ConversationPatch("eder", ConversationPatch.CurrentSchemaVersion, [], [4], Changes("eder", 1).ModifiedNodes);
        var vm = Vm(("A", [both]), ("B", [Changes("eder", 1, 4)]));

        Assert.Equal(["'B' wins over 'A' in 1 place.", "'A' removes 1 line that 'B' changes. It stays removed in any order."],
                     vm.OverlapGroups.Select(g => g.Heading));
        Assert.Contains("lower", vm.StatusText);
    }

    [AvaloniaFact]
    public void NoOverlap_NoGroups() =>
        Assert.Empty(Vm(("A", [Changes("eder", 1)]), ("B", [Changes("eder", 2)])).OverlapGroups);

    /// Every setting the editor can write into a mod has a name in plain words: two lines that differ in
    /// everything are compared, so a setting added to DiffEngine later fails here until it is named.
    [AvaloniaFact]
    public void EveryFieldAModCanChange_HasAPlainName()
    {
        var from = new NodeEditSnapshot(1, false, SpeakerCategory.Npc, "a", "a", "a", "a", "a", "a", "a", "a", "a",
                                        false, false, [], [], []);
        var to   = new NodeEditSnapshot(1, true, SpeakerCategory.Player, "b", "b", "b", "b", "b", "b", "b", "b", "b",
                                        true, true, [], [], []);
        var fields = DiffEngine.Diff("eder", new([from]), new([to]), "en").ModifiedNodes.Single().FieldChanges.Keys
            .Concat(["DefaultText", "FemaleText", "Conditions", "Scripts", "LinkOrder"]).ToList();
        Assert.True(fields.Count > 12, $"only {fields.Count} fields were compared");

        var labels = fields.Select(f => new PatchConflictRowViewModel(new PatchConflict("eder", 1, f, 0, 1)).FieldLabel).ToList();

        Assert.Empty(fields.Zip(labels).Where(p => p.Second.Contains(p.First) || p.Second.Contains('[')));
        Assert.Equal(labels.Count, labels.Distinct().Count());
    }

    [AvaloniaFact]
    public void AnUnknownField_StillSaysSomething() =>
        Assert.Equal("another setting (Mystery)",
            new PatchConflictRowViewModel(new PatchConflict("eder", 1, "Mystery", 0, 1)).FieldLabel);
}
