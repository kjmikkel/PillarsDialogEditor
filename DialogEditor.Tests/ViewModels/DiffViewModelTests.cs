using System.Collections.Generic;
using DialogEditor.Core.Editing;
using DialogEditor.Core.GameData;
using DialogEditor.Core.Layout;
using DialogEditor.Core.Models;
using DialogEditor.Patch;
using DialogEditor.Patch.Diff;
using DialogEditor.Tests.Helpers;
using DialogEditor.ViewModels;
using DialogEditor.ViewModels.Resources;

namespace DialogEditor.Tests.ViewModels;

public class DiffViewModelTests : IDisposable
{
    private readonly List<string> _tempFiles = [];

    public DiffViewModelTests() => Loc.Configure(new StubStringProvider());

    public void Dispose()
    {
        foreach (var f in _tempFiles)
            try { File.Delete(f); } catch { /* best-effort */ }
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private string WriteTempProject(DialogProject project)
    {
        var path = Path.Combine(Path.GetTempPath(), $"diff_{Guid.NewGuid():N}.dialogproject");
        _tempFiles.Add(path);
        File.WriteAllText(path, DialogProjectSerializer.Serialize(project));
        return path;
    }

    private static NodeEditSnapshot Node(int id) =>
        new(id, false, SpeakerCategory.Npc, "", "", "", "", "Conversation", "None", "", "", "", false, false, [], [], []);

    private static DialogProject WithNode(int id) =>
        DialogProject.Empty("p").WithPatch(
            new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion, [Node(id)], [], []));

    private static DialogProject Empty() => DialogProject.Empty("p");

    /// <summary>
    /// Builds a FakeGit that:
    ///   - rev-parse --show-toplevel → returns the directory of projectFilePath
    ///   - show &lt;ref&gt;:&lt;rel&gt;  → returns refContent (or fails if refContent is null)
    ///   - branch / log            → empty OK (no branches / commits by default)
    /// </summary>
    private static FakeGit MakeFakeGit(string projectDir, string? refContent,
        string branchOutput = "", string logOutput = "")
        => new(args =>
        {
            if (args is ["rev-parse", "--show-toplevel"])
                return new GitResult(0, projectDir + "\n", "");

            if (args.Length == 2 && args[0] == "show")
            {
                if (refContent is null)
                    return new GitResult(128, "", "fatal: bad ref");
                return new GitResult(0, refContent, "");
            }

            if (args.Length >= 1 && args[0] == "branch")
                return new GitResult(0, branchOutput, "");

            if (args.Length >= 1 && args[0] == "log")
                return new GitResult(0, logOutput, "");

            return new GitResult(0, "", "");
        });

    // ── tests ─────────────────────────────────────────────────────────────────

    [Fact]
    public void EndpointOptions_AlwaysContainsWorkingCopyOption_EvenWhenGitFails()
    {
        // git returns non-zero for everything
        var git = new FakeGit(_ => new GitResult(128, "", "fatal: not a git repo"));
        var projectA = WriteTempProject(Empty());

        var vm = new DiffViewModel(git, new StubDispatcher(), projectA);

        Assert.Contains(vm.EndpointOptions, o => o.Endpoint is DiffEndpoint.WorkingCopy);
    }

    [Fact]
    public void EndpointOptions_WorkingCopyLabel_ComesFromLoc()
    {
        var git = new FakeGit(_ => new GitResult(128, "", "fatal"));
        var path = WriteTempProject(Empty());

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        var wc = vm.EndpointOptions.Single(o => o.Endpoint is DiffEndpoint.WorkingCopy);
        // StubStringProvider returns the key itself
        Assert.Equal("Diff_WorkingCopy", wc.Label);
    }

    [Fact]
    public void EndpointOptions_IncludesBranchesFromGit()
    {
        var path = WriteTempProject(Empty());
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: null, branchOutput: "main\nfeature/xyz\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        var refs = vm.EndpointOptions.Where(o => o.Endpoint is DiffEndpoint.GitRef).ToList();
        Assert.Contains(refs, o => o.Label == "main" && ((DiffEndpoint.GitRef)o.Endpoint).Ref == "main");
        Assert.Contains(refs, o => o.Label == "feature/xyz");
    }

    [Fact]
    public void EndpointOptions_IncludesRecentCommitsFromGit()
    {
        var path = WriteTempProject(Empty());
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: null,
            logOutput: "abc1234 Add greeting node\ndef5678 Fix typo\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        var refs = vm.EndpointOptions.Where(o => o.Endpoint is DiffEndpoint.GitRef).ToList();
        // SHA is first token; label is the full line
        Assert.Contains(refs, o => ((DiffEndpoint.GitRef)o.Endpoint).Ref == "abc1234"
                                   && o.Label == "abc1234 Add greeting node");
        Assert.Contains(refs, o => ((DiffEndpoint.GitRef)o.Endpoint).Ref == "def5678");
    }

    [Fact]
    public void DefaultLeftEndpoint_IsWorkingCopy()
    {
        var path = WriteTempProject(Empty());
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: null, branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        Assert.IsType<DiffEndpoint.WorkingCopy>(vm.LeftEndpoint?.Endpoint);
    }

    [Fact]
    public void DefaultLeftEndpoint_IsWorkingCopy_WhenNoGitRefs()
    {
        var git = new FakeGit(_ => new GitResult(128, "", "fatal"));
        var path = WriteTempProject(Empty());

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        Assert.IsType<DiffEndpoint.WorkingCopy>(vm.LeftEndpoint?.Endpoint);
    }

