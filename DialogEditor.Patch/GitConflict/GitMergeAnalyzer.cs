using System.Text.Json;
using DialogEditor.Core.Models;

namespace DialogEditor.Patch.GitConflict;

/// Value-aware diff of two reconstructed project sides ("mine" and "theirs").
/// Emits a conflict only where the two sides actually disagree — because the
/// reconstructed sides are byte-identical outside git's conflict hunks, the
/// differences found here are exactly the conflicting regions.
///
/// Models its traversal on <see cref="ConflictDetector"/> but compares values
/// rather than merely flagging fields touched by both sides.
public static class GitMergeAnalyzer
{
    public static List<MergeConflict> Analyze(DialogProject mine, DialogProject theirs)
    {
        var conflicts = new List<MergeConflict>();

        foreach (var (convName, minePatch) in mine.Patches)
        {
            // A conversation present in only one side is not a conflict — it is
            // carried through unchanged by the merge.
            if (!theirs.Patches.TryGetValue(convName, out var theirPatch))
                continue;

            AnalyzeConversation(convName, minePatch, theirPatch, conflicts);
        }

        return conflicts;
    }

    private static void AnalyzeConversation(
        string conv, ConversationPatch mine, ConversationPatch theirs, List<MergeConflict> conflicts)
    {
        var granular = new List<MergeConflict>();

        // ── Field edits ──────────────────────────────────────────────────
        var mineFields  = BuildFieldMap(mine);
        var theirFields = BuildFieldMap(theirs);

        foreach (var (key, mineValue) in mineFields)
        {
            if (theirFields.TryGetValue(key, out var theirValue)
                && !string.Equals(mineValue, theirValue, StringComparison.Ordinal))
            {
                granular.Add(new MergeConflict(
                    MergeConflictKind.FieldEdit, conv, key.NodeId, key.Field, mineValue, theirValue));
            }
        }

        // ── Delete-vs-edit ───────────────────────────────────────────────
        var mineTouched  = TouchedNodeIds(mine);
        var theirTouched = TouchedNodeIds(theirs);

        // The deleting side has no value to show; ConflictRowViewModel labels it from
        // DeletedSide, which is also what MergeBuilder branches on.
        foreach (var nodeId in mine.DeletedNodeIds)
            if (theirTouched.Contains(nodeId))
            {
                var edit = DescribeTouched(theirs, nodeId);
                granular.Add(new MergeConflict(
                    MergeConflictKind.DeleteVsEdit, conv, nodeId, null, "", edit.Fields)
                { DeletedSide = MergeSide.Mine, EditSummary = edit.Summary });
            }

        foreach (var nodeId in theirs.DeletedNodeIds)
            if (mineTouched.Contains(nodeId))
            {
                var edit = DescribeTouched(mine, nodeId);
                granular.Add(new MergeConflict(
                    MergeConflictKind.DeleteVsEdit, conv, nodeId, null, edit.Fields, "")
                { DeletedSide = MergeSide.Theirs, EditSummary = edit.Summary });
            }

        // ── Add/add ──────────────────────────────────────────────────────
        // Last-wins index — tolerant of a malformed reconstruction with
        // duplicate NodeIds (a plain ToDictionary would throw).
        var theirAdded = new Dictionary<int, Core.Editing.NodeEditSnapshot>();
        foreach (var node in theirs.AddedNodes)
            theirAdded[node.NodeId] = node;

        foreach (var mineNode in mine.AddedNodes)
        {
            if (!theirAdded.TryGetValue(mineNode.NodeId, out var theirNode))
                continue;

            var mineJson  = JsonSerializer.Serialize(mineNode);
            var theirJson = JsonSerializer.Serialize(theirNode);
            if (!string.Equals(mineJson, theirJson, StringComparison.Ordinal))
                granular.Add(new MergeConflict(
                    MergeConflictKind.NodeAddAdd, conv, mineNode.NodeId, null, mineJson, theirJson));
        }

        // ── Translation (text) edits ─────────────────────────────────────
        // Node text lives in Translations[lang], not FieldChanges (see DiffEngine),
        // so text conflicts surface only here.
        var mineTr  = BuildTranslationMap(mine);
        var theirTr = BuildTranslationMap(theirs);

        foreach (var (key, mineT) in mineTr)
        {
            if (theirTr.TryGetValue(key, out var theirT) && !mineT.Equals(theirT))
                granular.Add(new MergeConflict(
                    MergeConflictKind.TranslationEdit, conv, key.NodeId, key.Lang,
                    mineT.DefaultText, theirT.DefaultText)
                {
                    MineFemaleValue   = mineT.FemaleText,
                    TheirsFemaleValue = theirT.FemaleText,
                });
        }

        // ── Conversation-level fallback ──────────────────────────────────
        // If theirs holds content the per-node merge can't preserve — an addition,
        // deletion, field, or translation on a node not wholly covered by a
        // delete-vs-edit / add-add — the granular merge would silently drop it.
        // Replace the granular conflicts with one whole-conversation choice.
        var wholeCovered = granular
            .Where(c => c.Kind is MergeConflictKind.DeleteVsEdit or MergeConflictKind.NodeAddAdd)
            .Select(c => c.NodeId)
            .ToHashSet();

        if (HasUncoveredTheirsContent(mine, theirs, mineFields, theirFields, mineTr, theirTr, wholeCovered))
            conflicts.Add(new MergeConflict(
                MergeConflictKind.ConversationLevel, conv, -1, null, "", "")
            {
                MineCounts   = CountPatch(mine),
                TheirsCounts = CountPatch(theirs),
            });
        else
            conflicts.AddRange(granular);
    }

