using DialogEditor.Patch;
using DialogEditor.ViewModels.Resources;

namespace DialogEditor.ViewModels;

/// <summary>
/// One line in the details of the Patch Manager's overlap summary; PatchOverlapGroupViewModel says
/// which two mods it is about and which one wins.
///
/// It exists because PatchConflict has nowhere to put words: the record is the identity
/// of a conflict (ConflictDetector de-duplicates on its fields) as much as its content,
/// and DialogEditor.Patch references only Core, so it cannot reach Loc. Every string the
/// conflict list shows is therefore resolved here, at the first layer allowed to speak a
/// language. Mirrors ConflictRowViewModel for git merges.
/// </summary>
public sealed class PatchConflictRowViewModel(PatchConflict conflict)
{
    /// The conflict this row renders. PatchManagerViewModel reads the patch indices off
    /// it to flag the entries involved.
    public PatchConflict Conflict => conflict;

    public string ConversationName => conflict.ConversationName;
    public int    NodeId           => conflict.NodeId;

    /// What the two mods disagree about, in words a player knows (GitHub issue 390): the editor's own
    /// names for these settings mean nothing to someone who only installs mods.
    /// PatchConflict.FieldName is null for the kinds with no single setting to name; it used to carry
    /// the English "(deleted)" itself, which made the de-duplication key depend on the UI language.
    public string FieldLabel => conflict.Kind switch
    {
        PatchConflictKind.Deletion  => Loc.Get("PatchManager_DeletedField"),
        PatchConflictKind.AddedNode => Loc.Get("PatchManager_AddedNodeField"),
        PatchConflictKind.Link      => Loc.Format("PatchManager_LinkField", conflict.LinkToNodeId ?? 0),
        PatchConflictKind.Text      => Loc.Format("PatchManager_TextField", conflict.Language ?? string.Empty),
        _                           => SettingLabel(conflict.FieldName ?? string.Empty),
    };

    // The names DiffEngine and ConflictDetector give the settings, plus the two texts that patches
    // from before schema 2 still carry as settings. Written out so each key can be found by searching.
    private static string SettingLabel(string field) => field switch
    {
        "DefaultText"     => Loc.Get("PatchManager_Field_DefaultText"),
        "FemaleText"      => Loc.Get("PatchManager_Field_FemaleText"),
        "IsPlayerChoice"  => Loc.Get("PatchManager_Field_IsPlayerChoice"),
        "SpeakerCategory" => Loc.Get("PatchManager_Field_SpeakerCategory"),
        "SpeakerGuid"     => Loc.Get("PatchManager_Field_SpeakerGuid"),
        "ListenerGuid"    => Loc.Get("PatchManager_Field_ListenerGuid"),
        "DisplayType"     => Loc.Get("PatchManager_Field_DisplayType"),
        "Persistence"     => Loc.Get("PatchManager_Field_Persistence"),
        "ActorDirection"  => Loc.Get("PatchManager_Field_ActorDirection"),
        "Comments"        => Loc.Get("PatchManager_Field_Comments"),
        "ExternalVO"      => Loc.Get("PatchManager_Field_ExternalVO"),
        "HasVO"           => Loc.Get("PatchManager_Field_HasVO"),
        "HideSpeaker"     => Loc.Get("PatchManager_Field_HideSpeaker"),
        "Conditions"      => Loc.Get("PatchManager_Field_Conditions"),
        "Scripts"         => Loc.Get("PatchManager_Field_Scripts"),
        "LinkOrder"       => Loc.Get("PatchManager_Field_LinkOrder"),
        _                 => Loc.Format("PatchManager_Field_Other", field),
    };

    /// The whole row as one sentence: word order differs between languages, so the
    /// line has to be a single resource rather than bindings glued together.
    public string Description =>
        Loc.Format("PatchManager_ConflictRow", ConversationName, NodeId, FieldLabel);
}
