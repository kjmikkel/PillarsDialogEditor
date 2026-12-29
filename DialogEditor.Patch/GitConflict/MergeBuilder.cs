using DialogEditor.Core.Editing;
using DialogEditor.Core.Models;

namespace DialogEditor.Patch.GitConflict;

/// Produces the merged project from the user's per-conflict resolutions.
///
/// Because the reconstructed sides are identical outside git's conflict hunks,
/// the merge starts from the "mine" project and overlays only the values for
/// conflicts the user resolved to "theirs". Conversations present in only one
/// side are carried through unchanged. Editor-only data that cannot contradict the game
/// (node comments, canvas notes, layouts, word and ignore lists) is combined without asking.
///
/// Must run even when there are no conflicts: the analyzer reports only what is contested,
/// and relies on this merge to carry the rest of "theirs" over.
public static class MergeBuilder
{
    // Takes a list of (conflict, chosen side) pairs rather than a dictionary so we
    // don't depend on MergeConflict's value-equality as a hash key (two structurally
    // identical conflicts must not collapse into one entry).
    public static DialogProject Build(
        DialogProject mine,
        DialogProject theirs,
        IReadOnlyList<(MergeConflict Conflict, MergeSide Side)> choices)
    {
        var patches = new Dictionary<string, ConversationPatch>(mine.Patches);

        // Carry through conversations that exist only on the "theirs" side.
        foreach (var (conv, theirPatch) in theirs.Patches)
            if (!patches.ContainsKey(conv))
                patches[conv] = theirPatch;

        // Apply theirs-resolved conflicts, grouped per conversation.
        var theirsResolved = choices
            .Where(c => c.Side == MergeSide.Theirs)
            .Select(c => c.Conflict)
            .GroupBy(c => c.ConversationName);

        foreach (var group in theirsResolved)
        {
            var conv = group.Key;
            patches[conv] = ApplyToPatch(mine.Patches[conv], theirs.Patches[conv], group);
        }

        // Combine node comments, except where the user chose one side's whole conversation.
        var wholeConversation = choices
            .Where(c => c.Conflict.Kind == MergeConflictKind.ConversationLevel)
            .Select(c => c.Conflict.ConversationName)
            .ToHashSet();
        foreach (var (conv, minePatch) in mine.Patches)
            if (!wholeConversation.Contains(conv) && theirs.Patches.TryGetValue(conv, out var theirPatch))
                patches[conv] = patches[conv] with
                {
                    NodeComments = MergeComments(minePatch, theirPatch, patches[conv].DeletedNodeIds),
                };

        var result = mine with { Patches = patches };

        // Fold in theirs' canvas layout positions (per-node union; theirs wins on
        // overlap, matching DialogProject.MergeLayout) — cosmetic, auto-merged.
        foreach (var (conv, positions) in theirs.Layouts
                 ?? new Dictionary<string, IReadOnlyDictionary<int, LayoutPoint>>())
            result = result.MergeLayout(conv, positions);

        foreach (var (conv, notes) in theirs.Annotations
                 ?? new Dictionary<string, IReadOnlyList<AnnotationSnapshot>>())
            result = result.WithAnnotations(conv, MergeNotes(result.GetAnnotations(conv) ?? [], notes));

        foreach (var ignored in theirs.IgnoredDuplicates ?? [])
            result = result.WithIgnoredDuplicate(ignored);

        // Union the new-conversation lists — additive, so a conversation either side
        // created is never lost.
        var newConvs = (mine.NewConversations ?? [])
            .Concat(theirs.NewConversations ?? [])
            .Distinct()
            .ToList();

        // Same for the project spelling words (issue 9).
        var words = (mine.ProjectWords ?? []).Concat(theirs.ProjectWords ?? []).Distinct().ToList();
        if (words.Count > 0) result = result with { ProjectWords = words };

        return newConvs.Count > 0 ? result with { NewConversations = newConvs } : result;
    }

