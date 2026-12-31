using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DialogEditor.Core.Editing;
using DialogEditor.Core.GameData;
using DialogEditor.Core.Layout;
using DialogEditor.Core.Models;
using DialogEditor.Patch;
using DialogEditor.Patch.Diff;
using DialogEditor.ViewModels.Resources;
using DialogEditor.Core.Logging;
using DialogEditor.ViewModels.Services;
using DialogEditor.Core.Localisation;

namespace DialogEditor.ViewModels;

public record EndpointOption(string Label, DiffEndpoint Endpoint);

public partial class DiffViewModel : ObservableObject
{
    private readonly IGitRunner          _git;
    private readonly IDispatcher         _dispatcher;
    private readonly string              _projectFilePath;
    private readonly IGameDataProvider?  _provider;
    private readonly string              _language;
    private readonly ProjectVersionLoader _loader;

    private DialogProject? _leftProject;
    private DialogProject? _rightProject;

    private readonly Dictionary<int, Dictionary<string, (string Default, string Female)>> _leftTextById  = new();
    private readonly Dictionary<int, Dictionary<string, (string Default, string Female)>> _rightTextById = new();
    private ConversationViewModel? _observedCanvas;

    private static readonly IReadOnlyDictionary<string, (string Default, string Female)> EmptyLangMap =
        new Dictionary<string, (string Default, string Female)>();

    public IReadOnlyList<EndpointOption>           EndpointOptions { get; }
    public ObservableCollection<ConversationChange> Changes         { get; } = [];
    public ObservableCollection<ConversationChangeViewModel> Groups  { get; } = [];

    [ObservableProperty] private EndpointOption?      _leftEndpoint;
    [ObservableProperty] private EndpointOption?      _rightEndpoint;
    [ObservableProperty] private ConversationChange?  _selected;
    [ObservableProperty] private string               _statusText  = "";
    [ObservableProperty] private ConversationViewModel? _diffCanvas;
    [ObservableProperty] private string               _canvasHint  = "";
    [ObservableProperty] private CanvasMode           _canvasMode  = CanvasMode.Changes;
    [ObservableProperty] private ConversationChangeViewModel? _selectedGroup;
    [ObservableProperty] private NodeDiffDetailViewModel? _selectedNodeDetail;
    [ObservableProperty] private bool _autoPullDependencies = true;

    // True when exactly one endpoint is the working copy (the writable target).
    private bool WorkingCopyIsEndpoint =>
        (LeftEndpoint?.Endpoint is DiffEndpoint.WorkingCopy) ^
        (RightEndpoint?.Endpoint is DiffEndpoint.WorkingCopy);

    private DialogProject? TargetProject =>
        LeftEndpoint?.Endpoint is DiffEndpoint.WorkingCopy ? _leftProject : _rightProject;
    private DialogProject? SourceProject =>
        LeftEndpoint?.Endpoint is DiffEndpoint.WorkingCopy ? _rightProject : _leftProject;

    public bool CanApply =>
        WorkingCopyIsEndpoint && TargetProject is not null && SourceProject is not null
        && Groups.Any(g => g.SelectedNodeIds.Count > 0);

    /// <summary>Raised when the user brings in changes; the host persists the new project.</summary>
    public Action<DialogProject>? CommitApply { get; set; }

    /// <summary>Raised when the user clicks "Undo bring-in"; the host reverses the last apply.</summary>
    public Action? RequestUndoApply { get; set; }

    public ObservableCollection<DanglingLink> DanglingLinks { get; } = [];

    public ObservableCollection<string> DanglingLinkDescriptions { get; } = [];

    /// XAML previously formatted DanglingLinks.Count via StringFormat, which
    /// cannot pluralise; the text lives here now so FormatCount can.
    public string DanglingWarningText => Loc.FormatCount("Diff_DanglingWarning", DanglingLinks.Count);

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        if (TargetProject is null || SourceProject is null) return;

        var selection = Groups
            .SelectMany(g => g.SelectedNodeIds.Select(id => new NodeSelection(g.Name, id)))
            .ToList();
        if (selection.Count == 0) return;