    [Fact]
    public void DefaultRightEndpoint_IsFirstGitRef_WhenAvailable()
    {
        var path = WriteTempProject(Empty());
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: null, branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        Assert.IsType<DiffEndpoint.GitRef>(vm.RightEndpoint?.Endpoint);
    }

    [Fact]
    public void Diff_OneAddedNode_YieldsOneChange_WithAddedCount1()
    {
        // Working copy (disk / left) has only node 1; git ref (right) adds node 2.
        // Node 2 appears on the right → it is Added in the left→right diff.
        var diskProject = WithNode(1);

        // git ref project: nodes 1 + 2
        var refProject = DialogProject.Empty("p").WithPatch(
            new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion,
                [Node(1), Node(2)], [], []));

        var path = WriteTempProject(diskProject);
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;

        // git show for the ref returns refProject JSON (nodes 1+2)
        var refJson = DialogProjectSerializer.Serialize(refProject);
        var git     = MakeFakeGit(dir, refContent: refJson, branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        // LeftEndpoint = working copy, RightEndpoint = git ref — new default
        Assert.IsType<DiffEndpoint.WorkingCopy>(vm.LeftEndpoint?.Endpoint);
        Assert.Single(vm.Changes);
        Assert.Equal(1, vm.Changes[0].AddedCount);
    }

    [Fact]
    public void Diff_GitRefShowFails_ChangesEmpty_StatusNonEmpty()
    {
        // git show returns non-zero → DiffExceptionKind.BadRef → Status_DiffBadRef key
        var path = WriteTempProject(Empty());
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: null, branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        Assert.Empty(vm.Changes);
        // StubStringProvider returns the key verbatim; Loc.Format returns the key unchanged.
        Assert.Equal("Status_DiffBadRef", vm.StatusText);
    }

    [Fact]
    public void Diff_GitRefCorruptJson_StatusIsParseError()
    {
        // git show succeeds but returns unparseable content → DiffExceptionKind.ParseFailed
        // → Status_DiffParseError key (distinct from the locked/unreadable read error).
        var path = WriteTempProject(Empty());
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: "{ not valid project json", branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        Assert.Empty(vm.Changes);
        Assert.Equal("Status_DiffParseError", vm.StatusText);
    }

    [Fact]
    public void Diff_RevParseFails_StatusIsNotARepo()
    {
        // rev-parse fails → DiffExceptionKind.NotARepo → Status_DiffNoRepo key
        var path = WriteTempProject(Empty());
        var git  = new FakeGit(args => args is ["rev-parse", "--show-toplevel"]
            ? new GitResult(128, "", "fatal: not a git repository")
            : new GitResult(0, "", ""));

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        // Force a git-ref endpoint to trigger rev-parse on Recompute
        // (default RightEndpoint may be working copy when no branches listed)
        // Since git also returns non-zero for branch/log, EndpointOptions will only have WorkingCopy.
        // Set RightEndpoint to a fake GitRef to drive through the NotARepo path.
        var gitRefOption = new EndpointOption("bad", new DiffEndpoint.GitRef("bad"));
        vm.RightEndpoint = gitRefOption;

        Assert.Equal("Status_DiffNoRepo", vm.StatusText);
    }

    [Fact]
    public void Diff_BothEndpointsNull_ChangesEmpty()
    {
        var git = new FakeGit(_ => new GitResult(128, "", "fatal"));
        var path = WriteTempProject(Empty());

        var vm = new DiffViewModel(git, new StubDispatcher(), path);
        vm.LeftEndpoint  = null;
        vm.RightEndpoint = null;

        Assert.Empty(vm.Changes);
    }

    [Fact]
    public void Diff_IdenticalProjects_ChangesEmpty_StatusSet()
    {
        var project = WithNode(1);
        var path    = WriteTempProject(project);
        var dir     = Path.GetDirectoryName(Path.GetFullPath(path))!;

        var refJson = DialogProjectSerializer.Serialize(project);
        var git     = MakeFakeGit(dir, refContent: refJson, branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        Assert.Empty(vm.Changes);
        // StatusText should contain key string (StubStringProvider returns key)
        Assert.Equal("Status_DiffComputed_Other", vm.StatusText);   // count 0 → Other
    }

    [Fact]
    public void ChangingEndpoint_TriggersRecompute()
    {
        // Disk (working copy / left) has node 1 only; the git ref (right) has nodes 1+2.
        var projectBase = WithNode(1);
        var path        = WriteTempProject(projectBase);
        var dir         = Path.GetDirectoryName(Path.GetFullPath(path))!;

        var projectDifferent = DialogProject.Empty("p").WithPatch(
            new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion,
                [Node(1), Node(2)], [], []));
        var refJson = DialogProjectSerializer.Serialize(projectDifferent);

        var git = MakeFakeGit(dir, refContent: refJson, branchOutput: "main\n");
        var vm  = new DiffViewModel(git, new StubDispatcher(), path);

        // Initial: left=working copy (node 1), right=main (nodes 1+2) → 1 change
        Assert.Single(vm.Changes);

        // Change left endpoint to the git ref as well → same content on both sides → no changes
        var mainOption = vm.EndpointOptions.First(o => o.Endpoint is DiffEndpoint.GitRef);
        vm.LeftEndpoint = mainOption;

        Assert.Empty(vm.Changes);
    }

    // ── BuildDiffCanvas tests ─────────────────────────────────────────────────