    // Two different comments on one node are joined rather than one being dropped. On one line,
    // because comments go into the translator CSV, where a line break splits the row.
    private static Dictionary<int, string> MergeComments(
        ConversationPatch mine, ConversationPatch theirs, IReadOnlyList<int> deletedNodeIds)
    {
        var merged = new Dictionary<int, string>(mine.NodeComments);
        foreach (var (nodeId, comment) in theirs.NodeComments)
            merged[nodeId] = merged.TryGetValue(nodeId, out var own) && own != comment
                ? $"{own} / {comment}"
                : comment;
        foreach (var id in deletedNodeIds)
            merged.Remove(id);
        return merged;
    }

    // A canvas note whose text differs on each side is kept twice, theirs under a new id. One that
    // only moved, resized or changed colour is not worth a duplicate, so mine is kept.
    private static List<AnnotationSnapshot> MergeNotes(
        IReadOnlyList<AnnotationSnapshot> mine, IReadOnlyList<AnnotationSnapshot> theirs)
    {
        var merged = mine.ToList();
        foreach (var note in theirs)
        {
            var own = merged.FirstOrDefault(n => n.Id == note.Id);
            if (own is null)
                merged.Add(note);
            else if (own.Title != note.Title || own.Body != note.Body)
                merged.Add(note with { Id = Guid.NewGuid().ToString() });
        }
        return merged;
    }

    private static ConversationPatch ApplyToPatch(
        ConversationPatch minePatch,
        ConversationPatch theirPatch,
        IEnumerable<MergeConflict> theirsConflicts)
    {
        var modifiedById = ById(minePatch.ModifiedNodes, m => m.NodeId);
        var addedById    = ById(minePatch.AddedNodes,    n => n.NodeId);
        var deleted      = minePatch.DeletedNodeIds.ToHashSet();

        var theirModById   = ById(theirPatch.ModifiedNodes, m => m.NodeId);
        var theirAddedById = ById(theirPatch.AddedNodes,    n => n.NodeId);

        // Mutable copy of mine's translations (lang -> list), plus a lookup of
        // theirs' translations by (nodeId, lang) for TranslationEdit overlays.
        var translations = minePatch.Translations.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
        var theirTr = new Dictionary<(int NodeId, string Lang), NodeTranslation>();
        foreach (var (lang, list) in theirPatch.Translations)
            foreach (var t in list)
                theirTr[(t.NodeId, lang)] = t;

        foreach (var c in theirsConflicts)
        {
            switch (c.Kind)
            {
                case MergeConflictKind.FieldEdit:
                    modifiedById[c.NodeId] = ApplyField(
                        modifiedById[c.NodeId], theirModById[c.NodeId], c.FieldName!);
                    break;

                case MergeConflictKind.TranslationEdit:
                    if (theirTr.TryGetValue((c.NodeId, c.FieldName!), out var theirText))
                        SetTranslation(translations, c.FieldName!, theirText);
                    break;

                case MergeConflictKind.DeleteVsEdit:
                    if (c.DeletedSide == MergeSide.Theirs)
                    {
                        // theirs deletes — drop the node, record the deletion
                        modifiedById.Remove(c.NodeId);
                        addedById.Remove(c.NodeId);
                        deleted.Add(c.NodeId);
                    }
                    else
                    {
                        // theirs edits — undo mine's deletion, take theirs' node
                        deleted.Remove(c.NodeId);
                        if (theirModById.TryGetValue(c.NodeId, out var tm))
                            modifiedById[c.NodeId] = tm;
                        if (theirAddedById.TryGetValue(c.NodeId, out var ta))
                            addedById[c.NodeId] = ta;
                        AddMissingText(translations, theirPatch, c.NodeId);
                    }
                    break;

                case MergeConflictKind.NodeAddAdd:
                    addedById[c.NodeId] = theirAddedById[c.NodeId];
                    AddMissingText(translations, theirPatch, c.NodeId);
                    break;

                case MergeConflictKind.ConversationLevel:
                    return theirPatch; // whole-conversation replacement
            }
        }

        return minePatch with
        {
            AddedNodes     = addedById.Values.ToList(),
            DeletedNodeIds = deleted.ToList(),
            ModifiedNodes  = modifiedById.Values.ToList(),
            Translations   = translations.ToDictionary(
                kv => kv.Key, kv => (IReadOnlyList<NodeTranslation>)kv.Value),
        };
    }

