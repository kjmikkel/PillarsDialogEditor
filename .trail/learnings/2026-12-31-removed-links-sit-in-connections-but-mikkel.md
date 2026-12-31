---
title: Removed links sit in Connections but only LiveConnections counts; headless rendering gives Compare Versions captures without the desktop
author: Mikkel
date: 2026-12-31
branch: claude/wonderful-davinci-d2c825
cost: { minutes: 11, tokens: 257137 }
id: l-d6ac8045
scope: repo
status: active
---

## Decided
- GitHub issue 414. `DiffViewModel.AddRemovedLinks` puts the old links of removed nodes in `ConversationViewModel.Connections` with `IsRemoved`, so highlighting, L / Shift+L and arrow keys work on them. Link order, shadowing and `BuildSnapshot` read the private `LiveConnections` instead; any new code about order or saved data must too.
- They are inserted first, because links are painted in collection order and links into one node share an arrowhead. `TryFocusLink` still steps through the live ones first.
- The sign is the removed card's "−" badge plus dots (`1,3`); both dash patterns already mean ShowAlways and ShowNever.
- Applied preview draws none: it shows the result, where removed nodes have no card.

## Tried and ruled out
- Adding removed links after the live ones: a live link's arrowhead turned red. All tests passed; only the rendered picture showed it.

## Watch out
- `CompareVersionsColourKey_UsesTheDiffFills` counts every `Border` in `DiffHelpWindow.axaml`, so the badge there is a `Panel`.
- A link between two cards in one column has its midpoint behind a card, so its badge is mostly hidden and the dots carry the meaning.
- `DialogEditor.Tests` uses real Skia: a throwaway `[AvaloniaTheory]` that shows `DiffWindow` with `StubProvider`, applies `ThemeApplier` and calls `CaptureRenderedFrame()` gives captures in every theme, with invented text and no desktop. Run the same file in a worktree of the base commit for the "before".
- The suite can be split over parallel `dotnet test --no-build` processes by namespace (settings, log and layout paths are per process): about 35 s instead of two minutes.