    // True when theirs has any added node, deletion, modified field, link edit, or translation
    // that mine lacks and that no whole-node conflict (delete-vs-edit / add-add) covers
    // — i.e. content the granular merge (mine base + per-node overlays) would lose.
    // Node comments are not checked: MergeBuilder keeps both sides' (they never reach the game).
    private static bool HasUncoveredTheirsContent(
        ConversationPatch mine, ConversationPatch theirs,
        Dictionary<(int NodeId, string Field), string> mineFields,
        Dictionary<(int NodeId, string Field), string> theirFields,
        Dictionary<(int NodeId, string Lang), NodeTranslation> mineTr,
        Dictionary<(int NodeId, string Lang), NodeTranslation> theirTr,
        HashSet<int> wholeCovered)
    {
        var mineAdded   = mine.AddedNodes.Select(n => n.NodeId).ToHashSet();
        var mineDeleted = mine.DeletedNodeIds.ToHashSet();

        foreach (var node in theirs.AddedNodes)
            if (!mineAdded.Contains(node.NodeId) && !wholeCovered.Contains(node.NodeId))
                return true;

        foreach (var id in theirs.DeletedNodeIds)
            if (!mineDeleted.Contains(id) && !wholeCovered.Contains(id))
                return true;

        foreach (var key in theirFields.Keys)
            if (!wholeCovered.Contains(key.NodeId) && !mineFields.ContainsKey(key))
                return true;

        foreach (var key in theirTr.Keys)
            if (!wholeCovered.Contains(key.NodeId) && !mineTr.ContainsKey(key))
                return true;

        // Compared by value, not only by target: the same link edited two ways has no per-link
        // conflict kind of its own, so it needs the whole-conversation choice as well.
        var mineLinks = BuildLinkEdits(mine);
        foreach (var edit in BuildLinkEdits(theirs))
            if (!wholeCovered.Contains(edit.NodeId) && !mineLinks.Contains(edit))
                return true;

        return false;
    }

    // Per-side change counts for a whole-conversation conflict. ConflictRowViewModel
    // turns these into the compact summary the dialog shows, e.g. "+1 ~2 -0 (3 text)".
    private static PatchCounts CountPatch(ConversationPatch p) => new(
        p.AddedNodes.Count,
        p.ModifiedNodes.Count,
        p.DeletedNodeIds.Count,
        p.Translations.Sum(kv => kv.Value.Count));