    // A node taken whole from theirs brings its text along, which lives in Translations and not in
    // the node. Languages mine also has are left alone: a difference there is a TranslationEdit
    // conflict with its own choice.
    private static void AddMissingText(
        Dictionary<string, List<NodeTranslation>> translations, ConversationPatch theirPatch, int nodeId)
    {
        foreach (var (lang, list) in theirPatch.Translations)
            foreach (var text in list)
                if (text.NodeId == nodeId
                    && !(translations.TryGetValue(lang, out var own) && own.Any(t => t.NodeId == nodeId)))
                    SetTranslation(translations, lang, text);
    }

    // Replace (or add) the translation for a node within a language list.
    private static void SetTranslation(
        Dictionary<string, List<NodeTranslation>> translations, string lang, NodeTranslation t)
    {
        if (!translations.TryGetValue(lang, out var list))
            translations[lang] = list = [];
        var idx = list.FindIndex(x => x.NodeId == t.NodeId);
        if (idx >= 0) list[idx] = t;
        else          list.Add(t);
    }

    // Index by id with last-wins semantics — tolerant of a malformed reconstruction
    // that yields duplicate NodeIds (a plain ToDictionary would throw).
    private static Dictionary<int, T> ById<T>(IEnumerable<T> items, Func<T, int> key)
    {
        var map = new Dictionary<int, T>();
        foreach (var item in items)
            map[key(item)] = item;
        return map;
    }

    // Returns a copy of `mineMod` with the named field taken from `theirMod`.
    private static NodeModification ApplyField(
        NodeModification mineMod, NodeModification theirMod, string field)
    {
        if (field == "Conditions")
            return new NodeModification(
                mineMod.NodeId, mineMod.FieldChanges,
                mineMod.AddedLinks, mineMod.DeletedLinks, mineMod.ModifiedLinks)
            {
                UpdatedConditions = theirMod.UpdatedConditions,
                UpdatedScripts    = mineMod.UpdatedScripts,
                UpdatedLinkOrder  = mineMod.UpdatedLinkOrder,
            };

        if (field == "Scripts")
            return new NodeModification(
                mineMod.NodeId, mineMod.FieldChanges,
                mineMod.AddedLinks, mineMod.DeletedLinks, mineMod.ModifiedLinks)
            {
                UpdatedConditions = mineMod.UpdatedConditions,
                UpdatedScripts    = theirMod.UpdatedScripts,
                UpdatedLinkOrder  = mineMod.UpdatedLinkOrder,
            };

        if (field == "LinkOrder")
            return new NodeModification(
                mineMod.NodeId, mineMod.FieldChanges,
                mineMod.AddedLinks, mineMod.DeletedLinks, mineMod.ModifiedLinks)
            {
                UpdatedConditions = mineMod.UpdatedConditions,
                UpdatedScripts    = mineMod.UpdatedScripts,
                UpdatedLinkOrder  = theirMod.UpdatedLinkOrder,
            };

        var fields = new Dictionary<string, FieldChange>(mineMod.FieldChanges)
        {
            [field] = theirMod.FieldChanges[field],
        };
        return new NodeModification(
            mineMod.NodeId, fields,
            mineMod.AddedLinks, mineMod.DeletedLinks, mineMod.ModifiedLinks)
        {
            UpdatedConditions = mineMod.UpdatedConditions,
            UpdatedScripts    = mineMod.UpdatedScripts,
            UpdatedLinkOrder  = mineMod.UpdatedLinkOrder,
        };
    }
}
