---
title: Canvas cards need CardTextBlock for the ellipsis; badge clipping comes from the ItemContainer
author: Mikkel
date: 2026-12-31
branch: fix/82-canvas-by-eye-findings
cost: { minutes: 39, tokens: 202320 }
id: l-f9bf049e
scope: repo
status: active
touches:
  - tools/ui-automation/Capture-Windows.ps1
---

## Decided
- GitHub issue 82. Card text uses `DialogEditor.Avalonia/Controls/CardTextBlock.cs`. Avalonia 11.3 draws the "…" for `MaxLines` only when the last visible line is itself too wide, so text that wrapped short of the edge just stopped.
- `ConversationView.MinOpeningZoom` equals `CardDetail.CompactBelowZoom` (0.75), chosen by the maintainer: a conversation always opens with full cards, even if a large one then opens on its root instead of showing everything.
- The canvas's ItemContainerTheme sets `ClipToBounds=False`; the container clipped the corner badges.
- `ConversationView` frames an already loaded conversation when its DataContext changes, compared by conversation name (GitHub issue 409).

## Tried and ruled out
- A custom `TextTrimming`: Avalonia never consults it when the cut falls on a paragraph break.
- Framing on every new view model: the applied preview in Compare Versions rebuilds the canvas on each tick, so the view would jump.

## Watch out
- Asserting `TextTrimming`/`MaxLines` proves nothing about the drawn "…"; assert `TextLines[^1].HasCollapsed`.
- `tools/ui-automation/Capture-Windows.ps1` compares two versions with no changed nodes, so its Compare Versions shots never show a diff badge.