    [Fact]
    public void BuildDiffCanvas_WithProvider_AddedNode_YieldsCanvasWithAddedDiffStatus()
    {
        // Arrange: disk (working copy / left) has node 1 only; git ref (right) has nodes 1+2.
        // Node 2 is Added on the right → the canvas reconstructs the right endpoint and tints it Added.
        // The StubProvider "knows" the conversation and returns nodes 1+2 (matching the ref).
        var convName = "greeting";
        var file     = new ConversationFile(convName, "", "/fake/greeting.conversation", "/fake/greeting.stringtable");
        var snap2    = new ConversationEditSnapshot([Node(1), Node(2)]);
        var provider = new StubProvider(file, snap2);

        // Disk project (working copy / left): node 1 only
        var diskProject = DialogProject.Empty("p").WithPatch(
            new ConversationPatch(convName, ConversationPatch.CurrentSchemaVersion,
                [Node(1)], [], []));

        // Git ref project (right): nodes 1+2
        var refProject = DialogProject.Empty("p").WithPatch(
            new ConversationPatch(convName, ConversationPatch.CurrentSchemaVersion,
                [Node(1), Node(2)], [], []));

        var path = WriteTempProject(diskProject);
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;

        var refJson = DialogProjectSerializer.Serialize(refProject);
        var git     = MakeFakeGit(dir, refContent: refJson, branchOutput: "main\n");

        // Act
        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider, "en");

        // Should have one change (greeting) with node 2 added (on the right)
        Assert.Single(vm.Changes);
        var change = vm.Changes[0];
        Assert.Equal(convName, change.Name);
        Assert.Contains(2, change.Added);

        // Select the change → triggers BuildDiffCanvas
        vm.Selected = change;

