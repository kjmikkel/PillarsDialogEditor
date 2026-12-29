---
title: Nodify node containers swallow right-clicks; CanvasNodeContainer raises ContextRequested on the card
author: Mikkel
date: 2026-12-29
branch: fix/node-right-click-menu
cost: { minutes: 47, tokens: 418097 }
id: l-4dd6be44
scope: repo
status: active
touches:
  - DialogEditor.Avalonia.Shared/Resources/Palette.Colourblind.axaml
  - DialogEditor.Avalonia.Shared/Resources/Palette.Dark.axaml
  - DialogEditor.Avalonia.Shared/Resources/Palette.HighContrast.axaml
  - DialogEditor.Avalonia.Shared/Resources/Palette.Light.axaml
  - DialogEditor.Avalonia.Shared/Resources/Tokens.axaml
  - DialogEditor.Avalonia/Resources/Strings.axaml
  - DialogEditor.Avalonia/Views/ConversationView.axaml
  - DialogEditor.Avalonia/Views/LegendWindow.axaml
  - DialogEditor.Tests/Theming/PaletteContrastTests.cs
  - DialogEditor.Tests/Theming/palette-golden.approved.txt
---

## Decided
- Right-clicking a node never opened its menu (GitHub issue 395). Nodify 6.6.0's `ItemContainer` captures the pointer on press, so the release goes to the container and not to the `nodify:Node` card that holds the ContextMenu, and its `OnPointerReleased` skips Avalonia's base method. `DialogEditor.Avalonia/Controls/CanvasNodeContainer.cs` now raises `ContextRequested` on the card itself.
- Keyboard menus are placed relative to the editor, not the node or link (GitHub issue 366, `OpenAt` in `DialogEditor.Avalonia/Views/ConversationView.axaml.cs`).

## Tried and ruled out
- Suspecting the issue 366 change: the same real right-click test failed on the code before it.
- Placing a link's menu relative to the link: Avalonia clips `PlacementRect` to the target's bounds, and a link draws outside its own.

## Watch out
- Don't mark the right-button release as handled in the container: the editor needs it to stop panning.
- Any Nodify control that overrides a pointer method may skip Avalonia's base. Test with `window.MouseDown/MouseUp`, never by opening the menu from code.
