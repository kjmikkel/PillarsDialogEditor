using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DialogEditor.Core.GameData;
using DialogEditor.Core.Logging;
using DialogEditor.Patch;
using DialogEditor.Patch.Install;
using DialogEditor.Patch.Packaging;
using DialogEditor.Patch.Schema;
using DialogEditor.ViewModels.Resources;
using DialogEditor.ViewModels.Services;

namespace DialogEditor.ViewModels;

/// Which app the shared Patch Manager runs in. It decides who the player is told to update
/// when a mod is too new (GitHub issue 79): inside the editor that's the editor; in the
/// standalone Patch Manager it's the Pillars Dialog Patcher, which versions separately (#77).
public enum PatchManagerHost { Editor, Standalone }

public partial class PatchManagerViewModel : ObservableObject
{
    private readonly IFolderPicker _folderPicker;
    private readonly IFilePicker   _filePicker;
    private string?                _patchlistPath;   // path of the last loaded/saved .patchlist

    public ObservableCollection<PatchEntryViewModel> Entries { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private string _gameFolder = string.Empty;

    [ObservableProperty] private string _statusText   = string.Empty;
    [ObservableProperty] private bool   _hasConflicts;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveAllModsCommand))]
    private bool _isApplying;

    /// True when the patcher has a backup in the chosen game folder, i.e. "Remove all mods"
    /// has something to undo.
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveAllModsCommand))]
    private bool _hasInstalledMods;

    [ObservableProperty] private string _backupStatusText = string.Empty;

    public PatchManagerHost Host { get; init; } = PatchManagerHost.Editor;

    /// True while the status is a standalone "needs a newer patcher" refusal: shows the
    /// "Get the latest patcher" link. Any later status hides it (OnStatusTextChanged).
    [ObservableProperty] private bool _showGetLatestPatcher;

    /// Link-opening seam, as on AboutViewModel.
    public Func<string, bool> UrlOpener { get; set; } = ExternalLauncher.Open;

    /// Set by the host view: shows the files changed outside the patcher and returns true
    /// when the user chooses to treat them as the new originals.
    public Func<IReadOnlyList<string>, Task<bool>>? ConfirmAcceptExternalChanges { get; set; }

    /// Set by the host view: returns true when the user confirms "Remove all mods".
    public Func<Task<bool>>? ConfirmRemoveAllMods { get; set; }

    /// Set by the host view: shows a one-button message (title, message). Used by the
    /// "After a game update…" link (issue 147).
    public Func<string, string, Task>? ShowGameUpdateHelp { get; set; }

    public bool HasEntries => Entries.Count > 0;

    /// Every overlap between the loaded mods. The indices count loaded entries only.
    public IReadOnlyList<PatchConflict> Conflicts { get; private set; } = [];

    /// The overlaps as the summary shows them, one group per pair of mods (GitHub issue 390).
    /// Observable: the view binds to it, and a plain setter left the list empty on screen (issue #80).
    [ObservableProperty]
    private IReadOnlyList<PatchOverlapGroupViewModel> _overlapGroups = [];

    public PatchManagerViewModel(IFolderPicker folderPicker, IFilePicker filePicker)
    {
        _folderPicker = folderPicker;
        _filePicker   = filePicker;
        PrivacyMode.WeakSubscribe(this, vm =>
        {
            vm.OnPropertyChanged(nameof(IsPrivacyMode));
            vm.OnPropertyChanged(nameof(GameFolderDisplay));
        });
        Entries.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasEntries));
            NotifyApplyHint();
            ApplyCommand.NotifyCanExecuteChanged();
            Analyse();
        };
    }

    // ── Add / Remove / Reorder ────────────────────────────────────────────

    [RelayCommand]
    private async Task AddEntries()
    {
        var paths = await _filePicker.PickOpenFilesAsync(
            Loc.Get("PatchManager_AddProjects_PickerTitle"),
            [".dialogpack", ".dialogproject"],
            Loc.Get("FileType_DialogProjectOrPack"));

        foreach (var path in paths)
        {
            if (Entries.Any(e => string.Equals(e.FullPath, path, StringComparison.OrdinalIgnoreCase)))
                continue;

            try
            {
                Entries.Add(LoadEntry(path));
            }
            catch (UnsupportedSchemaVersionException ex)
            {
                AppLog.Warn($"PatchManager: refused '{path}': {ex.Message}");
                RefuseNewer(ex, Path.GetFileName(path));
            }
        }
    }

    /// Loads a .dialogproject or a .dialogpack into an entry. Shared by AddEntries and
    /// LoadFromFile: a saved .patchlist records the pack path itself, so a reload must
    /// extract the pack again — JSON-parsing the zip fails and the vo/ folder is lost.
    /// A load failure yields an error entry rather than throwing, so one bad file
    /// doesn't abort the rest of the list — except a newer file format, which is rethrown
    /// (see the catch below).
    private static PatchEntryViewModel LoadEntry(string path)
    {
        string? tempDir = null;
        try
        {
            string projectFilePath = path;
            string? voFolder = null;

            if (DialogPackHelper.IsDialogPack(path))
            {
                // TempDir is kept alive until apply (vo/ is needed) or removal.
                var extracted   = DialogPackHelper.Extract(path);
                projectFilePath = extracted.ProjectFilePath;
                voFolder        = extracted.VoFolderPath;
                tempDir         = extracted.TempDir;
            }

            var project = DialogProjectSerializer.LoadFromFile(projectFilePath);
            return new PatchEntryViewModel(path, project, voFolder, tempDir);
        }
        catch (OperationCanceledException) { throw; }
        catch (UnsupportedSchemaVersionException)
        {
            // Not an error entry: Apply skips unloaded entries, which would half-apply the
            // stack without this mod (GitHub issue 62). The callers refuse it instead.
            DeleteTempDir(tempDir);
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Error($"Failed to load '{path}'", ex);
            // An error entry owns no temp dir, so nothing would ever delete it.
            DeleteTempDir(tempDir);
            // GitHub issue 249: a corrupt download reads as "damaged, download again", not parser text.
            return new PatchEntryViewModel(path, ModFileErrors.IsDamaged(ex) ? Loc.Get("PatchManager_DamagedMod") : ex.Message);
        }
    }

    private static void DeleteTempDir(string? tempDir)
    {
        if (tempDir is null) return;
        try { Directory.Delete(tempDir, recursive: true); }
        catch (Exception cleanupEx) { AppLog.Warn($"PatchManager: failed to delete temp dir '{tempDir}': {cleanupEx.Message}"); }
    }

    [RelayCommand]
    private void RemoveEntry(PatchEntryViewModel? entry)
    {
        if (entry is null) return;
        Entries.Remove(entry);
        if (entry.TempDir is not null)
        {
            try { Directory.Delete(entry.TempDir, recursive: true); }
            catch (Exception ex) { AppLog.Warn($"PatchManager: failed to delete temp dir '{entry.TempDir}': {ex.Message}"); }
        }
    }

    [RelayCommand]
    private void MoveUp(PatchEntryViewModel? entry)
    {
        if (entry is null) return;
        var i = Entries.IndexOf(entry);
        if (i > 0) Entries.Move(i, i - 1);
    }

    [RelayCommand]
    private void MoveDown(PatchEntryViewModel? entry)
    {
        if (entry is null) return;
        var i = Entries.IndexOf(entry);
        if (i >= 0 && i < Entries.Count - 1) Entries.Move(i, i + 1);
    }

    // ── Game folder ───────────────────────────────────────────────────────

    [RelayCommand]
    private async Task BrowseGameFolder()
    {
        var path = await _folderPicker.PickFolderAsync(Loc.Get("Dialog_SelectFolder"));
        if (path is not null) GameFolder = path;
    }

    // ── Conflict detection ────────────────────────────────────────────────

    private void Analyse()
    {
        // Conflict indices refer to THIS list (loaded entries only), not to Entries: an
        // entry that failed to load has no patches to compare. Map them back through it,
        // or a broken entry above a clashing pair shifts the badges onto the wrong rows.
        var loaded = Entries.Where(e => e.IsLoaded).ToList();
        var projects = loaded
            .Select(e => (e.ProjectName, e.Project!.Patches as IReadOnlyDictionary<string, ConversationPatch>))
            .ToList();

        Conflicts     = ConflictDetector.Detect(projects);
        OverlapGroups = PatchOverlapGroupViewModel.From(Conflicts, [.. loaded.Select(e => e.ProjectName)]);
        HasConflicts  = Conflicts.Count > 0;

        foreach (var entry in Entries)
            entry.Overlap = OverlapOf(loaded.IndexOf(entry));

        // Three mods on one line are two overlaps in one place. Moving a mod can't bring back a line
        // another one removes, so with nothing but removals the advice to move one is left out.
        var places = Conflicts.DistinctBy(c => c with { FirstPatchIndex = 0, SecondPatchIndex = 0 }).Count();
        StatusText = HasConflicts
            ? Conflicts.All(c => c.IsDeletion)
                ? Loc.FormatCount("PatchManager_RemovalsFound", places)
                : Loc.FormatCount("PatchManager_ConflictsFound", places)
            : Entries.Count > 0 ? Loc.Get("PatchManager_NoConflicts") : string.Empty;
    }

    /// For a removal the first index is the mod that removes the line, the second the one that changes it.
    private PatchEntryOverlap OverlapOf(int loadedIndex)
    {
        var mine = Conflicts.Where(c => c.FirstPatchIndex == loadedIndex || c.SecondPatchIndex == loadedIndex).ToList();
        return mine.Count == 0                                     ? PatchEntryOverlap.None
             : mine.Any(c => !c.IsDeletion)                        ? PatchEntryOverlap.OrderDecides
             : mine.Any(c => c.SecondPatchIndex == loadedIndex)    ? PatchEntryOverlap.ChangesRemoved
                                                                   : PatchEntryOverlap.Removes;
    }

    // ── Save / Load load order ────────────────────────────────────────────

    [RelayCommand]
    private async Task SaveLoadOrder()
    {
        var path = await _filePicker.PickSaveFileAsync(
            Loc.Get("PatchManager_SaveLoadOrder_PickerTitle"),
            "my_loadorder",
            ".patchlist",
            Loc.Get("FileType_PatchList"));
        if (path is null) return;

        _patchlistPath = path;
        var list = BuildPatchList(path);
        try
        {
            PatchListSerializer.SaveToFile(path, list);
            AppLog.Info($"Saved load order: {path}");
        }
        catch (Exception ex)
        {
            AppLog.Error("Failed to save load order", ex);
            StatusText = Loc.Format("PatchManager_SaveLoadOrderError", ex.Message);
        }
    }

    [RelayCommand]
    private async Task LoadLoadOrder()
    {
        var path = await _filePicker.PickOpenFileAsync(
            Loc.Get("PatchManager_LoadLoadOrder_PickerTitle"),
            ".patchlist",
            Loc.Get("FileType_PatchList"));
        if (path is null) return;
        LoadFromFile(path);
    }

    public void LoadFromFile(string path)
    {
        // Entries are loaded into a local list and only committed once all of them have
        // loaded, so a refused load order leaves the current one untouched.
        var loaded = new List<PatchEntryViewModel>();
        string? current = null;
        try
        {
            var list = PatchListSerializer.LoadFromFile(path);
            foreach (var entry in list.Entries)
            {
                current = PatchListSerializer.ResolvePath(path, entry);
                loaded.Add(LoadEntry(current));
            }

            _patchlistPath = path;
            GameFolder     = list.GameFolder;
            Entries.Clear();
            foreach (var e in loaded) Entries.Add(e);
        }
        catch (UnsupportedSchemaVersionException ex)
        {
            // One newer mod refuses the whole load order, so the rest is never applied
            // without it (GitHub issues 62, 79). current is null when the .patchlist itself is newer.
            foreach (var e in loaded) DeleteTempDir(e.TempDir);
            var offender = Path.GetFileName(current ?? path);
            AppLog.Warn($"PatchManager: refused load order '{path}' ({offender}): {ex.Message}");
            RefuseNewer(ex, offender);
        }
        catch (Exception ex)
        {
            foreach (var e in loaded) DeleteTempDir(e.TempDir);
            AppLog.Error($"Failed to load load order '{path}'", ex);
            StatusText = Loc.Format("PatchManager_LoadError", PathDisplay.ForDisplay(path),
                                    ModFileErrors.IsDamaged(ex) ? Loc.Get("PatchManager_DamagedLoadOrder") : ex.Message);
        }
    }

    private PatchList BuildPatchList(string patchlistPath)
    {
        var entries = Entries
            .Select(e => PatchListSerializer.BuildEntry(patchlistPath, e.FullPath))
            .ToList();
        return new PatchList(PatchList.CurrentSchemaVersion, GameFolder, entries);
    }

    // ── Apply ─────────────────────────────────────────────────────────────
    // Apply = restore the originals, then apply the whole list (PatchInstaller, issue #76), so
    // applying again after reordering or removing entries replaces the previous mods.

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task Apply()
    {
        var provider = GameDataProviderFactory.Detect(GameFolder);
        if (provider is null)
        {
            StatusText = Loc.Get("Status_FolderNotRecognized");
            return;
        }

        IsApplying = true;
        StatusText = Loc.Get("PatchManager_Applying");
        ApplyCommand.NotifyCanExecuteChanged();

        var entries = Entries.Where(e => e.IsLoaded)
                             .Select(e => new InstallEntry(e.Project!, e.VoFolder))
                             .ToList();
        // Entries that failed to load can't be installed; the status says so (GitHub issue 241).
        var notLoaded = Entries.Where(e => !e.IsLoaded).Select(e => e.DisplayPath).ToList();
        var gameFolder = GameFolder;
        try
        {
            var result = await Task.Run(() =>
                PatchInstaller.Install(provider, gameFolder, entries, new InstallOptions()));

            if (result is InstallResult.ExternalChanges ext)
            {
                var accept = ConfirmAcceptExternalChanges is not null
                          && await ConfirmAcceptExternalChanges(ext.Paths);
                if (!accept)
                {
                    AppLog.Warn($"Apply cancelled: {ext.Paths.Count} file(s) changed outside the patcher");
                    StatusText = Loc.Get("PatchManager_ApplyCancelledExternal");
                    return;
                }
                result = await Task.Run(() => PatchInstaller.Install(provider, gameFolder, entries,
                                                                     new InstallOptions(AcceptCurrentFiles: true)));
            }

            var applied = (InstallResult.Applied)result;
            foreach (var m in applied.MissingConversations)
                AppLog.Warn($"Conversation not found for patch: {m}");
            foreach (var p in applied.RestoreSkipped)
                AppLog.Warn($"Left as is (changed outside the patcher): {p}");
            foreach (var p in notLoaded)
                AppLog.Warn($"Not installed (could not be loaded): {p}");
            AppLog.Info($"Applied {applied.ConversationsPatched} conversation(s) from {entries.Count} project(s)");
            StatusText = ApplyStatus(applied, entries.Count, notLoaded, gameFolder);
        }
        catch (PatcherBackupCorruptException ex)
        {
            AppLog.Error("Patch application refused: backup manifest unreadable", ex);
            StatusText = Loc.Format("PatchManager_BackupCorrupt", PathDisplay.ForDisplay(ex.ManifestPath));
        }
        catch (Exception ex)
        {
            AppLog.Error("Patch application failed", ex);
            StatusText = Loc.Format("PatchManager_ApplyError", ex.Message);
        }
        finally
        {
            IsApplying = false;
            ApplyCommand.NotifyCanExecuteChanged();
            RefreshBackupStatus();
        }
    }

    /// The status after a finished Apply: plain success, or "installed with warnings" followed by
    /// one sentence per kind of thing left out — the same warnings the CLI prints (GitHub issue
    /// 241). Each names the first item; the log has the full list.
    /// The headline counts mods, as the list does, not the conversations they patch (GitHub issue 267).
    private static string ApplyStatus(InstallResult.Applied applied, int modsInstalled, IReadOnlyList<string> notLoaded, string gameFolder)
    {
        var warnings = new List<string>();
        void Warn(string key, IReadOnlyList<string> items, bool isPath)
        {
            if (items.Count == 0) return;
            warnings.Add(Loc.FormatCount(key, items.Count, isPath ? PathDisplay.ForDisplay(items[0]) : items[0]));
        }
        Warn("PatchManager_EntriesSkipped",         notLoaded,                     isPath: false);
        Warn("PatchManager_MissingConversations",   applied.MissingConversations,   isPath: false);
        Warn("PatchManager_RestoreSkipped",         applied.RestoreSkipped,         isPath: true);
        // Damaged, left untouched (issue 119); logged by TranslationApplier.
        Warn("PatchManager_UnreadableStringTables", applied.UnreadableStringTables, isPath: true);

        var headline = Loc.FormatCount(warnings.Count > 0 ? "PatchManager_ApplyWithWarnings" : "PatchManager_ApplySuccess",
                                       modsInstalled, PathDisplay.ForDisplay(gameFolder));
        return string.Join(" ", [headline, .. warnings]);
    }

    /// Why Apply is disabled, as the next step to take (GitHub issue 248): the game folder
    /// comes first, then at least one mod. Empty once Apply can run (or while it is running).
    public string ApplyHint =>
        string.IsNullOrEmpty(GameFolder) ? Loc.Get("PatchManager_ApplyHint_NoGameFolder")
        : Entries.Count == 0             ? Loc.Get("PatchManager_ApplyHint_NoMods")
        : string.Empty;

    public bool HasApplyHint => ApplyHint.Length > 0;

    private void NotifyApplyHint()
    {
        OnPropertyChanged(nameof(ApplyHint));
        OnPropertyChanged(nameof(HasApplyHint));
    }

    private bool CanApply() => !string.IsNullOrEmpty(GameFolder)
                             && Entries.Count > 0
                             && !IsApplying;

    // ── Remove all mods ───────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(CanRemoveAllMods))]
    private async Task RemoveAllMods()
    {
        if (ConfirmRemoveAllMods is null || !await ConfirmRemoveAllMods()) return;

        IsApplying = true;
        ApplyCommand.NotifyCanExecuteChanged();
        var gameFolder = GameFolder;
        try
        {
            var r = await Task.Run(() => PatchInstaller.Restore(gameFolder));
            foreach (var p in r.Skipped)
                AppLog.Warn($"Remove all mods left a file as is (changed outside the patcher): {p}");
            AppLog.Info($"Removed all mods: {r.Restored} file(s) restored, {r.Skipped.Count} skipped");
            StatusText = r.Skipped.Count == 0
                ? Loc.FormatCount("PatchManager_RemoveAllDone", r.Restored)
                : Loc.Format("PatchManager_RemoveAllPartial", r.Restored, r.Skipped.Count);
        }
        catch (PatcherBackupCorruptException ex)
        {
            AppLog.Error("Remove all mods refused: backup manifest unreadable", ex);
            StatusText = Loc.Format("PatchManager_BackupCorrupt", PathDisplay.ForDisplay(ex.ManifestPath));
        }
        catch (Exception ex)
        {
            AppLog.Error("Remove all mods failed", ex);
            StatusText = Loc.Format("PatchManager_RemoveAllError", ex.Message);
        }
        finally
        {
            IsApplying = false;
            ApplyCommand.NotifyCanExecuteChanged();
            RefreshBackupStatus();
        }
    }

    private bool CanRemoveAllMods() => HasInstalledMods && !IsApplying;

    // ── Backup status ─────────────────────────────────────────────────────

    partial void OnGameFolderChanged(string value)
    {
        OnPropertyChanged(nameof(GameFolderDisplay));
        NotifyApplyHint();
        RefreshBackupStatus();
    }

    /// True while privacy mode hides paths (issue 270): the view then shows the read-only
    /// GameFolderDisplay box instead of the editable GameFolder one.
    public bool IsPrivacyMode => PrivacyMode.IsOn;

    /// GameFolder masked for display. Display-only — the stored GameFolder (and so the
    /// saved .patchlist and every install) always keeps the real path.
    public string GameFolderDisplay => PathDisplay.ForDisplay(GameFolder) ?? string.Empty;

    partial void OnStatusTextChanged(string value) => ShowGetLatestPatcher = false;

    // Sets the flag after StatusText, whose change handler clears it.
    private void RefuseNewer(UnsupportedSchemaVersionException ex, string fileName)
    {
        if (Host == PatchManagerHost.Standalone)
        {
            StatusText           = SchemaVersionMessages.TooNewForPatcher(ex, fileName);
            ShowGetLatestPatcher = true;
        }
        else
        {
            StatusText = SchemaVersionMessages.TooNew(ex, fileName);
        }
    }

    /// Issue 147: a game update can undo or invalidate installed mods, and the patcher can't
    /// re-base them itself. This only tells the player what to do (verify the game files,
    /// then apply again). It is a link the player opens, never a prompt or banner.
    [RelayCommand]
    private Task ShowGameUpdateHelpAsync() =>
        ShowGameUpdateHelp?.Invoke(Loc.Get("PatchManager_GameUpdateHelp_Title"),
                                   Loc.Get("PatchManager_GameUpdateHelp_Message"))
        ?? Task.CompletedTask;

    [RelayCommand]
    private void OpenPatcherReleases()
    {
        if (UrlOpener(SchemaFormats.PatcherReleasesUrl)) return;
        AppLog.Warn($"PatchManager: failed to open '{SchemaFormats.PatcherReleasesUrl}'.");
        StatusText = Loc.Get("PatchManager_OpenReleasesFailed");
    }

    /// Tells the player whether mods are installed in the chosen folder (and so whether
    /// "Remove all mods" has anything to undo).
    public void RefreshBackupStatus()
    {
        if (string.IsNullOrEmpty(GameFolder) || !Directory.Exists(GameFolder))
        {
            HasInstalledMods = false;
            BackupStatusText = string.Empty;
            return;
        }
        try
        {
            HasInstalledMods = PatchInstaller.HasInstalledMods(GameFolder);
            BackupStatusText = HasInstalledMods
                ? Loc.Get("PatchManager_ModsInstalled")
                : Loc.Get("PatchManager_NoModsInstalled");
        }
        catch (PatcherBackupCorruptException ex)
        {
            AppLog.Error("Patch Manager: backup manifest unreadable", ex);
            HasInstalledMods = false;
            BackupStatusText = Loc.Format("PatchManager_BackupCorrupt", PathDisplay.ForDisplay(ex.ManifestPath));
        }
    }
}
