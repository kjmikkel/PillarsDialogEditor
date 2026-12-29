---
title: "UI text rules: Cancel last, Title Case only for menus and window titles, British spelling"
author: Mikkel
date: 2026-12-29
branch: feat/ui-consistency
cost: { minutes: 14, tokens: 438037 }
id: l-2f8e6e3a
scope: repo
status: active
---

## Decided
- The maintainer settled these on 2026-12-29 after a UI pass found each done both ways.
- Dialog buttons: the action first, the way out (Cancel, Keep, Stay here, Decide later) last. Order is separate from the safe default: ForceDeleteDialog and RecentProjectMissingDialog still give Enter and Esc to the way out. Guard: `DialogButtonOrderTests`.
- Title Case for menu items, window and file-picker titles and dock tabs; sentence case for buttons, checkboxes, field labels and messages. Guard: `LabelCasingTests`, which decides by where a key is used. A string used as both a menu item and a button needs two keys (`Button_OpenFolder` and `Welcome_OpenFolder`).
- British spelling in every string. "Dialog" stays for the product, its files and dialog windows; what characters say is "dialogue". Resource keys keep their old spelling. Guard: `BritishSpellingTests`.
- Reading mode hides GUIDs, translator notes, actor direction and persistence, and the group summaries must not count or name them. Developer comments stay.
- Game State values keep marking the project unsaved. "Clear all" is undone by its own button.
## Tried and ruled out
- Putting Clear all on the canvas undo stack (Ctrl+Z): that stack is emptied when a conversation opens and is off in Reading mode, while the Game State panel works in both.
- Choosing the "Speaker" / "Speaker GUID" label in `NodeDetailViewModel`: view-model text does not follow a change of the app's language, so the label is two TextBlocks in `NodeDetailView.axaml`.
## Watch out
- `scripts.json` holds the games' own wording ("Behaviors"), which is not ours to respell.
- Titles passed from code are invisible to a markup scan; add new ones to `TitlesSetInCode` in `LabelCasingTests`.
- "Player" and "Narrator" are built in, so a speaker name can be known while `SpeakerNameService.HasNames` is false (the canonical fixtures supply no names). A test that registers a speaker never sees that state; it left an empty "Speaker" row in Reading mode until the app was run.
