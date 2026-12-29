---
title: A dialog opened from a menu gets no keys unless something in it takes focus
author: Mikkel
date: 2026-12-29
branch: fix/dialog-button-kinds
cost: { minutes: 31, tokens: 312833 }
id: l-4d4a2acd
scope: repo
status: active
touches:
  - DialogEditor.Avalonia/Resources/Strings.axaml
  - DialogEditor.Avalonia/Views/NodeDetailView.axaml
  - DialogEditor.Tests/Views/NodeDetailViewReadingModeTests.cs
  - DialogEditor.ViewModels/ViewModels/NodeDetailViewModel.cs
---

## Decided
`DialogEditor.Avalonia.Shared/WindowKeys.cs` gives every newly opened window the keyboard focus if nothing inside it took it (GitHub issue 388). Registered once per app next to `WindowSizing.Register()`. The window takes focus, not its default button, so Tab still starts at the first control and Space presses nothing.

## Watch out
A menu item runs its command before the menu closes. When the menu's popup closes and nothing is focused, Avalonia focuses the menu's owner in the window behind, and a keyboard event goes to the focused element, not to the active window. `IsDefault` and `IsCancel` then look right in the markup but Enter and Esc do nothing. The same dialog opened by a shortcut (Ctrl+W) works, so check both routes.
Tests that call `ShowDialog` from code never show it: `DialogEditor.Tests/Views/DialogFromMenuTests.cs` clicks a real menu.

## Tried and ruled out
A tooltip swallowing Esc: it failed with the pointer elsewhere too.
Leaving the window `Focusable`: it becomes a Tab stop, and a click on its empty area takes focus out of a text box.
