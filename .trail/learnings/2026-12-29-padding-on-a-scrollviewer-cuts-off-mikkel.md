---
title: Padding on a ScrollViewer cuts off its last rows; put the inset on the content
author: Mikkel
date: 2026-12-29
branch: claude/wizardly-mcclintock-5c49f6
cost: { minutes: 7, tokens: 12838 }
id: l-608947c6
scope: repo
status: active
touches:
  - DialogEditor.Avalonia.Shared/PatchManagerView.axaml
---

## Decided
- In `DialogEditor.Avalonia.Shared/PatchManagerView.axaml` the overlap list's inset is a `Margin` on the content, not `Padding` on `ConflictScroller`. Avalonia's `ScrollViewer` leaves its own `Padding` out of the height it asks for and out of the distance it scrolls. A short list lost its last row with no scroll bar, and a long one could not be scrolled to its end.
## Watch out
- Tests with only a long list miss this: its height is capped anyway. `PatchManagerConflictLayoutTests` checks where the last row lands, for 1, 4 and 30 overlaps.
- Comparing `Extent` with `Viewport` does not show it, because both leave the padding out. Compare the row's position with the box's instead.
