---
title: "GUI tests need Mode in settings, and a window is modal only when its owner's HWND is disabled"
author: Mikkel
date: 2026-12-31
branch: fix/82-canvas-by-eye-findings
cost: { minutes: 8, tokens: 78286 }
id: l-6db8e162
scope: repo
status: active
---

## Decided
- `EditorSession.Launch` (tools/DialogEditor.UiaMcp) saves Mode=1 through `SettingsGuard.SetEditingMode`. With no saved mode the app stops at the first-run chooser, and 15 of 16 GUI tests failed with "MainMenu was not found".
- `WindowInventory` treats a window as modal when Win32 `IsWindowEnabled` is false for its owner. ShowDialog disables the owner; Show(owner) does not.

## Tried and ruled out
- Ownership as the modal signal: GitHub issue 389 opened About and other tool windows with Show(this), so each counted as modal and blocked the main window.
- UIA `WindowPattern.IsModal` and the owner's UIA `IsEnabled`: Avalonia reports neither.

## Watch out
- GUI tests are not run in CI, so changes to startup or window ownership break them silently. Run `Category=Gui` after such a change.
- GitHub issues 411 and 412: Compare Versions lists a deleted base-game node as Added without drawing it, and stacks removed nodes at the origin. A test project with leftover translations for a removed node counts it as Modified, which hides both.
