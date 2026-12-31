---
title: "Screenshots for publishing need a backdrop: the editor window's border and corners show the desktop behind it"
author: Mikkel
date: 2026-12-31
branch: docs/70-readme-screenshot
cost: { minutes: 11, tokens: 129346 }
id: l-8b80fafc
scope: repo
status: active
touches:
  - tools/ui-automation/Capture-Readme.ps1
  - build-source.ps1
---

## Decided
- GitHub issue 70. `tools/ui-automation/Capture-Readme.ps1` puts a plain gray WinForms form behind the editor and trims one pixel from the DWM frame bounds, because the image is published.
- It keeps the zoom the app opens at. Clicking Fit drops below `CardDetail.CompactBelowZoom` and draws one-line cards, unreadable at README width.
- The canonical PoE2 fixture has no speakers bundle, so every card reads "Unknown speaker". The script writes an invented one into its temp copy of the game.

## Tried and ruled out
- `GetWindowRect` (`Save-WindowScreenshot`): includes the invisible resize border, so a strip of desktop frames the shot. DWM extended frame bounds alone still leave a translucent outer pixel with readable fragments of what is behind, plus the rounded corners.
- Sending {HOME} after clicking the Jump to root button: focus stays on the button, so no node is selected. Click the card, found by its UIA name ending "(node 0)".

## Watch out
- `build-source.ps1` ships the README through an explicit file list; an image added to the README must be added there too.
