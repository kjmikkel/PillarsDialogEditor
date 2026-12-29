using DialogEditor.Core.Models;
using DialogEditor.Tests.Helpers;
using DialogEditor.ViewModels;
using DialogEditor.ViewModels.Resources;
using DialogEditor.ViewModels.Services;

namespace DialogEditor.Tests.ViewModels;

public class NodeDetailViewModelPaneTests
{
    private readonly NodeDetailViewModel _vm = new();

    public NodeDetailViewModelPaneTests()
    {
        Loc.Configure(new StubStringProvider());
        // SpeakerNameService is a process-wide static; earlier tests in the serial
        // suite may have registered names. Reset so HasSpeakerData is false here.
        SpeakerNameService.Register(new Dictionary<string, string>());
        // VoAliasIndexService is a process-wide static too; reset so
        // VoAliasSharedCount tests start from "index not ready".
        VoAliasIndexService.Clear();
    }

    // StubStringProvider echoes keys, so the localised separator appears as its key.
    private const string Sep = "NodeDetail_HeaderSeparator";

    private void LoadNode(int id = 1, bool playerChoice = false, string externalVO = "", string speakerGuid = "")
    {
        var node = new ConversationNode(
            NodeId: id, IsPlayerChoice: playerChoice,
            SpeakerCategory: playerChoice ? SpeakerCategory.Player : SpeakerCategory.Npc,
            SpeakerGuid: speakerGuid, ListenerGuid: "",
            Links: [], Conditions: [], Scripts: [],
            DisplayType: "Conversation", Persistence: "None",
            ActorDirection: "", Comments: "",
            ExternalVO: externalVO, HasVO: false, HideSpeaker: false);
        _vm.Load(new NodeViewModel(node, new StringEntry(id, "Test line", "")));
    }

