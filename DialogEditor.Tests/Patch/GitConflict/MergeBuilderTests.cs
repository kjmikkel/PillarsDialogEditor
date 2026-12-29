using DialogEditor.Core.Editing;
using DialogEditor.Core.Models;
using DialogEditor.Patch;
using DialogEditor.Patch.GitConflict;
using Xunit;

namespace DialogEditor.Tests.Patch.GitConflict;

public class MergeBuilderTests
{
    private static NodeEditSnapshot Node(int id) =>
        new(id, false, SpeakerCategory.Npc, "", "", "", "", "Conversation", "None", "", "", "", false, false, [], [], []);

    private static DialogProject ProjectWithAddedNodes(params NodeEditSnapshot[] nodes)
        => DialogProject.Empty("p").WithPatch(
            new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion, nodes, [], []));

    private static DialogProject ProjectWithFieldChange(int nodeId, string field, string to)
    {
        var mod = new NodeModification(
            nodeId,
            new Dictionary<string, FieldChange> { [field] = new FieldChange("orig", to) },
            [], []);
        var patch = new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion,
            [], [], [mod]);
        return DialogProject.Empty("p").WithPatch(patch);
    }

    private static DialogProject ProjectWithDeletion(int nodeId)
        => DialogProject.Empty("p").WithPatch(
            new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion, [], [nodeId], []));

    private static DialogProject ProjectWithTranslation(int nodeId, string lang, string text)
    {
        var patch = new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion, [], [], [])
        {
            Translations = new Dictionary<string, IReadOnlyList<NodeTranslation>>
            {
                [lang] = [new NodeTranslation(nodeId, text, "")],
            },
        };
        return DialogProject.Empty("p").WithPatch(patch);
    }

    [Fact]
    public void FieldEditResolvedToTheirs_TakesTheirsValue()
    {
        var mine   = ProjectWithFieldChange(4, "DefaultText", "friend");
        var theirs = ProjectWithFieldChange(4, "DefaultText", "traveler");
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));

        var merged = MergeBuilder.Build(mine, theirs,
            [(conflict, MergeSide.Theirs)]);

        var mod = merged.Patches["greeting"].ModifiedNodes.Single(m => m.NodeId == 4);
        Assert.Equal("traveler", mod.FieldChanges["DefaultText"].To);
    }

    [Fact]
    public void FieldEditResolvedToMine_KeepsMineValue()
    {
        var mine   = ProjectWithFieldChange(4, "DefaultText", "friend");
        var theirs = ProjectWithFieldChange(4, "DefaultText", "traveler");
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));

        var merged = MergeBuilder.Build(mine, theirs,
            [(conflict, MergeSide.Mine)]);

        var mod = merged.Patches["greeting"].ModifiedNodes.Single(m => m.NodeId == 4);
        Assert.Equal("friend", mod.FieldChanges["DefaultText"].To);
    }

    [Fact]
    public void TheirsOnlyConversation_IsCarriedThrough()
    {
        var mine   = ProjectWithFieldChange(1, "DefaultText", "a");
        var theirs = mine.WithPatch(new ConversationPatch(
            "shop", ConversationPatch.CurrentSchemaVersion, [], [], []));

        // greeting identical on both sides → no conflicts; shop is theirs-only.
        var merged = MergeBuilder.Build(mine, theirs, []);

        Assert.Contains("shop", merged.Patches.Keys);
        Assert.Contains("greeting", merged.Patches.Keys);
    }

    [Fact]
    public void DeleteVsEditResolvedToTheirsDelete_DropsNode()
    {
        var mine   = ProjectWithFieldChange(4, "DefaultText", "edited"); // mine edits
        var theirs = ProjectWithDeletion(4);                             // theirs deletes
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));

        var merged = MergeBuilder.Build(mine, theirs,
            [(conflict, MergeSide.Theirs)]);

        Assert.DoesNotContain(merged.Patches["greeting"].ModifiedNodes, m => m.NodeId == 4);
        Assert.Contains(4, merged.Patches["greeting"].DeletedNodeIds);
    }

    [Fact]
    public void TranslationResolvedToTheirs_TakesTheirsText()
    {
        var mine   = ProjectWithTranslation(4, "en", "Hello friend");
        var theirs = ProjectWithTranslation(4, "en", "Hello traveler");
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));

        var merged = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Theirs)]);

        var t = merged.Patches["greeting"].Translations["en"].Single(x => x.NodeId == 4);
        Assert.Equal("Hello traveler", t.DefaultText);
    }

    [Fact]
    public void TranslationResolvedToMine_KeepsMineText()
    {
        var mine   = ProjectWithTranslation(4, "en", "Hello friend");
        var theirs = ProjectWithTranslation(4, "en", "Hello traveler");
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));

        var merged = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Mine)]);

        var t = merged.Patches["greeting"].Translations["en"].Single(x => x.NodeId == 4);
        Assert.Equal("Hello friend", t.DefaultText);
    }

    [Fact]
    public void ConversationLevelResolvedToTheirs_ReplacesWholePatch()
    {
        var mine   = ProjectWithAddedNodes(Node(5));
        var theirs = ProjectWithAddedNodes(Node(5), Node(9));
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));
        Assert.Equal(MergeConflictKind.ConversationLevel, conflict.Kind);

        var merged = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Theirs)]);

        Assert.Contains(merged.Patches["greeting"].AddedNodes, n => n.NodeId == 9);
    }

    [Fact]
    public void ConversationLevelResolvedToMine_KeepsMinePatch()
    {
        var mine   = ProjectWithAddedNodes(Node(5));
        var theirs = ProjectWithAddedNodes(Node(5), Node(9));
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));

        var merged = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Mine)]);

        Assert.DoesNotContain(merged.Patches["greeting"].AddedNodes, n => n.NodeId == 9);
    }

    [Fact]
    public void TheirsOnlyLayout_IsCarriedThrough()
    {
        var mine   = DialogProject.Empty("p");
        var theirs = DialogProject.Empty("p").WithLayout(
            "greeting", new Dictionary<int, LayoutPoint> { [4] = new LayoutPoint(10, 20) });

        var merged = MergeBuilder.Build(mine, theirs, []);

        var layout = merged.GetLayout("greeting");
        Assert.NotNull(layout);
        Assert.Equal(new LayoutPoint(10, 20), layout![4]);
    }

    [Fact]
    public void LayoutOverlap_TheirsWins()
    {
        var mine   = DialogProject.Empty("p").WithLayout(
            "greeting", new Dictionary<int, LayoutPoint> { [4] = new LayoutPoint(1, 1) });
        var theirs = DialogProject.Empty("p").WithLayout(
            "greeting", new Dictionary<int, LayoutPoint> { [4] = new LayoutPoint(9, 9) });

        var merged = MergeBuilder.Build(mine, theirs, []);

        Assert.Equal(new LayoutPoint(9, 9), merged.GetLayout("greeting")![4]);
    }

    [Fact]
    public void NewConversations_AreUnioned()
    {
        var mine   = DialogProject.Empty("p").WithNewConversation("a");
        var theirs = DialogProject.Empty("p").WithNewConversation("b");

        var merged = MergeBuilder.Build(mine, theirs, []);

        Assert.Contains("a", merged.NewConversations!);
        Assert.Contains("b", merged.NewConversations!);
    }

    [Fact]
    public void DeleteVsEditResolvedToMineEdit_KeepsNode()
    {
        var mine   = ProjectWithFieldChange(4, "DefaultText", "edited"); // mine edits
        var theirs = ProjectWithDeletion(4);                             // theirs deletes
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));

        // Keep mine (the edit) → node stays, not deleted.
        var merged = MergeBuilder.Build(mine, theirs,
            [(conflict, MergeSide.Mine)]);

        Assert.Contains(merged.Patches["greeting"].ModifiedNodes, m => m.NodeId == 4);
        Assert.DoesNotContain(4, merged.Patches["greeting"].DeletedNodeIds);
    }

    [Fact]
    public void DeleteVsEditMineDeletesResolvedToTheirsEdit_RestoresNode()
    {
        var mine   = ProjectWithDeletion(4);                             // mine deletes
        var theirs = ProjectWithFieldChange(4, "DefaultText", "edited"); // theirs edits
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));

        var merged = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Theirs)]);

        Assert.Contains(merged.Patches["greeting"].ModifiedNodes, m => m.NodeId == 4);
        Assert.DoesNotContain(4, merged.Patches["greeting"].DeletedNodeIds);
    }

    [Fact]
    public void DeleteVsEdit_DecidesByDeletedSide_NotByValueText()
    {
        // The sentinel used to be the display string "(deleted)" in TheirsValue. The
        // merge must key off the typed side instead, so the label the dialog shows can
        // be translated without changing which branch the merge takes.
        var mine   = ProjectWithFieldChange(4, "DefaultText", "edited");
        var theirs = ProjectWithDeletion(4);
        var conflict = new MergeConflict(
            MergeConflictKind.DeleteVsEdit, "greeting", 4, null, "DefaultText", "")
            { DeletedSide = MergeSide.Theirs };

        var merged = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Theirs)]);

        Assert.DoesNotContain(merged.Patches["greeting"].ModifiedNodes, m => m.NodeId == 4);
        Assert.Contains(4, merged.Patches["greeting"].DeletedNodeIds);
    }

    private static DialogProject ProjectWithReorder(int nodeId, int[] order, string? text = null)
    {
        var fields = new Dictionary<string, FieldChange>();
        if (text is not null) fields["DefaultText"] = new FieldChange("orig", text);
        var mod = new NodeModification(nodeId, fields, [], []) { UpdatedLinkOrder = order };
        return DialogProject.Empty("p").WithPatch(
            new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion, [], [], [mod]));
    }

    [Fact]
    public void LinkOrderResolvedToTheirs_TakesTheirOrder()
    {
        var mine   = ProjectWithReorder(4, [1, 2, 3]);
        var theirs = ProjectWithReorder(4, [3, 2, 1]);
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));
        Assert.Equal("LinkOrder", conflict.FieldName);

        var merged = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Theirs)]);

        Assert.Equal([3, 2, 1], merged.Patches["greeting"].ModifiedNodes.Single(m => m.NodeId == 4).UpdatedLinkOrder);
    }

    [Fact]
    public void LinkOrderResolvedToMine_KeepsMyOrder()
    {
        var mine   = ProjectWithReorder(4, [1, 2, 3]);
        var theirs = ProjectWithReorder(4, [3, 2, 1]);
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));

        var merged = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Mine)]);

        Assert.Equal([1, 2, 3], merged.Patches["greeting"].ModifiedNodes.Single(m => m.NodeId == 4).UpdatedLinkOrder);
    }

    [Fact]
    public void RebuildingForAnotherField_KeepsMyLinkOrder()
    {
        var mine   = ProjectWithReorder(4, [1, 2, 3], text: "friend");
        var theirs = ProjectWithFieldChange(4, "DefaultText", "traveler");
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));

        var merged = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Theirs)]);

        var mod = merged.Patches["greeting"].ModifiedNodes.Single(m => m.NodeId == 4);
        Assert.Equal("traveler", mod.FieldChanges["DefaultText"].To);
        Assert.Equal([1, 2, 3], mod.UpdatedLinkOrder);
    }

    [Fact]
    public void RebuildingForConditions_KeepsMyLinkOrder()
    {
        var mineMod = new NodeModification(4, new Dictionary<string, FieldChange>(), [], [])
            { UpdatedConditions = [], UpdatedLinkOrder = [1, 2] };
        var theirMod = new NodeModification(4, new Dictionary<string, FieldChange>(), [], [])
            { UpdatedConditions = [new ConditionLeaf("Boolean Flag()", [], Not: false, Operator: "And")] };
        var mine   = DialogProject.Empty("p").WithPatch(
            new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion, [], [], [mineMod]));
        var theirs = DialogProject.Empty("p").WithPatch(
            new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion, [], [], [theirMod]));
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));

        var merged = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Theirs)]);

        Assert.Equal([1, 2], merged.Patches["greeting"].ModifiedNodes.Single().UpdatedLinkOrder);
    }

    // ── Content the merge used to drop without asking ─────────────────────

    private static DialogProject WithComment(DialogProject project, int nodeId, string comment)
        => project.WithPatch(project.Patches["greeting"] with
        {
            NodeComments = new Dictionary<int, string> { [nodeId] = comment },
        });

    private static AnnotationSnapshot Note(string id, string body, double x = 0) =>
        new(id, "Title", body, "Yellow", x, 0, 200, 100);

    [Fact]
    public void CommentsOnDifferentNodes_AreBothKept()
    {
        var mine   = WithComment(ProjectWithFieldChange(4, "DisplayType", "Bark"), 4, "mine");
        var theirs = WithComment(ProjectWithFieldChange(4, "DisplayType", "Bark"), 5, "theirs");
        Assert.Empty(GitMergeAnalyzer.Analyze(mine, theirs));

        var comments = MergeBuilder.Build(mine, theirs, []).Patches["greeting"].NodeComments;

        Assert.Equal("mine", comments[4]);
        Assert.Equal("theirs", comments[5]);
    }

    [Fact]
    public void SameNodeCommentedDifferently_KeepsBothTexts()
    {
        // Comments never reach the game, so losing one is worse than a doubled note.
        var mine   = WithComment(ProjectWithFieldChange(4, "DisplayType", "Bark"), 4, "said wryly");
        var theirs = WithComment(ProjectWithFieldChange(4, "DisplayType", "Bark"), 4, "said angrily");

        var comment = MergeBuilder.Build(mine, theirs, []).Patches["greeting"].NodeComments[4];

        Assert.Equal("said wryly / said angrily", comment);
    }

    [Fact]
    public void WholeConversationKeptAsMine_DoesNotTakeTheirsComments()
    {
        var mine     = WithComment(ProjectWithFieldChange(4, "DisplayType", "Bark"), 4, "mine");
        var theirs   = WithComment(WithComment(ProjectWithDeletion(9), 4, "theirs"), 5, "theirs");
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));
        Assert.Equal(MergeConflictKind.ConversationLevel, conflict.Kind);

        var merged = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Mine)]);

        Assert.Equal([4], merged.Patches["greeting"].NodeComments.Keys);
    }

    [Fact]
    public void CanvasNotes_FromBothSidesAreKept()
    {
        var mine   = DialogProject.Empty("p").WithAnnotations("greeting", [Note("a", "mine")]);
        var theirs = DialogProject.Empty("p").WithAnnotations("greeting", [Note("b", "theirs")]);

        var notes = MergeBuilder.Build(mine, theirs, []).GetAnnotations("greeting")!;

        Assert.Equal(["mine", "theirs"], notes.Select(n => n.Body));
    }

    [Fact]
    public void CanvasNoteEditedOnBothSides_KeepsBothTexts()
    {
        var mine   = DialogProject.Empty("p").WithAnnotations("greeting", [Note("a", "mine")]);
        var theirs = DialogProject.Empty("p").WithAnnotations("greeting", [Note("a", "theirs")]);

        var notes = MergeBuilder.Build(mine, theirs, []).GetAnnotations("greeting")!;

        Assert.Equal(["mine", "theirs"], notes.Select(n => n.Body));
        Assert.Equal(2, notes.Select(n => n.Id).Distinct().Count());
    }

    [Fact]
    public void CanvasNoteOnlyMovedOnOneSide_IsNotDuplicated()
    {
        var mine   = DialogProject.Empty("p").WithAnnotations("greeting", [Note("a", "same")]);
        var theirs = DialogProject.Empty("p").WithAnnotations("greeting", [Note("a", "same", x: 50)]);

        Assert.Single(MergeBuilder.Build(mine, theirs, []).GetAnnotations("greeting")!);
    }

    [Fact]
    public void IgnoredDuplicates_FromBothSidesAreKept()
    {
        var a = new IgnoredDuplicate(default, ["one"], "one");
        var b = new IgnoredDuplicate(default, ["two"], "two");

        var merged = MergeBuilder.Build(
            DialogProject.Empty("p").WithIgnoredDuplicate(a), DialogProject.Empty("p").WithIgnoredDuplicate(b), []);

        Assert.Equal([a, b], merged.IgnoredDuplicates);
    }

    [Fact]
    public void DeleteVsEditResolvedToTheirsEdit_BringsTheirsTextAndComment()
    {
        // The node's text lives in Translations, not in the modification, so restoring only
        // the modification brought the node back with its old text.
        var edit   = ProjectWithFieldChange(4, "DisplayType", "Bark");
        var theirs = edit.WithPatch(edit.Patches["greeting"] with
        {
            Translations = new Dictionary<string, IReadOnlyList<NodeTranslation>>
            {
                ["en"] = [new NodeTranslation(4, "their new line", "")],
            },
            NodeComments = new Dictionary<int, string> { [4] = "theirs" },
        });
        var mine     = ProjectWithDeletion(4);
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));
        Assert.Equal(MergeConflictKind.DeleteVsEdit, conflict.Kind);

        var patch = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Theirs)]).Patches["greeting"];

        Assert.Equal("their new line", Assert.Single(patch.Translations["en"]).DefaultText);
        Assert.Equal("theirs", patch.NodeComments[4]);
    }

    [Fact]
    public void DeleteVsEditResolvedToMineDeletion_LeavesNoCommentForTheDeletedNode()
    {
        var mine     = ProjectWithDeletion(4);
        var theirs   = WithComment(ProjectWithFieldChange(4, "DisplayType", "Bark"), 4, "theirs");
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));

        var patch = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Mine)]).Patches["greeting"];

        Assert.Empty(patch.NodeComments);
    }

    [Fact]
    public void AddAddResolvedToTheirs_BringsTextOnlyTheirsHas()
    {
        // "en" is only on theirs, so it raises no TranslationEdit conflict of its own.
        var mine      = ProjectWithAddedNodes(Node(7));
        var theirBase = ProjectWithAddedNodes(Node(7) with { DisplayType = "Bark" });
        var theirs    = theirBase.WithPatch(theirBase.Patches["greeting"] with
        {
            Translations = new Dictionary<string, IReadOnlyList<NodeTranslation>>
            {
                ["en"] = [new NodeTranslation(7, "their line", "")],
            },
        });
        var conflict = Assert.Single(GitMergeAnalyzer.Analyze(mine, theirs));
        Assert.Equal(MergeConflictKind.NodeAddAdd, conflict.Kind);

        var patch = MergeBuilder.Build(mine, theirs, [(conflict, MergeSide.Theirs)]).Patches["greeting"];

        Assert.Equal("their line", Assert.Single(patch.Translations["en"]).DefaultText);
    }
}
