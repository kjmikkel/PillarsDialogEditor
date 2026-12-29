---
title: "Headless tests of the standalone patcher's MainWindow lack its own strings, so its settings bar lays out too short"
author: Mikkel
date: 2026-12-29
branch: claude/wizardly-mcclintock-5c49f6
cost: { minutes: 9, tokens: 444842 }
id: l-40a91e8d
scope: repo
status: active
touches:
  - DialogEditor.Avalonia.Shared/ListWithSummaryPanel.cs
  - DialogEditor.Avalonia.Shared/PatchManagerView.axaml
  - DialogEditor.Avalonia.Shared/PatchManagerView.axaml.cs
  - DialogEditor.Avalonia.Shared/Resources/SharedStrings.axaml
  - DialogEditor.Tests/Views/PatchManagerConflictLayoutTests.cs
  - DialogEditor.PatchManager/Resources/Strings.axaml
---

## Decided
The Patch Manager's mod list and conflict summary share height through `DialogEditor.Avalonia.Shared/ListWithSummaryPanel.cs`, and the footer sits in its own Auto row outside them (`PatchManagerView.axaml`, PR 382). The summary's heading scrolls with its rows, and `PatchManagerView.axaml.cs` scrolls back to it on a new status, because while mods overlap it is the only place the status shows.

## Tried and ruled out
- Capping the conflict list alone. At 200% text in 640x580 the footer overflowed without it: the hint in the `*` column beside the buttons was left 15 px and wrapped to 1756 px tall.
- Plain Grid rows for the two lists. An Auto row is measured with unlimited height, so it never scrolls; a star row leaves a gap under a one-line summary.
- By measurement, a fixed heading above the rows: at 200% it is two lines and would leave about 12 px for the rows when no game folder is chosen.

## Watch out
- `DialogEditor.Tests` runs the editor's App, which does not load `DialogEditor.PatchManager/Resources/Strings.axaml`. The patcher's settings bar then has blank labels and measures 16 px, so layout tests pass with room the real app lacks. Merge that dictionary into the window's Resources, as `PatchManagerConflictLayoutTests` does.
- Avalonia 11.3's `ScrollViewer` is not focusable by default and handles only Page Up and Page Down. Arrows, Home and End need a handler.
- To hold a window at its design size at 200% in a test, set `WindowSizingMode.ClampOnly`; another test may have registered `WindowSizing`, which would scale it.
