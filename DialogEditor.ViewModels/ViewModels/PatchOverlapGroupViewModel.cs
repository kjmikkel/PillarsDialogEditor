using DialogEditor.Patch;
using DialogEditor.ViewModels.Resources;

namespace DialogEditor.ViewModels;

/// <summary>
/// The overlaps between two mods, as someone installing them needs to read it: which two, how much, and
/// which one wins (GitHub issue 390). The single lines are in <see cref="Rows"/>, shown on request.
///
/// A line one mod removes and the other changes is a group of its own: PatchMerger keeps every removal,
/// so there the order in the list decides nothing and "move it lower" would be wrong advice.
/// </summary>
public sealed class PatchOverlapGroupViewModel
{
    private readonly bool _isRemoval;

    private PatchOverlapGroupViewModel(string winner, string loser, bool isRemoval, IEnumerable<PatchConflict> conflicts)
    {
        Winner     = winner;
        Loser      = loser;
        _isRemoval = isRemoval;
        // The detector lists settings first, then removals, new lines, links and texts. Read by
        // conversation and line instead, so everything about one line is together.
        var byConversation = conflicts.GroupBy(c => c.ConversationName).ToList();
        Rows = [.. byConversation.SelectMany(g => g.OrderBy(c => c.NodeId)).Select(c => new PatchConflictRowViewModel(c))];
        Conversations = [.. byConversation.Select(g =>
            Loc.FormatCount("PatchManager_OverlapConversation", g.Count(), g.Key))];
    }

    /// The groups for a set of conflicts, whose patch indices point into <paramref name="modNames"/>.
    public static IReadOnlyList<PatchOverlapGroupViewModel> From(
        IEnumerable<PatchConflict> conflicts, IReadOnlyList<string> modNames) =>
        [.. conflicts
            // For a removal the first index is the mod that removes the line; for the rest the second is
            // the one lower in the list. Grouped by index, not name: two mods can share a name.
            .GroupBy(c => (Winner: c.IsDeletion ? c.FirstPatchIndex : c.SecondPatchIndex,
                           Loser:  c.IsDeletion ? c.SecondPatchIndex : c.FirstPatchIndex, c.IsDeletion))
            .Select(g => new PatchOverlapGroupViewModel(modNames[g.Key.Winner], modNames[g.Key.Loser], g.Key.IsDeletion, g))];

    /// The mod whose version ends up in the game.
    public string Winner { get; }
    public string Loser  { get; }

    /// One sentence: who wins over whom, and in how many places.
    public string Heading => Loc.FormatCount(
        _isRemoval ? "PatchManager_OverlapRemoval" : "PatchManager_OverlapGroup", Rows.Count, Winner, Loser);

    /// "companion_eder_hub: 12 places", one per conversation.
    public IReadOnlyList<string> Conversations { get; }

    public IReadOnlyList<PatchConflictRowViewModel> Rows { get; }

    /// What a screen reader calls this group's Details button: there is one per pair of mods.
    public string DetailsName => Loc.Format("PatchManager_OverlapDetailsName", Winner, Loser);
}
