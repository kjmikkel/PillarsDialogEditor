using CommunityToolkit.Mvvm.ComponentModel;
using DialogEditor.Patch;
using DialogEditor.ViewModels.Resources;

namespace DialogEditor.ViewModels;

/// How a mod's lines overlap with the other mods in the list, which decides what its row advises.
public enum PatchEntryOverlap
{
    None,
    /// At least one overlap goes to the mod lower in the list, so moving this one changes something.
    OrderDecides,
    /// Its only overlaps are lines it removes and another mod changes. PatchMerger keeps every
    /// removal, so moving either mod changes nothing.
    Removes,
    /// Its only overlaps are removed lines, and at least one of them is a change of its own that is lost.
    ChangesRemoved,
}

public partial class PatchEntryViewModel : ObservableObject
{
    public string         DisplayPath  { get; }
    public string         FullPath     { get; }
    public string         ProjectName  { get; }
    public int            PatchCount   { get; }
    public DialogProject? Project      { get; }
    public string?        LoadError    { get; }
    // Paths for .dialogpack entries: VoFolder is the extracted vo/ subdirectory;
    // TempDir is its parent temp directory and must be deleted when the entry is removed.
    public string?        VoFolder     { get; }
    public string?        TempDir      { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(HasStatus), nameof(HasConflict))]
    private PatchEntryOverlap _overlap;

    public bool HasConflict => Overlap != PatchEntryOverlap.None;

    /// What is wrong with this entry, as visible text in its row (GitHub issue 259): it used to
    /// be only a hover tooltip on a ⚠ glyph, out of reach of keyboard and screen-reader users.
    public string StatusText =>
        LoadError is not null ? Loc.Format("PatchManager_EntryLoadErrorDetail", LoadError)
        : Overlap switch
        {
            PatchEntryOverlap.OrderDecides   => Loc.Get("PatchManager_EntryConflictDetail"),
            PatchEntryOverlap.Removes        => Loc.Get("PatchManager_EntryRemovesDetail"),
            PatchEntryOverlap.ChangesRemoved => Loc.Get("PatchManager_EntryChangesRemovedDetail"),
            _                                => string.Empty,
        };

    public bool HasStatus => StatusText.Length > 0;

    public PatchEntryViewModel(string fullPath, DialogProject project,
        string? voFolder = null, string? tempDir = null)
    {
        FullPath    = fullPath;
        DisplayPath = Path.GetFileName(fullPath);
        Project     = project;
        ProjectName = project.Name;
        PatchCount  = project.Patches.Count;
        VoFolder    = voFolder;
        TempDir     = tempDir;
    }

    public PatchEntryViewModel(string fullPath, string errorMessage)
    {
        FullPath    = fullPath;
        DisplayPath = Path.GetFileName(fullPath);
        ProjectName = DisplayPath;
        LoadError   = errorMessage;
        PatchCount  = 0;
    }

    public bool IsLoaded => LoadError is null;
}
