---
title: "Panes keep their width at 200% text: rows split with FillRowPanel/LabelFieldPanel, and clipping tests must check what clips the text"
author: Mikkel
date: 2026-12-29
branch: fix/large-text-cutoffs
cost: { minutes: 9, tokens: 158897 }
id: l-1188c7ee
scope: repo
status: active
touches:
  - docs/ui-ux/inventory.md
  - docs/ui-ux/reports/2026-12-29-whole-app.md
  - docs/ui-ux/reports/2026-12-29-whole-app/shots/dark-100-edit-d-autosave.png
  - docs/ui-ux/reports/2026-12-29-whole-app/shots/dark-100-edit-d-confirm.png
  - docs/ui-ux/reports/2026-12-29-whole-app/shots/dark-100-edit-d-unsaved.png
  - docs/ui-ux/reports/2026-12-29-whole-app/shots/dark-100-edit-faded.png
  - docs/ui-ux/reports/2026-12-29-whole-app/shots/dark-100-edit-gamestate-set.png
  - docs/ui-ux/reports/2026-12-29-whole-app/shots/dark-100-edit-onboarding.png
  - docs/ui-ux/reports/2026-12-29-whole-app/shots/dark-200-edit-details.png
  - docs/ui-ux/reports/2026-12-29-whole-app/shots/dark-200-edit-main.png
---

## Decided
GitHub issue 384. The dock's panes are a share of the window, so doubling the text size gives rows no more room. `DialogEditor.Avalonia/Controls/FillRowPanel.cs` (canvas toolbar, a link's Display and weight) and `LabelFieldPanel.cs` (Game State rows) split a row when a child would get less than a `ColumnWidth.*` token, which grows with the text. LabelFieldPanel decides on width alone, never on the text, so all rows of a list switch together.
Dock's ToolChromeControl lays its title out before the buttons, so a long title pushed Close out of the pane. `App.axaml` caps the title's MaxWidth through `PaneTitleWidthConverter`, whose constants come from Dock Fluent 11.3.12.1's template. Check them on a Dock upgrade.

## Tried and ruled out
- Comparing a TextBlock's text with its own Bounds: it passed while the text was cut, because a ComboBox or TextBox clips an ancestor. Use `NoClippedTextTests.Clipped`, which walks the ancestors.
- `$parent[dock:ToolChromeControl]` in a MultiBinding inside an `App.axaml` style: "Unable to resolve type" at run time, not at build. `RelativeSource TemplatedParent` works.

## Watch out
- `WindowSizing` grows a test window with the font scale, which hides this kind of bug. `LargeTextPaneTests` puts the content in a Border of fixed size.
- The Conversations filter shows "Filter…" but keeps the UIA name "Filter conversations…", which the GUI tools look up.