        DialogProject result;
        try
        {
            result = NodeApplyBuilder.Apply(TargetProject, SourceProject, selection);
        }
        catch (Exception ex)
        {
            AppLog.Error("DiffViewModel: bring-in failed", ex);
            StatusText = Loc.Format("Status_BringInError", ex.Message);
            return;
        }

        DanglingLinks.Clear();
        DanglingLinkDescriptions.Clear();
        foreach (var d in NodeLinkAnalyzer.Analyze(result))
        {
            DanglingLinks.Add(d);
            DanglingLinkDescriptions.Add(
                Loc.Format("Diff_DanglingRow", d.Conversation, d.FromNode, d.ToNode));
        }
        OnPropertyChanged(nameof(DanglingWarningText));

        CommitApply?.Invoke(result);
        StatusText = Loc.FormatCount("Status_BroughtIn", selection.Count);
    }

    public DiffViewModel(
        IGitRunner        git,
        IDispatcher       dispatcher,
        string            projectFilePath,
        IGameDataProvider? provider = null,
        string            language  = "en",
        string?           initialRightRef = null)
    {
        _git             = git;
        _dispatcher      = dispatcher;
        _projectFilePath = projectFilePath;
        _provider        = provider;
        _language        = language;
        _loader          = new ProjectVersionLoader(git);

        var options = BuildEndpointOptions().ToList();
        var workingCopyOption = options.First(o => o.Endpoint is DiffEndpoint.WorkingCopy);

        EndpointOption right;
        if (initialRightRef is not null)
        {
            // The caller may pass a full sha while the enumerated commits use short
            // shas (or vice versa), so treat a sha-prefix match as the same commit.
            var match = options.FirstOrDefault(
                o => o.Endpoint is DiffEndpoint.GitRef g && RefsMatch(g.Ref, initialRightRef));
            if (match is null)
            {
                // Commit older than the enumerated list (or otherwise absent):
                // synthesize an option so any historical commit is reachable.
                match = new EndpointOption(initialRightRef, new DiffEndpoint.GitRef(initialRightRef));
                options.Insert(1, match);   // just after the working-copy option
            }
            right = match;
        }
        else
        {
            right = options.FirstOrDefault(o => o.Endpoint is DiffEndpoint.GitRef) ?? workingCopyOption;
        }

        EndpointOptions = options;
        // Your copy on the left (the bring-in target); the other version on the right.
        // This makes the left→right diff direction match what "Bring in" does.
        LeftEndpoint  = workingCopyOption;
        RightEndpoint = right;

        Recompute();
    }

    // ── partial callbacks from [ObservableProperty] ───────────────────────

    partial void OnLeftEndpointChanged(EndpointOption? value)  => Recompute();
    partial void OnRightEndpointChanged(EndpointOption? value) => Recompute();

    partial void OnSelectedChanged(ConversationChange? value)
    {
        OnPropertyChanged(nameof(ShowSelectHint));
        BuildDiffCanvas();
    }

    partial void OnSelectedGroupChanged(ConversationChangeViewModel? value)
        => Selected = value is null ? null : Changes.FirstOrDefault(c => c.Name == value.Name);

    // ── private ───────────────────────────────────────────────────────────

    // A full sha and its abbreviated form refer to the same commit. Match on
    // equality, or when one is a hex prefix of the other of at least 7 chars
    // (git's default abbreviation floor) — so a short branch name can't match by
    // coincidence, and non-sha refs (branch names) only match exactly.
    private static bool RefsMatch(string a, string b)
    {
        if (a == b) return true;
        var (shorter, longer) = a.Length <= b.Length ? (a, b) : (b, a);
        return shorter.Length >= 7
            && shorter.All(Uri.IsHexDigit)
            && longer.StartsWith(shorter, StringComparison.OrdinalIgnoreCase);
    }

    private IReadOnlyList<EndpointOption> BuildEndpointOptions()
    {
        var options = new List<EndpointOption>
        {
            new(Loc.Get("Diff_WorkingCopy"), new DiffEndpoint.WorkingCopy()),
        };

        var dir = Path.GetDirectoryName(Path.GetFullPath(_projectFilePath));
        if (dir is null) return options;

        try
        {
            // Branches
            var branchResult = _git.Run(dir, "branch", "--format=%(refname:short)");
            if (branchResult.Ok)
            {
                foreach (var raw in branchResult.StdOut.Split('\n'))
                {
                    var name = raw.Trim();
                    if (name.Length > 0)
                        options.Add(new EndpointOption(name, new DiffEndpoint.GitRef(name)));
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"DiffViewModel: failed to list git branches: {ex.Message}");
        }

        try
        {
            // Recent commits
            var logResult = RunGitLog(dir);
            if (logResult.Ok)
            {
                foreach (var raw in logResult.StdOut.Split('\n'))
                {
                    var line = raw.Trim();
                    if (line.Length == 0) continue;
                    var sha = line.Split(' ')[0];
                    options.Add(new EndpointOption(line, new DiffEndpoint.GitRef(sha)));
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"DiffViewModel: failed to list git log: {ex.Message}");
        }

        return options;
    }

    // Set when an endpoint couldn't be loaded; StatusText then holds the reason.
    private bool _compareFailed;

    /// Why the changed-conversations list is empty, or "" when it has rows (GitHub issue 254).
    public string EmptyMessage => EmptyKey is { } key ? Loc.Get(key) : "";

    /// What to do about the empty list, or "" when it has rows.
    public string EmptyHint => EmptyKey is { } key ? Loc.Get(key + "Hint") : "";

    /// "Select a conversation from the list" only makes sense when the list has something in it.
    public bool ShowSelectHint => Groups.Count > 0 && Selected is null;

    private string? EmptyKey =>
        Groups.Count > 0                                  ? null
        : LeftEndpoint is null || RightEndpoint is null   ? "EmptyState_Diff_ChooseVersions"
        : _compareFailed                                  ? "EmptyState_Diff_Failed"
        : IsSameVersion(LeftEndpoint, RightEndpoint)      ? "EmptyState_Diff_SameVersion"
        :                                                   "EmptyState_Diff_NoChanges";

    private static bool IsSameVersion(EndpointOption a, EndpointOption b) =>
        ReferenceEquals(a, b)
        || (a.Endpoint, b.Endpoint) switch
        {
            (DiffEndpoint.WorkingCopy, DiffEndpoint.WorkingCopy) => true,
            (DiffEndpoint.GitRef ga, DiffEndpoint.GitRef gb)     => RefsMatch(ga.Ref, gb.Ref),
            _                                                    => false,
        };

    private void Recompute()
    {
        _compareFailed = false;
        RecomputeChanges();
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(EmptyHint));
        OnPropertyChanged(nameof(ShowSelectHint));
    }

    private void RecomputeChanges()
    {
        Changes.Clear();
        Groups.Clear();
        _leftProject  = null;
        _rightProject = null;

        if (LeftEndpoint is null || RightEndpoint is null)
            return;

        try
        {
            _leftProject = _loader.Load(LeftEndpoint.Endpoint, _projectFilePath);
        }
        catch (DiffException ex)
        {
            AppLog.Warn($"DiffViewModel: diff failed: {ex.Message}");
            _compareFailed = true;
            StatusText = MapDiffError(ex, LeftEndpoint.Label);
            BuildDiffCanvas();
            return;
        }

        try
        {
            _rightProject = _loader.Load(RightEndpoint.Endpoint, _projectFilePath);
        }
        catch (DiffException ex)
        {
            AppLog.Warn($"DiffViewModel: diff failed: {ex.Message}");
            _compareFailed = true;
            StatusText = MapDiffError(ex, RightEndpoint.Label);
            BuildDiffCanvas();
            return;
        }

        var results = ProjectDiff.Diff(_leftProject, _rightProject);

        foreach (var change in results)
            Changes.Add(change);

        foreach (var change in results)
        {
            var group = new ConversationChangeViewModel(change);
            group.SelectionChanged += OnSelectionChanged;
            var (outgoing, addedIds) = BuildDependencyData(change);
            group.SetDependencies(outgoing, addedIds);
            group.AutoPullEnabled = AutoPullDependencies;
            Groups.Add(group);
        }
        OnPropertyChanged(nameof(CanApply));

        StatusText = Loc.FormatCount("Status_DiffComputed", Changes.Count);

        // Reset canvas when endpoints change
        BuildDiffCanvas();
    }

    private (IReadOnlyDictionary<int, IReadOnlyList<int>> Outgoing, IReadOnlySet<int> AddedIds)
        BuildDependencyData(ConversationChange change)
    {
        var addedIds = (IReadOnlySet<int>)change.Added.ToHashSet();
        var outgoing = new Dictionary<int, IReadOnlyList<int>>();

        var sourcePatch = SourceProject?.Patches.GetValueOrDefault(change.Name);
        if (sourcePatch is not null)
        {
            foreach (var n in sourcePatch.AddedNodes)
                outgoing[n.NodeId] = n.Links.Select(l => l.ToNodeId).ToList();
            foreach (var m in sourcePatch.ModifiedNodes)
                outgoing[m.NodeId] = m.AddedLinks.Select(l => l.ToNodeId)
                    .Concat(m.ModifiedLinks.Select(l => l.ToNodeId)).ToList();
        }

        return (outgoing, addedIds);
    }

    partial void OnAutoPullDependenciesChanged(bool value)
    {
        foreach (var group in Groups)
            group.AutoPullEnabled = value;
    }

    private static string MapDiffError(DiffException ex, string endpointLabel) =>
        ex.Kind switch
        {
            DiffExceptionKind.NotARepo     => Loc.Get("Status_DiffNoRepo"),
            DiffExceptionKind.BadRef       => Loc.Format("Status_DiffBadRef", endpointLabel),
            DiffExceptionKind.FileNotFound => Loc.Get("Status_DiffFileNotFound"),
            DiffExceptionKind.ReadFailed   => Loc.Format("Status_DiffReadError", endpointLabel),
            DiffExceptionKind.ParseFailed  => Loc.Format("Status_DiffParseError", endpointLabel),
            DiffExceptionKind.GitMissing   => Loc.Get("Status_DiffGitMissing"),
            DiffExceptionKind.UnsupportedSchema => Loc.Format("Status_DiffUnsupportedSchema", endpointLabel),
            _                              => Loc.Format("Status_DiffLoadError", endpointLabel),
        };

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(CanApply));
        ApplyCommand.NotifyCanExecuteChanged();
        if (CanvasMode == CanvasMode.AppliedPreview) BuildDiffCanvas();
    }

    partial void OnCanvasModeChanged(CanvasMode value) => BuildDiffCanvas();

    private void ObserveCanvas(ConversationViewModel? canvas)
    {
        if (_observedCanvas is not null)
            _observedCanvas.PropertyChanged -= OnCanvasPropertyChanged;
        _observedCanvas = canvas;
        if (_observedCanvas is not null)
            _observedCanvas.PropertyChanged += OnCanvasPropertyChanged;
    }

    private void OnCanvasPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConversationViewModel.SelectedNode))
            UpdateSelectedNodeDetail();
    }

    private void UpdateSelectedNodeDetail()
    {
        var node = DiffCanvas?.SelectedNode;
        if (CanvasMode != CanvasMode.Changes || node is null
            || node.DiffStatus == DiffStatus.Unchanged)
        {
            SelectedNodeDetail = null;
            return;
        }

        var leftByLang  = _leftTextById.GetValueOrDefault(node.NodeId)  ?? EmptyLangMap;
        var rightByLang = _rightTextById.GetValueOrDefault(node.NodeId) ?? EmptyLangMap;
        SelectedNodeDetail = new NodeDiffDetailViewModel(
            node.NodeId, node.DiffStatus, _language, leftByLang, rightByLang,
            linksReordered: node.DiffStatus == DiffStatus.Changed && Selected is not null
                && _leftProject is not null && _rightProject is not null
                && ProjectDiff.LinkOrderDiffers(_leftProject, _rightProject, Selected.Name, node.NodeId));
    }

    private void BuildDiffCanvas()
    {
        SelectedNodeDetail = null;

        if (Selected is null)
        {
            ObserveCanvas(null);
            DiffCanvas  = null;
            CanvasHint  = "";
            _leftTextById.Clear();
            _rightTextById.Clear();
            return;
        }

        if (_provider is null)
        {
            ObserveCanvas(null);
            DiffCanvas  = null;
            CanvasHint  = Loc.Get("DiffWindow_NoGameFolder");
            _leftTextById.Clear();
            _rightTextById.Clear();
            return;
        }

        if (CanvasMode == CanvasMode.AppliedPreview && WorkingCopyIsEndpoint
            && TargetProject is not null && SourceProject is not null)
        {
            BuildAppliedPreviewCanvas();
            return;
        }

        try
        {
            var name = Selected.Name;

            // ── Reconstruct the RIGHT (new) conversation ──────────────────
            Conversation rightConv = ReconstructConversation(name, _rightProject, _provider, _language);

            var vm = new ConversationViewModel(_dispatcher);
            vm.Load(rightConv);
            vm.IsEditable = false;

            // ── Tint nodes according to diff ──────────────────────────────
            var addedSet    = Selected.Added.ToHashSet();
            var modifiedSet = Selected.Modified.ToHashSet();
            var removedSet  = Selected.Removed.ToHashSet();

            foreach (var node in vm.Nodes)
            {
                if (addedSet.Contains(node.NodeId))
                    node.DiffStatus = DiffStatus.Added;
                else if (modifiedSet.Contains(node.NodeId))
                    node.DiffStatus = DiffStatus.Changed;
                // NOTE: ProjectDiff is patch-relative (see ProjectDiff remarks). A node
                // present here but flagged Removed has "reverted to base" between the two
                // versions rather than being deleted; it is tinted Removed by design.
                else if (removedSet.Contains(node.NodeId))
                    node.DiffStatus = DiffStatus.Removed;
            }

            // ── Reconstruct the LEFT (old) conversation (primary language) to
            //    inject ghost nodes for removed entries ──────────────────────
            try
            {
                Conversation leftConv = ReconstructConversation(name, _leftProject, _provider, _language);

                if (removedSet.Count > 0)
                {
                    var ghosts = new List<ConversationNode>();
                    foreach (var leftNode in leftConv.Nodes)
                    {
                        if (!removedSet.Contains(leftNode.NodeId)) continue;
                        // Only inject if not already present (removed nodes are absent from right)
                        if (vm.Nodes.Any(n => n.NodeId == leftNode.NodeId)) continue;

                        var entry   = leftConv.Strings.Get(leftNode.NodeId);
                        var ghost   = new NodeViewModel(leftNode, entry, leftConv.Strings.IsMissing);
                        ghost.OnSelected   = n => vm.SelectedNode = n;
                        ghost.Input.Owner  = ghost;
                        ghost.Output.Owner = ghost;
                        ghost.DiffStatus   = DiffStatus.Removed;
                        vm.Nodes.Add(ghost);
                        ghosts.Add(leftNode);
                    }
                    if (ghosts.Count > 0)
                    {
                        LayOutWithRemoved(vm, rightConv, leftConv, ghosts);
                        AddRemovedLinks(vm, leftConv, ghosts);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn($"DiffViewModel: could not reconstruct left conversation for '{name}': {ex.Message}");
            }

            // ── Per-language before/after text caches for the detail panel ──
            var candidateLangs = new HashSet<string>(StringComparer.Ordinal) { _language };
            foreach (var k in _leftProject?.Patches.GetValueOrDefault(name)?.Translations.Keys
                              ?? Enumerable.Empty<string>())
                candidateLangs.Add(k);
            foreach (var k in _rightProject?.Patches.GetValueOrDefault(name)?.Translations.Keys
                              ?? Enumerable.Empty<string>())
                candidateLangs.Add(k);
            BuildTextCaches(name, candidateLangs);

            DiffCanvas = vm;
            CanvasHint = "";
            ObserveCanvas(vm);
            UpdateSelectedNodeDetail();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"DiffViewModel: BuildDiffCanvas failed for '{Selected?.Name}': {ex.Message}");
            ObserveCanvas(null);
            DiffCanvas  = null;
            CanvasHint  = Loc.Get("DiffWindow_CanvasError");
            _leftTextById.Clear();
            _rightTextById.Clear();
        }
    }

    /// Lays the canvas out again with the removed nodes in it: Load only places the nodes it is
    /// given, so removed ones all sat at the origin on top of each other (GitHub issue 412).
    /// The old version's links to them count too, so each lands about where it used to be.
    private static void LayOutWithRemoved(ConversationViewModel vm, Conversation right, Conversation left,
        IReadOnlyList<ConversationNode> removed)
    {
        var cards      = vm.Nodes.ToDictionary(n => n.NodeId);
        var removedIds = removed.Select(n => n.NodeId).ToHashSet();
        var leftLinks  = left.Nodes.ToDictionary(n => n.NodeId, n => n.Links);

        var nodes = right.Nodes
            .Select(n => n with
            {
                Links = [.. n.Links, .. leftLinks.GetValueOrDefault(n.NodeId, []).Where(l => removedIds.Contains(l.ToNodeId))],
            })
            .Concat(removed)
            .Select(n => n with { Links = [.. n.Links.Where(l => cards.ContainsKey(l.ToNodeId))] })
            .ToList();

        AutoLayoutService.Apply(nodes,
            id => CardMetrics.EstimateHeight(cards[id].DefaultText),
            (id, x, y) => cards[id].Location = new LayoutPoint(x, y));
    }

    /// Draws the old version's links that start or end at a removed node (GitHub issue 414). A link whose other
    /// end has no card is left out, as Load does. They go first because links are painted in this order: links
    /// into one node share an arrowhead, and a removed one on top would recolour the live one's.
    private static void AddRemovedLinks(ConversationViewModel vm, Conversation left,
        IReadOnlyList<ConversationNode> removed)
    {
        var cards      = vm.Nodes.ToDictionary(n => n.NodeId);
        var removedIds = removed.Select(n => n.NodeId).ToHashSet();

        var at = 0;
        foreach (var link in left.Nodes.SelectMany(n => n.Links))
        {
            if (!removedIds.Contains(link.FromNodeId) && !removedIds.Contains(link.ToNodeId)) continue;
            if (!cards.TryGetValue(link.FromNodeId, out var from) || !cards.TryGetValue(link.ToNodeId, out var to)) continue;
            vm.Connections.Insert(at++, new ConnectionViewModel(from.Output, to.Input,
                link.QuestionNodeTextDisplay, link.RandomWeight, link.Conditions) { IsRemoved = true });
        }
    }

    // Reconstructs each diff side once per candidate language and caches each
    // node's (default, female) text per language, for the before/after panel.
    private void BuildTextCaches(string name, IEnumerable<string> languages)
    {
        _leftTextById.Clear();
        _rightTextById.Clear();
        if (_provider is null) return;

        foreach (var lang in languages)
        {
            FillLangCache(_rightTextById, name, _rightProject, lang);
            FillLangCache(_leftTextById,  name, _leftProject,  lang);
        }
    }

    private void FillLangCache(
        Dictionary<int, Dictionary<string, (string Default, string Female)>> cache,
        string name, DialogProject? project, string lang)
    {
        try
        {
            var conv = ReconstructConversation(name, project, _provider!, lang);
            foreach (var n in conv.Nodes)
            {
                var e = conv.Strings.Get(n.NodeId);
                if (!cache.TryGetValue(n.NodeId, out var byLang))
                    cache[n.NodeId] = byLang = new Dictionary<string, (string Default, string Female)>(StringComparer.Ordinal);
                byLang[lang] = (e?.DefaultText ?? "", e?.FemaleText ?? "");
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"DiffViewModel: text cache for '{name}' [{lang}] failed: {ex.Message}");
        }
    }

    private void BuildAppliedPreviewCanvas()
    {
        SelectedNodeDetail = null;
        _leftTextById.Clear();
        _rightTextById.Clear();
        try
        {
            var name = Selected!.Name;
            var selection = Groups
                .Where(g => g.Name == name)
                .SelectMany(g => g.SelectedNodeIds.Select(id => new NodeSelection(name, id)))
                .ToList();

            var projected = NodeApplyBuilder.Apply(TargetProject!, SourceProject!, selection);

            // What changes in the working copy as a result (target → projected).
            var change = ProjectDiff.Diff(TargetProject!, projected)
                .FirstOrDefault(c => c.Name == name);

            Conversation conv = ReconstructConversation(name, projected, _provider!, _language);
            var vm = new ConversationViewModel(_dispatcher);
            vm.Load(conv);
            vm.IsEditable = false;

            if (change is not null)
            {
                var addedSet   = change.Added.ToHashSet();
                var changedSet = change.Modified.ToHashSet();
                var removedSet = change.Removed.ToHashSet();
                foreach (var node in vm.Nodes)
                {
                    if (addedSet.Contains(node.NodeId))        node.DiffStatus = DiffStatus.Added;
                    else if (changedSet.Contains(node.NodeId)) node.DiffStatus = DiffStatus.Changed;
                    else if (removedSet.Contains(node.NodeId)) node.DiffStatus = DiffStatus.Removed;
                }
            }

            DiffCanvas = vm;
            ObserveCanvas(null);
            CanvasHint = "";
        }
        catch (Exception ex)
        {
            AppLog.Warn($"DiffViewModel: applied-preview build failed for '{Selected?.Name}': {ex.Message}");
            ObserveCanvas(null);
            DiffCanvas = null;
            CanvasHint = Loc.Get("DiffWindow_CanvasError");
        }
    }

    /// <summary>
    /// Reconstructs the effective Conversation for <paramref name="name"/> from
    /// <paramref name="project"/>'s patch (if present) over the game-data base, or
    /// just the base conversation if there is no patch.
    /// </summary>
    private Conversation ReconstructConversation(
        string name, DialogProject? project, IGameDataProvider provider, string language)
    {
        var file = provider.FindConversation(name);

        if (project is not null && project.Patches.TryGetValue(name, out var patch))
        {
            if (file is not null)
            {
                // Base from disk + apply patch
                var conv     = provider.LoadConversation(file);
                var baseSnap = ConversationSnapshotBuilder.Build(conv);
                var merged   = PatchApplier.Apply(baseSnap, patch, ignoreConflicts: true);
                var translations = patch.Translations.GetValueOrDefault(language);
                return ConversationSnapshotBuilder.ToConversation(name, merged, translations);
            }
            else
            {
                // New conversation (no on-disk file): apply patch over empty snapshot
                var baseSnap = new ConversationEditSnapshot([]);
                var merged   = PatchApplier.Apply(baseSnap, patch, ignoreConflicts: true);
                var translations = patch.Translations.GetValueOrDefault(language);
                return ConversationSnapshotBuilder.ToConversation(name, merged, translations);
            }
        }
        else if (file is not null)
        {
            // No patch — just the on-disk conversation
            return provider.LoadConversation(file);
        }
        else
        {
            // No game-data file and no patch → empty
            return new Conversation(name, [], new StringTable([]));
        }
    }

    // git's own pretty-format syntax, not prose: %h is the abbreviated hash and %s the
    // subject line, and the caller splits the result on the first space. A translated
    // format string would make git emit something unparseable — or nothing at all.
    [NotLocalised("git pretty-format arguments")]
    private GitResult RunGitLog(string dir) =>
        _git.Run(dir, "log", "-n", "20", $"--abbrev={CommitInfo.ShortLength}", "--format=%h %s");
}