    private static Dictionary<(int NodeId, string Lang), NodeTranslation> BuildTranslationMap(ConversationPatch patch)
    {
        var map = new Dictionary<(int, string), NodeTranslation>();
        foreach (var (lang, list) in patch.Translations)
            foreach (var t in list)
                map[(t.NodeId, lang)] = t;   // last-wins
        return map;
    }

    // Every link a patch adds, deletes or modifies, JSON-encoded so conditions compare by value.
    private static HashSet<(int NodeId, string Edit, string Value)> BuildLinkEdits(ConversationPatch patch)
    {
        var set = new HashSet<(int, string, string)>();
        foreach (var mod in patch.ModifiedNodes)
        {
            foreach (var l in mod.AddedLinks)
                set.Add((mod.NodeId, nameof(mod.AddedLinks), JsonSerializer.Serialize(l)));
            foreach (var l in mod.DeletedLinks)
                set.Add((mod.NodeId, nameof(mod.DeletedLinks), JsonSerializer.Serialize(l)));
            foreach (var l in mod.ModifiedLinks)
                set.Add((mod.NodeId, nameof(mod.ModifiedLinks), JsonSerializer.Serialize(l)));
        }
        return set;
    }

    // (nodeId, field) -> comparable value. FieldChanges contribute their `To`
    // value; the replace-all Conditions/Scripts/LinkOrder lists are JSON-encoded so they
    // can be compared as a single pseudo-field (mirrors ConflictDetector).
    private static Dictionary<(int NodeId, string Field), string> BuildFieldMap(ConversationPatch patch)
    {
        var map = new Dictionary<(int, string), string>();
        foreach (var mod in patch.ModifiedNodes)
        {
            foreach (var (field, change) in mod.FieldChanges)
                map[(mod.NodeId, field)] = change.To;

            if (mod.UpdatedConditions is not null)
                map[(mod.NodeId, "Conditions")] = JsonSerializer.Serialize(mod.UpdatedConditions);
            if (mod.UpdatedScripts is not null)
                map[(mod.NodeId, "Scripts")] = JsonSerializer.Serialize(mod.UpdatedScripts);
            if (mod.UpdatedLinkOrder is not null)
                map[(mod.NodeId, "LinkOrder")] = JsonSerializer.Serialize(mod.UpdatedLinkOrder);
        }
        return map;
    }

    private static HashSet<int> TouchedNodeIds(ConversationPatch patch)
    {
        var set = patch.ModifiedNodes.Select(m => m.NodeId).ToHashSet();
        foreach (var node in patch.AddedNodes)
            set.Add(node.NodeId);
        return set;
    }

    // What the side that KEPT the node did (vs the deleting side), for the resolution
    // dialog. Field names rather than raw JSON — readable, and language-neutral. When
    // there are no field names to list the answer is a word, which this assembly cannot
    // localise, so it travels as Summary and ConflictRowViewModel renders it.
    private static (string Fields, MergeEditSummary? Summary) DescribeTouched(
        ConversationPatch patch, int nodeId)
    {
        if (patch.AddedNodes.Any(n => n.NodeId == nodeId))
            return ("", MergeEditSummary.Added);

        var mod = patch.ModifiedNodes.FirstOrDefault(m => m.NodeId == nodeId);
        if (mod is not null)
        {
            var fields = mod.FieldChanges.Keys.ToList();
            if (mod.UpdatedConditions is not null) fields.Add("Conditions");
            if (mod.UpdatedScripts is not null)    fields.Add("Scripts");
            if (mod.UpdatedLinkOrder is not null)  fields.Add("LinkOrder");
            if (fields.Count > 0) return (string.Join(", ", fields), null);
        }

        return ("", MergeEditSummary.Modified);
    }
}
