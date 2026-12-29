---
title: "ConflictDetector pairs each earlier mod with the last one, because PatchMerger is last-wins"
author: Mikkel
date: 2026-12-29
branch: fix/overlap-list-for-players
cost: { minutes: 29, tokens: 424130 }
id: l-cbac9782
scope: repo
status: active
touches:
  - DialogEditor.Avalonia.Shared/PatchManagerView.axaml
  - DialogEditor.Avalonia.Shared/ThemeOnboardingWindow.axaml
  - DialogEditor.Avalonia/Controls/GuidedTourBar.axaml
  - DialogEditor.Avalonia/Resources/Strings.axaml
  - DialogEditor.Avalonia/Views/AboutWindow.axaml
  - DialogEditor.Avalonia/Views/BatchVoImportDialog.axaml
  - DialogEditor.Avalonia/Views/BranchesWindow.axaml
  - DialogEditor.Avalonia/Views/ChangelogWindow.axaml
  - DialogEditor.Avalonia/Views/ConditionSearchView.axaml
  - DialogEditor.Avalonia/Views/ConversationView.axaml
---

## Decided
- `DialogEditor.Patch/ConflictDetector.cs` (`LosersToLast`) reports every earlier project against the last one that touches the same thing. That pair is the only one that says who wins. The Patch Manager's groups (`PatchOverlapGroupViewModel`) and dialog-patcher's warnings both rely on it.
- A removal is a group of its own: `PatchMerger` keeps every deletion, so load order decides nothing there and "move it lower" is wrong advice.
- Player-facing names for settings live in `PatchConflictRowViewModel.SettingLabel`. `PatchOverlapGroupTests.EveryFieldAModCanChange_HasAPlainName` fails when `DiffEngine` gains a field without one.

## Tried and ruled out
- Comparing the first two projects (`indices[0]`, `indices[1]`), as before GitHub issue 390: with three mods on one line it named the middle one as the winner and left the last one unmarked.

## Watch out
- Three mods on one line are two conflicts in one place, so count places without the patch indices.
- The standalone patcher reads `PatcherFontScale`, not `FontScale`, so a live check at 200% must set that one. A `.patchlist` on its command line loads mods without a file picker.