    // Sets up PoE2 game context (mirrors NodeDetailViewModelPlaybackTests) so
    // _voCheck is non-null and the alias surface becomes reachable, then loads
    // a node carrying the given ExternalVO alias. speakerGuid lets Task 8's
    // import-guard tests exercise the "own path" resolution after clearing an alias.
    private void LoadPoe2Node(string externalVO, string speakerGuid = "")
    {
        var gameRoot = Path.Combine(Path.GetTempPath(), $"VoAliasTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(gameRoot);
        _vm.GameRoot     = gameRoot;
        _vm.ActiveGameId = "poe2";
        LoadNode(externalVO: externalVO, speakerGuid: speakerGuid);
    }

    // ── NodeHeaderSummary ────────────────────────────────────────────────

    [Fact]
    public void NodeHeaderSummary_EmptyWhenNoNode()
        => Assert.Equal(string.Empty, _vm.NodeHeaderSummary);

    [Fact]
    public void NodeHeaderSummary_NpcNode_ComposesIdCategoryAndType()
    {
        LoadNode(id: 42);
        // No speaker data loaded in tests → no speaker-name segment.
        Assert.Equal($"#42{Sep}Speaker_Npc{Sep}Option_NpcLine", _vm.NodeHeaderSummary);
    }

    [Fact]
    public void NodeHeaderSummary_PlayerNode_ShowsPlayerCategoryAndChoiceType()
    {
        LoadNode(id: 7, playerChoice: true);
        Assert.Equal($"#7{Sep}Speaker_Player{Sep}Option_PlayerChoice", _vm.NodeHeaderSummary);
    }

    // ── GUID box visibility ──────────────────────────────────────────────

    [Fact]
    public void GuidBoxes_VisibleByDefault_WhenNoSpeakerData()
    {
        // SpeakerNameService has no names in the test environment → the raw GUID
        // boxes are the only way to edit, so they must be visible without the toggle.
        LoadNode();
        Assert.False(_vm.ShowSpeakerGuidBox);
        Assert.True(_vm.IsSpeakerGuidBoxVisible);
        Assert.True(_vm.IsListenerGuidBoxVisible);
    }

    [Fact] // GitHub issue 257: an unknown speaker leaves the picker blank, so show the full GUID.
    public void SpeakerGuidBox_Visible_WhenTheSpeakerIsNotInTheLoadedData()
    {
        SpeakerNameService.Register(new Dictionary<string, string> { ["aaaa"] = "Serafen" });
        LoadNode(speakerGuid: "c0a1c0a1-0000-4000-8000-000000000000");
        Assert.True(_vm.HasSpeakerData);
        Assert.True(_vm.IsSpeakerGuidBoxVisible);

        LoadNode(speakerGuid: "aaaa");
        Assert.False(_vm.IsSpeakerGuidBoxVisible);
        SpeakerNameService.Register(new Dictionary<string, string>());
    }

    [Fact]
    public void GuidToggle_RaisesVisibilityChange()
    {
        LoadNode();
        var raised = new List<string?>();
        _vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        _vm.ShowSpeakerGuidBox = true;
        Assert.Contains(nameof(NodeDetailViewModel.IsSpeakerGuidBoxVisible), raised);
        _vm.ShowListenerGuidBox = true;
        Assert.Contains(nameof(NodeDetailViewModel.IsListenerGuidBoxVisible), raised);
    }

    // ── Expander summaries ───────────────────────────────────────────────

    [Fact]
    public void IdentitySummary_NoSpeakerData_ShowsCategoryOnly()
    {
        LoadNode();
        Assert.Equal("Speaker_Npc", _vm.IdentitySummary);
    }

    [Fact]
    public void DisplaySummary_ComposesDisplayTypeAndPersistence()
    {
        LoadNode();
        Assert.Equal($"Conversation{Sep}NodeDetail_PersistsPrefix None", _vm.DisplaySummary);
    }

    [Fact]
    public void VoiceSummary_NoVoStatus_ShowsNoneShort()
    {
        LoadNode(); // no GameRoot/ActiveGameId → VO not applicable
        Assert.Equal("NodeDetail_NoneShort", _vm.VoiceSummary);
    }

    [Fact]
    public void LogicSummary_CountsConditionsAndScripts()
    {
        LoadNode();
        // Plural-aware (issue 264): 0 is "Other" in English; the stub echoes the chosen key.
        Assert.Equal($"NodeDetail_ConditionsCount_Other{Sep}NodeDetail_ScriptsCount_Other", _vm.LogicSummary);
    }

    [Theory] // GitHub issue 342: selecting another node left the Conditions row on "(none)".
    [InlineData(nameof(NodeDetailViewModel.ConditionSummary))]
    [InlineData(nameof(NodeDetailViewModel.ScriptSummary))]
    public void Load_RaisesLogicRowSummaries(string property)
    {
        LoadNode(id: 1);
        var raised = new List<string?>();
        _vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        LoadNode(id: 2);
        Assert.Contains(property, raised);
    }

    [Fact]
    public void NotesSummary_EmptyNotes_ShowsNoneShort()
    {
        LoadNode();
        Assert.Equal("NodeDetail_NoneShort", _vm.NotesSummary);
    }

    [Fact]
    public void NotesSummary_WithComment_ShowsCount()
    {
        LoadNode();
        _vm.Comments = "watch the pacing here";
        Assert.Equal("NodeDetail_NotesCount_One", _vm.NotesSummary);   // count 1 → One (stub echoes keys)
    }

    // ── Session-static expander state ────────────────────────────────────

    [Fact]
    public void ExpanderState_SharedAcrossInstances_AndSurvivesLoad()
    {
        NodeDetailViewModel.ResetExpanderStateForTests();
        try
        {
            _vm.IsVoiceExpanded = true;
            LoadNode(id: 2); // selecting another node must not collapse it

            var second = new NodeDetailViewModel();
            Assert.True(second.IsVoiceExpanded);   // session-wide
            Assert.False(second.IsLogicExpanded);  // others untouched
        }
        finally
        {
            NodeDetailViewModel.ResetExpanderStateForTests();
        }
    }

    // ── ExternalVO alias surface (2026-07-03 alias UX) ───────────────────

    [Fact]
    public void HasVoAlias_FalseWithoutAlias_TrueWithAlias()
    {
        LoadPoe2Node(externalVO: "");
        Assert.False(_vm.HasVoAlias);
        LoadPoe2Node(externalVO: "narrator/other_conv_0005");
        Assert.True(_vm.HasVoAlias);
    }

    [Fact]
    public void VoAliasDescription_ParseableAlias_UsesFriendlyKey()
    {
        LoadPoe2Node(externalVO: "narrator/other_conv_0005");
        // StubStringProvider echoes the Loc.Format key.
        Assert.StartsWith("NodeDetail_AliasDescription", _vm.VoAliasDescription);
    }

    [Fact]
    public void VoAliasDescription_UnparseableAlias_FallsBackToRawKey()
    {
        LoadPoe2Node(externalVO: "narrator/no_digits_here");
        Assert.StartsWith("NodeDetail_AliasRaw", _vm.VoAliasDescription);
    }

    [Fact]
    public void VoAliasSharedCount_NullBeforeIndexReady()
    {
        LoadPoe2Node(externalVO: "narrator/other_conv_0005");
        Assert.Null(_vm.VoAliasSharedCount);
        Assert.Equal(string.Empty, _vm.VoAliasSharedText);
    }

    [Fact]
    public void VoAliasSharedCount_CountsOthers_ExcludingSelf()
    {
        try
        {
            VoAliasIndexService.RegisterForTests(new Dictionary<string, IReadOnlyList<VoAliasRef>>
            {
                ["narrator/other_conv_0005"] =
                [
                    new VoAliasRef("conv_a", 3),
                    new VoAliasRef("conv_b", 9),
                ]
            });
            LoadPoe2Node(externalVO: "narrator/other_conv_0005");
            Assert.Equal(2, _vm.VoAliasSharedCount);
            Assert.StartsWith("NodeDetail_AliasSharedCount", _vm.VoAliasSharedText);
        }
        finally { VoAliasIndexService.Clear(); }
    }

    [Fact]
    public void VoAliasSharedCount_OverlayShadowsDiskEntries()
    {
        try
        {
            VoAliasIndexService.RegisterForTests(new Dictionary<string, IReadOnlyList<VoAliasRef>>
            {
                ["narrator/other_conv_0005"] = [new VoAliasRef("conv_a", 3)]
            });
            // In-memory state says conv_a node 3 no longer aliases this path,
            // but conv_c node 4 now does.
            _vm.ProjectAliasOverlay = () =>
            [
                new VoAliasUse("conv_a", 3, ""),
                new VoAliasUse("conv_c", 4, "narrator/other_conv_0005"),
            ];
            LoadPoe2Node(externalVO: "narrator/other_conv_0005");
            Assert.Equal(1, _vm.VoAliasSharedCount);
        }
        finally { VoAliasIndexService.Clear(); }
    }

    [Fact]
    public void ClearVoAlias_EmptiesExternalVO()
    {
        LoadPoe2Node(externalVO: "narrator/other_conv_0005");
        _vm.ClearVoAliasCommand.Execute(null);
        Assert.False(_vm.HasVoAlias);
        Assert.Equal(string.Empty, _vm.ExternalVO);
    }

    [Fact]
    public async Task PickVoAlias_WritesPickerResult()
    {
        LoadPoe2Node(externalVO: "");
        _vm.ShowAliasPicker = _ => Task.FromResult<string?>("eder/some_conv_0042");
        await _vm.PickVoAliasCommand.ExecuteAsync(null);
        Assert.Equal("eder/some_conv_0042", _vm.ExternalVO);
        Assert.True(_vm.HasVoAlias);
    }

    [Fact]
    public async Task PickVoAlias_NullResult_LeavesAliasUnchanged()
    {
        LoadPoe2Node(externalVO: "narrator/keep_me_0001");
        _vm.ShowAliasPicker = _ => Task.FromResult<string?>(null);
        await _vm.PickVoAliasCommand.ExecuteAsync(null);
        Assert.Equal("narrator/keep_me_0001", _vm.ExternalVO);
    }

    [Fact]
    public void HasVoAlias_Poe1_AlwaysFalse()
    {
        // No PoE2 context (default test state): _voCheck is null → alias UI hidden
        // even if the data somehow carried a value.
        LoadNode();
        Assert.False(_vm.HasVoAlias);
        Assert.False(_vm.CanStartVoAliasPick);
    }

    // ── Import guard on aliased nodes ────────────────────────────────────

    private sealed class RecordingImporter : IVoImporter
    {
        public bool IsWwiseAvailable => true;
        public VoImportRequest? LastRequest;
        public Task<VoImportResult> ImportAsync(VoImportRequest request, CancellationToken ct)
        {
            LastRequest = request;
            return Task.FromResult(new VoImportResult(true, null));
        }
    }

    // Arranges a PoE2 node aliased to "narrator/other_conv_0005" (or the given
    // externalVO), a saved project path so ImportVo proceeds past its unsaved-
    // project guard, a registered speaker prefix so the ClearAliasImportOwn path
    // can resolve an "own" .wem location, a recording fake importer standing in
    // for Wwise, and a fake import-source picker returning a fixed source file.
    private RecordingImporter ArrangeAliasedImport(
        out List<VoAliasImportPrompt> prompts,
        string externalVO = "narrator/other_conv_0005")
    {
        prompts = [];

        var projectDir = Path.Combine(Path.GetTempPath(), $"VoAliasImportTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(projectDir);
        _vm.ProjectPath = Path.Combine(projectDir, "project.dlgproj");

        var speakerGuid = Guid.NewGuid().ToString();
        ChatterPrefixService.Register(new Dictionary<string, string> { [speakerGuid] = "eder" });

        var importer = new RecordingImporter();
        _vm.Importer = importer;
        _vm.ShowImportDialog = _ => Task.FromResult<VoImportDialogResult?>(
            new VoImportDialogResult(Path.Combine(projectDir, "source.wav"), null, WemQuality.Medium));

        LoadPoe2Node(externalVO: externalVO, speakerGuid: speakerGuid);

        return importer;
    }

    [Fact]
    public async Task ImportVo_Aliased_CancelChoice_DoesNotImport()
    {
        var importer = ArrangeAliasedImport(out var prompts);
        _vm.ConfirmAliasedImport = p => { prompts.Add(p); return Task.FromResult(VoAliasImportChoice.Cancel); };

        await _vm.ImportVoCommand.ExecuteAsync(null);

        Assert.Single(prompts);
        Assert.Null(importer.LastRequest);
    }

    [Fact]
    public async Task ImportVo_Aliased_OverwriteChoice_ImportsToSharedPath()
    {
        var importer = ArrangeAliasedImport(out _);
        _vm.ConfirmAliasedImport = _ => Task.FromResult(VoAliasImportChoice.OverwriteShared);

        await _vm.ImportVoCommand.ExecuteAsync(null);

        Assert.NotNull(importer.LastRequest);
        Assert.Contains("other_conv_0005", importer.LastRequest!.PrimaryDestinationPath);
    }

    [Fact]
    public async Task ImportVo_Aliased_ClearChoice_ClearsAliasAndImportsOwnPath()
    {
        var importer = ArrangeAliasedImport(out _);
        _vm.ConfirmAliasedImport = _ => Task.FromResult(VoAliasImportChoice.ClearAliasImportOwn);

        await _vm.ImportVoCommand.ExecuteAsync(null);

        Assert.False(_vm.HasVoAlias);
        Assert.NotNull(importer.LastRequest);
        Assert.DoesNotContain("other_conv_0005", importer.LastRequest!.PrimaryDestinationPath);
    }

    [Fact]
    public async Task ImportVo_NotAliased_NoPromptShown()
    {
        var importer = ArrangeAliasedImport(out var prompts, externalVO: "");
        _vm.ConfirmAliasedImport = p => { prompts.Add(p); return Task.FromResult(VoAliasImportChoice.Cancel); };

        await _vm.ImportVoCommand.ExecuteAsync(null);

        Assert.Empty(prompts);
        Assert.NotNull(importer.LastRequest);
    }

    // ── Reading mode leaves out what only an author needs ────────────────

    [Fact]
    public void Summaries_InReadingMode_LeaveOutTheHiddenFields()
    {
        LoadNode();
        _vm.TranslatorNote = "keep it short";
        Assert.Equal("NodeDetail_NotesCount_One", _vm.NotesSummary);
        var raised = new List<string?>();
        _vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        _vm.IsReadingMode = true;

        Assert.Equal("Conversation", _vm.DisplaySummary);              // no persistence
        Assert.Equal("NodeDetail_NoneShort", _vm.NotesSummary);        // a note that isn't shown isn't counted
        foreach (var name in new[]
                 {
                     nameof(NodeDetailViewModel.DisplaySummary), nameof(NodeDetailViewModel.NotesSummary),
                     nameof(NodeDetailViewModel.IsSpeakerGuidBoxVisible), nameof(NodeDetailViewModel.IsListenerGuidBoxVisible),
                 })
            Assert.Contains(name, raised);
    }
}