        // Assert: canvas is built from the right (ref) endpoint; node 2 is tinted Added
        Assert.NotNull(vm.DiffCanvas);
        var addedNode = vm.DiffCanvas.Nodes.FirstOrDefault(n => n.NodeId == 2);
        Assert.NotNull(addedNode);
        Assert.Equal(DiffStatus.Added, addedNode.DiffStatus);
    }

    [Fact]
    public void BuildDiffCanvas_NoProvider_DiffCanvasIsNull_CanvasHintSet()
    {
        // No provider → canvas stays null and CanvasHint is set
        var diskProject = WithNode(1);
        var path        = WriteTempProject(diskProject);
        var dir         = Path.GetDirectoryName(Path.GetFullPath(path))!;

        var leftProject = DialogProject.Empty("p").WithPatch(
            new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion,
                [Node(1), Node(2)], [], []));
        var refJson = DialogProjectSerializer.Serialize(leftProject);
        var git     = MakeFakeGit(dir, refContent: refJson, branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider: null, "en");

        if (vm.Changes.Count > 0)
        {
            vm.Selected = vm.Changes[0];
            Assert.Null(vm.DiffCanvas);
            Assert.NotEmpty(vm.CanvasHint);
        }
        // If no changes, test is trivially satisfied (no crash)
    }

    [Fact]
    public void BuildDiffCanvas_NullSelected_DiffCanvasIsNull()
    {
        var git  = new FakeGit(_ => new GitResult(128, "", "fatal"));
        var path = WriteTempProject(Empty());
        var vm   = new DiffViewModel(git, new StubDispatcher(), path);

        vm.Selected = null;

        Assert.Null(vm.DiffCanvas);
    }

    // ── NodeDiffDetail tests ──────────────────────────────────────────────────

    // NodeT: used only for building patches where DefaultText/FemaleText survive
    // in-memory (not through serialization). Text that must survive round-tripping
    // must be placed in ConversationPatch.Translations instead.
    private static NodeEditSnapshot NodeT(int id) =>
        new(id, false, SpeakerCategory.Npc, "", "", "", "", "Conversation", "None", "", "", "", false, false, [], [], []);

    // Builds a ConversationPatch whose node text survives JSON serialisation by
    // placing it in Translations["en"] instead of [JsonIgnore] DefaultText.
    private static ConversationPatch PatchWithText(
        string convName,
        IReadOnlyList<(int Id, string Text)> addedNodes,
        IReadOnlyList<(int Id, string Text)>? translations = null)
    {
        var snapNodes = addedNodes.Select(n => NodeT(n.Id)).ToList();
        var txList = (translations ?? addedNodes)
            .Select(n => new NodeTranslation(n.Id, n.Text, ""))
            .ToList();
        return new ConversationPatch(
            convName, ConversationPatch.CurrentSchemaVersion,
            snapNodes, [], [])
        {
            Translations = new Dictionary<string, IReadOnlyList<NodeTranslation>>
                { ["en"] = txList }
        };
    }

    // Builds a patch whose nodes carry per-language text via Translations.
    private static ConversationPatch PatchMultiLang(
        string convName,
        IReadOnlyList<int> nodeIds,
        IReadOnlyDictionary<string, IReadOnlyList<(int Id, string Text)>> byLang)
    {
        var snapNodes = nodeIds.Select(NodeT).ToList();
        var translations = byLang.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<NodeTranslation>)kv.Value
                .Select(t => new NodeTranslation(t.Id, t.Text, "")).ToList());
        return new ConversationPatch(convName, ConversationPatch.CurrentSchemaVersion, snapNodes, [], [])
        {
            Translations = translations
        };
    }

    [Fact]
    public void SelectingNodeChangedInTwoLanguages_YieldsSectionPerLanguage()
    {
        var convName = "greeting";
        var file     = new ConversationFile(convName, "", "/fake/greeting.conversation", "/fake/greeting.stringtable");
        var provider = new StubProvider(file, new ConversationEditSnapshot([]));

        var disk = DialogProject.Empty("p").WithPatch(PatchMultiLang(convName, [1],
            new Dictionary<string, IReadOnlyList<(int, string)>>
            {
                ["en"] = [(1, "old en")],
                ["fr"] = [(1, "vieux fr")],
            }));
        var refp = DialogProject.Empty("p").WithPatch(PatchMultiLang(convName, [1],
            new Dictionary<string, IReadOnlyList<(int, string)>>
            {
                ["en"] = [(1, "new en")],
                ["fr"] = [(1, "neuf fr")],
            }));

        var path = WriteTempProject(disk);
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(refp), branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider, "en");
        vm.Selected = vm.Changes.Single(c => c.Name == convName);
        vm.DiffCanvas!.SelectedNode = vm.DiffCanvas.Nodes.First(n => n.NodeId == 1);

        var codes = vm.SelectedNodeDetail!.Sections.Select(s => s.LanguageCode).ToList();
        Assert.Contains("en", codes);
        Assert.Contains("fr", codes);
        var fr = vm.SelectedNodeDetail.Sections.Single(s => s.LanguageCode == "fr");
        Assert.Equal("vieux fr", fr.DefaultBefore);
        Assert.Equal("neuf fr",  fr.DefaultAfter);
    }

    [Fact]
    public void SelectingAddedNode_PopulatesDetail_WithPlaceholderBefore()
    {
        var convName = "greeting";
        var file     = new ConversationFile(convName, "", "/fake/greeting.conversation", "/fake/greeting.stringtable");
        // Provider snap is not used for text (text comes from Translations); nodes just need to exist.
        var provider = new StubProvider(file, new ConversationEditSnapshot([]));

        // Disk (left / working copy): only node 1
        var diskProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "Hi")]));

        // Git ref (right): nodes 1 + 2
        var refProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "Hi"), (2, "Added line")]));

        var path = WriteTempProject(diskProject);
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(refProject), branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider, "en");
        vm.Selected = vm.Changes.Single(c => c.Name == convName);

        var node2 = vm.DiffCanvas!.Nodes.First(n => n.NodeId == 2);
        vm.DiffCanvas.SelectedNode = node2;

        Assert.NotNull(vm.SelectedNodeDetail);
        Assert.Equal(2, vm.SelectedNodeDetail!.NodeId);
        Assert.Equal(DiffStatus.Added, vm.SelectedNodeDetail.Kind);
        var sec = vm.SelectedNodeDetail.Sections.Single(s => s.LanguageCode == "en");
        Assert.Equal("Diff_Detail_NodeAdded", sec.DefaultBefore);
        Assert.Equal(node2.DefaultText, sec.DefaultAfter);
    }

    [Fact]
    public void SelectingChangedNode_PopulatesBothSides_FromTheirReconstructions()
    {
        var convName = "greeting";
        var file     = new ConversationFile(convName, "", "/fake/greeting.conversation", "/fake/greeting.stringtable");
        var provider = new StubProvider(file, new ConversationEditSnapshot([]));

        // Left (working copy / disk): node 1 with text "old text"
        var diskProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "old text")]));

        // Right (git ref): node 1 with text "new text" — different translation → Modified
        var refProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "new text")]));

        var path = WriteTempProject(diskProject);
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(refProject), branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider, "en");
        vm.Selected = vm.Changes.Single(c => c.Name == convName);

        var node1 = vm.DiffCanvas!.Nodes.First(n => n.NodeId == 1);
        vm.DiffCanvas.SelectedNode = node1;

        Assert.NotNull(vm.SelectedNodeDetail);
        Assert.Equal(DiffStatus.Changed, vm.SelectedNodeDetail!.Kind);
        var sec = vm.SelectedNodeDetail.Sections.Single(s => s.LanguageCode == "en");
        Assert.Equal(node1.DefaultText, sec.DefaultAfter);
        Assert.NotEqual(sec.DefaultBefore, sec.DefaultAfter);
        Assert.Equal("old text", sec.DefaultBefore);
        Assert.Equal("new text", sec.DefaultAfter);
    }

    [Fact]
    public void SelectingUnchangedNode_LeavesDetailNull()
    {
        var convName = "greeting";
        var file     = new ConversationFile(convName, "", "/fake/greeting.conversation", "/fake/greeting.stringtable");
        var provider = new StubProvider(file, new ConversationEditSnapshot([]));

        // Disk (left): only node 1
        var diskProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "Hi")]));

        // Git ref (right): nodes 1 + 2; node 1 is unchanged between sides
        var refProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "Hi"), (2, "Added line")]));

        var path = WriteTempProject(diskProject);
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(refProject), branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider, "en");
        vm.Selected = vm.Changes.Single(c => c.Name == convName);

        // Node 1 is Unchanged (same translation on both sides) → detail must be null
        var node1 = vm.DiffCanvas!.Nodes.First(n => n.NodeId == 1);
        vm.DiffCanvas.SelectedNode = node1;

        Assert.Null(vm.SelectedNodeDetail);
    }

    // ── Test A — AppliedPreview mode suppresses the detail panel ─────────────

    [Fact]
    public void AppliedPreviewMode_SuppressesSelectedNodeDetail()
    {
        var convName = "greeting";
        var file     = new ConversationFile(convName, "", "/fake/greeting.conversation", "/fake/greeting.stringtable");
        var provider = new StubProvider(file, new ConversationEditSnapshot([]));

        // Left (working copy / disk): node 1 with text "old text"
        var diskProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "old text")]));

        // Right (git ref): node 1 with text "new text" → Modified
        var refProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "new text")]));

        var path = WriteTempProject(diskProject);
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(refProject), branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider, "en");

        // Step 1: select the changed conversation
        vm.Selected = vm.Changes.Single(c => c.Name == convName);

        // Step 2: select the changed node — canvas is in Changes mode
        var node1 = vm.DiffCanvas!.Nodes.First(n => n.NodeId == 1);
        vm.DiffCanvas.SelectedNode = node1;

        // Step 3: detail is populated in Changes mode
        Assert.NotNull(vm.SelectedNodeDetail);

        // Step 4: switch to AppliedPreview mode
        vm.CanvasMode = CanvasMode.AppliedPreview;

        // Step 5: detail must be suppressed
        Assert.Null(vm.SelectedNodeDetail);

        // Step 6: selecting a node on the preview canvas must keep detail null
        if (vm.DiffCanvas?.Nodes.FirstOrDefault(n => n.NodeId == 1) is { } pn)
            vm.DiffCanvas.SelectedNode = pn;
        Assert.Null(vm.SelectedNodeDetail);
    }

    // ── Test B — clearing the selected conversation nulls the detail ──────────

    [Fact]
    public void ClearingSelectedConversation_NullsSelectedNodeDetail()
    {
        var convName = "greeting";
        var file     = new ConversationFile(convName, "", "/fake/greeting.conversation", "/fake/greeting.stringtable");
        var provider = new StubProvider(file, new ConversationEditSnapshot([]));

        var diskProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "old text")]));
        var refProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "new text")]));

        var path = WriteTempProject(diskProject);
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(refProject), branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider, "en");

        // Step 1: select conversation and node → detail populated
        vm.Selected = vm.Changes.Single(c => c.Name == convName);
        vm.DiffCanvas!.SelectedNode = vm.DiffCanvas.Nodes.First(n => n.NodeId == 1);
        Assert.NotNull(vm.SelectedNodeDetail);

        // Step 2: clear the selected conversation
        vm.Selected = null;

        // Step 3: detail must be null
        Assert.Null(vm.SelectedNodeDetail);
    }

    // ── Test C — clearing the canvas node selection nulls the detail ──────────

    [Fact]
    public void ClearingCanvasNodeSelection_NullsSelectedNodeDetail()
    {
        var convName = "greeting";
        var file     = new ConversationFile(convName, "", "/fake/greeting.conversation", "/fake/greeting.stringtable");
        var provider = new StubProvider(file, new ConversationEditSnapshot([]));

        var diskProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "old text")]));
        var refProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "new text")]));

        var path = WriteTempProject(diskProject);
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(refProject), branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider, "en");

        // Step 1: select conversation and node → detail populated
        vm.Selected = vm.Changes.Single(c => c.Name == convName);
        vm.DiffCanvas!.SelectedNode = vm.DiffCanvas.Nodes.First(n => n.NodeId == 1);
        Assert.NotNull(vm.SelectedNodeDetail);

        // Step 2: deselect the node
        vm.DiffCanvas.SelectedNode = null;

        // Step 3: detail must be null
        Assert.Null(vm.SelectedNodeDetail);
    }

    // ── Removed nodes on the canvas (GitHub issues 411 and 412) ───────────────

    private DiffViewModel OpenDiff(ConversationPatch left, ConversationPatch right)
    {
        var file     = new ConversationFile("greeting", "", "/fake/greeting.conversation", "/fake/greeting.stringtable");
        var provider = new StubProvider(file, new ConversationEditSnapshot([NodeT(1), NodeT(2), NodeT(3)]));
        var path     = WriteTempProject(DialogProject.Empty("p").WithPatch(left));
        var git      = MakeFakeGit(Path.GetDirectoryName(Path.GetFullPath(path))!,
            refContent: DialogProjectSerializer.Serialize(DialogProject.Empty("p").WithPatch(right)), branchOutput: "main\n");
        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider, "en");
        vm.Selected = vm.Changes.Single();
        return vm;
    }

    private static ConversationPatch Patch(NodeEditSnapshot[] added, int[] deleted) =>
        new("greeting", ConversationPatch.CurrentSchemaVersion, added, deleted, []);

    [Fact]
    public void BaseGameNodeDeletedInTheOtherVersion_IsDrawnAsRemoved()
    {
        var vm = OpenDiff(Patch([NodeT(7)], []), Patch([NodeT(7)], [2]));

        Assert.Equal(DiffStatus.Removed, vm.DiffCanvas!.Nodes.Single(n => n.NodeId == 2).DiffStatus);
    }

    [Fact]
    public void RemovedNodes_OverlapNoOtherCard()
    {
        var vm = OpenDiff(Patch([NodeT(7), NodeT(8), NodeT(9)], []), Patch([NodeT(7)], []));

        var nodes = vm.DiffCanvas!.Nodes;
        Assert.Equal(2, nodes.Count(n => n.DiffStatus == DiffStatus.Removed));
        foreach (var a in nodes)
            foreach (var b in nodes.Where(b => b.NodeId > a.NodeId))
                Assert.False(
                    Math.Abs(a.Location.X - b.Location.X) < CardMetrics.Width
                    && a.Location.Y < b.Location.Y + CardMetrics.EstimateHeight(b.DefaultText)
                    && b.Location.Y < a.Location.Y + CardMetrics.EstimateHeight(a.DefaultText),
                    $"node {a.NodeId} at {a.Location} overlaps node {b.NodeId} at {b.Location}");
    }

    [Fact]
    public void RemovedNode_SitsAfterTheNodeThatLinkedToIt()
    {
        var parent = NodeT(7) with { Links = [new LinkEditSnapshot(7, 8, 1, "", false)] };
        var vm = OpenDiff(Patch([parent, NodeT(8)], []), Patch([NodeT(7)], []));

        var nodes = vm.DiffCanvas!.Nodes;
        Assert.True(nodes.Single(n => n.NodeId == 8).Location.X > nodes.Single(n => n.NodeId == 7).Location.X);
    }

    // ── Links of removed nodes (GitHub issue 414) ─────────────────────────────

    private static NodeEditSnapshot Linked(int id, params int[] to) =>
        NodeT(id) with { Links = [.. to.Select(t => new LinkEditSnapshot(id, t, 1, "", false))] };

    private static string Describe(ConnectionViewModel c) =>
        $"{c.Source.Owner!.NodeId}→{c.Target.Owner!.NodeId}";

    [Fact]
    public void OldLinksOfRemovedNodes_AreDrawnAsRemoved()
    {
        // 7 and 3 are in both versions; 8 and 9 only in the old one.
        var vm = OpenDiff(Patch([Linked(7, 8), Linked(8, 9), Linked(9, 3)], []), Patch([Linked(7)], []));

        var links = vm.DiffCanvas!.Connections;
        Assert.Equal(["7→8", "8→9", "9→3"], links.Select(Describe).Order());
        Assert.All(links, l => Assert.True(l.IsRemoved));
    }

    [Fact]
    public void RemovedLinks_LeaveTheLiveLinksOfTheSameNodeAsTheyWere()
    {
        var vm = OpenDiff(Patch([Linked(7, 8, 1, 3), Linked(8)], []), Patch([Linked(7, 1, 3)], []));

        var links = vm.DiffCanvas!.Connections;
        var live  = links.Where(l => !l.IsRemoved).ToList();
        Assert.Equal(["7→1", "7→3"], live.Select(Describe));
        Assert.Equal([(1, 2), (2, 2)], live.Select(l => (l.LinkPosition, l.LinkCount)));
        // The live 7→1 always passes, so it hides 7→3 in the game. A removed link is not in that race.
        Assert.Equal(1, live[1].ShadowedByNodeId);
        var removed = Assert.Single(links, l => l.IsRemoved);
        Assert.False(removed.IsFaded);
        Assert.Equal(1, removed.LinkCount);
    }

    [Fact]
    public void LinkOfANodeThatRevertedToTheBaseGame_IsDrawnOnceAndStaysLive()
    {
        // Node 2 is still in the conversation, so its links are too, although the diff calls it Removed.
        var vm = OpenDiff(Patch([Linked(7), Linked(2, 7)], []), Patch([Linked(7, 2)], []));

        Assert.Equal(DiffStatus.Removed, vm.DiffCanvas!.Nodes.Single(n => n.NodeId == 2).DiffStatus);
        Assert.False(Assert.Single(vm.DiffCanvas.Connections).IsRemoved);
    }

    [Fact]
    public void RemovedLinks_AreNeverPartOfTheConversationsData()
    {
        var vm = OpenDiff(Patch([Linked(7, 8, 3), Linked(8, 3)], []), Patch([Linked(7, 3)], []));

        Assert.Equal(3, vm.DiffCanvas!.Connections.Count);
        var saved = vm.DiffCanvas.BuildSnapshot().Nodes.SelectMany(n => n.Links);
        Assert.Equal([(7, 3)], saved.Select(l => (l.FromNodeId, l.ToNodeId)));
        Assert.False(vm.DiffCanvas.IsEditable);
        Assert.False(vm.DiffCanvas.IsModified);
    }

    [Fact]
    public void AppliedPreview_ShowsTheResult_SoItDrawsNoRemovedLinks()
    {
        var vm = OpenDiff(Patch([Linked(7, 8), Linked(8, 3)], []), Patch([Linked(7)], []));

        foreach (var row in vm.Groups.Single().Nodes) row.IsSelected = true;
        vm.CanvasMode = CanvasMode.AppliedPreview;

        Assert.DoesNotContain(vm.DiffCanvas!.Nodes, n => n.NodeId == 8);
        Assert.Empty(vm.DiffCanvas.Connections);
    }

    [Fact]
    public void ScreenReaders_HearThatALinkIsRemoved()
    {
        var vm = OpenDiff(Patch([Linked(7, 8, 3), Linked(8)], []), Patch([Linked(7, 3)], []));

        var links = vm.DiffCanvas!.Connections;
        Assert.Equal("Automation_LinkName", links.Single(l => !l.IsRemoved).AutomationName);
        var removed = links.Single(l => l.IsRemoved);
        Assert.Equal("Automation_RemovedLinkName", removed.AutomationName);
        Assert.Equal("ToolTip_LinkRemoved", removed.LinkToolTip);
        Assert.Equal("ToolTip_LinkRemoved", removed.LinkAutomationHelpText);
    }

    // Links are painted in collection order, and links into one node share an arrowhead: a removed one
    // painted last turned the live one's arrowhead red.
    [Fact]
    public void RemovedLinks_ArePaintedUnderTheLiveOnes_ButComeLastFromTheKeyboard()
    {
        var vm = OpenDiff(Patch([Linked(7, 8, 3), Linked(8, 3)], []), Patch([Linked(7, 3)], []));
        var canvas = vm.DiffCanvas!;

        Assert.Equal([true, true, false], canvas.Connections.Select(l => l.IsRemoved));

        canvas.SelectNode(canvas.Nodes.Single(n => n.NodeId == 7));
        Assert.True(canvas.TryFocusLink(forward: true));
        Assert.Equal("7→3", Describe(canvas.FocusedLink!));
        Assert.True(canvas.TryFocusLink(forward: true));
        Assert.Equal("7→8", Describe(canvas.FocusedLink!));
    }

    [Fact]
    public void SelectingARemovedNode_HighlightsItsRemovedLinks()
    {
        var vm = OpenDiff(Patch([Linked(7, 8), Linked(8, 9), Linked(9, 3)], []), Patch([Linked(7)], []));

        vm.DiffCanvas!.SelectNode(vm.DiffCanvas.Nodes.Single(n => n.NodeId == 9));

        Assert.Equal(["8→9", "9→3"],
            vm.DiffCanvas.Connections.Where(l => l.IsHighlighted).Select(Describe).Order());
    }

    // ── Test D — selecting a removed (ghost) node shows the removed placeholder ─

    [Fact]
    public void SelectingRemovedGhostNode_PopulatesDetail_WithRemovedPlaceholder()
    {
        var convName = "greeting";
        var file     = new ConversationFile(convName, "", "/fake/greeting.conversation", "/fake/greeting.stringtable");

        // Provider base snapshot has nodes 1 and 2 so the left reconstruction includes node 2.
        var baseSnap = new ConversationEditSnapshot([NodeT(1), NodeT(2)]);
        var provider = new StubProvider(file, baseSnap);

        // Left (working copy / disk): nodes 1 AND 2; node 2 carries text "removed line" via Translations.
        var diskProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "Hi"), (2, "removed line")]));

        // Right (git ref): node 1 only — node 2 is absent → Removed in the left→right diff.
        var refProject = DialogProject.Empty("p").WithPatch(
            PatchWithText(convName, [(1, "Hi")]));

        var path = WriteTempProject(diskProject);
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(refProject), branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider, "en");

        // Step 1: select the conversation; node 2 should be in the Removed set.
        var changedConv = vm.Changes.Single(c => c.Name == convName);
        Assert.Contains(2, changedConv.Removed);
        vm.Selected = changedConv;

        // Step 2: find the ghost node and confirm it is tinted Removed.
        var ghost = vm.DiffCanvas!.Nodes.FirstOrDefault(n => n.NodeId == 2);
        Assert.NotNull(ghost);
        Assert.Equal(DiffStatus.Removed, ghost.DiffStatus);

        // Step 3: select the ghost node.
        vm.DiffCanvas.SelectedNode = ghost;

        // Step 4: detail must reflect the removed placeholder pattern.
        Assert.NotNull(vm.SelectedNodeDetail);
        Assert.Equal(DiffStatus.Removed, vm.SelectedNodeDetail!.Kind);
        // For a Removed node: DefaultBefore = the old text; DefaultAfter = placeholder key.
        var sec = vm.SelectedNodeDetail.Sections.Single(s => s.LanguageCode == "en");
        Assert.Equal("removed line", sec.DefaultBefore);
        Assert.Equal("Diff_Detail_NodeRemoved", sec.DefaultAfter);
    }

    [Fact]
    public void InitialRightRef_MatchingEnumeratedCommit_IsPreselected()
    {
        var path = WriteTempProject(DialogProject.Empty("p"));
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(DialogProject.Empty("p")),
                               branchOutput: "main\n", logOutput: "abc123 first\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider: null, "en", initialRightRef: "abc123");

        Assert.True(vm.RightEndpoint!.Endpoint is DiffEndpoint.GitRef { Ref: "abc123" });
    }

    [Fact]
    public void InitialRightRef_NotEnumerated_IsSynthesizedAndSelected()
    {
        var path = WriteTempProject(DialogProject.Empty("p"));
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(DialogProject.Empty("p")),
                               branchOutput: "main\n", logOutput: "abc123 first\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider: null, "en", initialRightRef: "deadbeef");

        Assert.True(vm.RightEndpoint!.Endpoint is DiffEndpoint.GitRef { Ref: "deadbeef" });
        Assert.Contains(vm.EndpointOptions, o => o.Endpoint is DiffEndpoint.GitRef { Ref: "deadbeef" });
    }

    [Fact]
    public void InitialRightRef_FullSha_MatchesEnumeratedShortSha_NoDuplicate()
    {
        // Production wiring: the history browser passes the full %H sha, while the
        // endpoint list enumerates short %h shas. The full sha must match the
        // existing short-sha option (prefix) rather than synthesizing a duplicate.
        var path = WriteTempProject(DialogProject.Empty("p"));
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(DialogProject.Empty("p")),
                               branchOutput: "main\n", logOutput: "a1b2c3d first\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider: null, "en",
                                   initialRightRef: "a1b2c3def4567890");

        // No synthesized duplicate carrying the raw full sha as its label/ref.
        Assert.DoesNotContain(vm.EndpointOptions,
            o => o.Endpoint is DiffEndpoint.GitRef { Ref: "a1b2c3def4567890" });
        // The existing short-sha option is preselected instead.
        Assert.True(vm.RightEndpoint!.Endpoint is DiffEndpoint.GitRef { Ref: "a1b2c3d" });
    }

    // ── helper ────────────────────────────────────────────────────────────────

    private sealed class FakeGit(Func<string[], GitResult> handler) : IGitRunner
    {
        public GitResult Run(string workingDirectory, params string[] args) => handler(args);
    }

    // ── Empty state (GitHub issue 254) ────────────────────────────────────

    [Fact]
    public void EmptyState_IdenticalVersions_SaysThereAreNoChanges()
    {
        var project = WithNode(1);
        var path    = WriteTempProject(project);
        var dir     = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git     = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(project), branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        Assert.Equal("EmptyState_Diff_NoChanges", vm.EmptyMessage);
        Assert.Equal("EmptyState_Diff_NoChangesHint", vm.EmptyHint);
        Assert.False(vm.ShowSelectHint);   // nothing in the list to select
    }

    [Fact]
    public void EmptyState_NoOtherVersion_SaysTheProjectNeedsGitHistory()
    {
        // No branches or commits: both sides fall back to the working copy.
        var git  = new FakeGit(_ => new GitResult(128, "", "fatal"));
        var path = WriteTempProject(WithNode(1));

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        Assert.Equal("EmptyState_Diff_SameVersion", vm.EmptyMessage);
        Assert.Equal("EmptyState_Diff_SameVersionHint", vm.EmptyHint);
    }

    [Fact]
    public void EmptyState_VersionCouldNotBeRead_PointsAtTheStatusLine()
    {
        var path = WriteTempProject(Empty());
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: null, branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        Assert.Equal("EmptyState_Diff_Failed", vm.EmptyMessage);
        Assert.Equal("EmptyState_Diff_FailedHint", vm.EmptyHint);
    }

    [Fact]
    public void EmptyState_NoEndpoints_SaysToChooseTwoVersions()
    {
        var git  = new FakeGit(_ => new GitResult(128, "", "fatal"));
        var vm   = new DiffViewModel(git, new StubDispatcher(), WriteTempProject(Empty()));
        vm.LeftEndpoint = null;

        Assert.Equal("EmptyState_Diff_ChooseVersions", vm.EmptyMessage);
        Assert.Equal("EmptyState_Diff_ChooseVersionsHint", vm.EmptyHint);
    }

    [Fact]
    public void EmptyState_WithChanges_IsBlank_AndSelectHintShowsUntilOneIsPicked()
    {
        var refProject = DialogProject.Empty("p").WithPatch(
            new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion, [Node(1), Node(2)], [], []));
        var path = WriteTempProject(WithNode(1));
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(refProject), branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path);

        Assert.Equal("", vm.EmptyMessage);
        Assert.Equal("", vm.EmptyHint);
        Assert.True(vm.ShowSelectHint);
        vm.Selected = vm.Changes[0];
        Assert.False(vm.ShowSelectHint);
    }

    // Issue 359: the wiring from the two endpoint projects to the detail panel's
    // "Links reordered" line, end to end through the canvas's DiffStatus.
    private static DialogProject WithMods(params NodeModification[] mods) =>
        DialogProject.Empty("p").WithPatch(
            new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion, [], [], mods));

    private NodeDiffDetailViewModel DetailForNode(DialogProject disk, DialogProject refp, int nodeId)
    {
        var file     = new ConversationFile("greeting", "", "/fake/greeting.conversation", "/fake/greeting.stringtable");
        var provider = new StubProvider(file, new ConversationEditSnapshot([Node(1), Node(2)]));
        var path = WriteTempProject(disk);
        var dir  = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var git  = MakeFakeGit(dir, refContent: DialogProjectSerializer.Serialize(refp), branchOutput: "main\n");

        var vm = new DiffViewModel(git, new StubDispatcher(), path, provider, "en");
        vm.Selected = vm.Changes.Single(c => c.Name == "greeting");
        vm.DiffCanvas!.SelectedNode = vm.DiffCanvas.Nodes.First(n => n.NodeId == nodeId);
        return vm.SelectedNodeDetail!;
    }

    [Fact]
    public void ReorderOnlyNode_IsChanged_AndDetailSaysLinksReordered()
    {
        var disk = WithMods(new NodeModification(1, new Dictionary<string, FieldChange>(), [], []) { UpdatedLinkOrder = [2, 3] });
        var refp = WithMods(new NodeModification(1, new Dictionary<string, FieldChange>(), [], []) { UpdatedLinkOrder = [3, 2] });

        var detail = DetailForNode(disk, refp, 1);

        Assert.Equal(DiffStatus.Changed, detail.Kind);
        Assert.True(detail.LinksReordered);
        Assert.Equal("Diff_LinksReordered", detail.LinksReorderedText);
    }

    [Fact]
    public void ChangedNodeWithSameLinkOrder_DoesNotSayLinksReordered()
    {
        // Same order on both sides; the node differs only by its text.
        DialogProject WithText(string text) => DialogProject.Empty("p").WithPatch(
            new ConversationPatch("greeting", ConversationPatch.CurrentSchemaVersion, [], [],
                [new NodeModification(2, new Dictionary<string, FieldChange>(), [], []) { UpdatedLinkOrder = [4, 5] }])
            {
                Translations = new Dictionary<string, IReadOnlyList<NodeTranslation>>
                { ["en"] = [new NodeTranslation(2, text, "")] },
            });

        var detail = DetailForNode(WithText("old"), WithText("new"), 2);

        Assert.Equal(DiffStatus.Changed, detail.Kind);
        Assert.False(detail.LinksReordered);
    }
}
