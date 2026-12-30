---
title: "A switched-on fill can't be the selection navy: it needs 3:1 on every surface, so it is the light blue with on-signal ink"
author: Mikkel
date: 2026-12-29
branch: fix/toggle-checked-contrast
cost: { minutes: 163, tokens: 1447643 }
id: l-08c0089b
scope: repo
status: active
touches:
  - DialogEditor.Avalonia.Shared/Resources/ControlStates.axaml
  - DialogEditor.Avalonia.Shared/Resources/ListSelection.axaml
  - DialogEditor.Avalonia.Shared/Resources/Palette.Colourblind.axaml
  - DialogEditor.Avalonia.Shared/Resources/Palette.Dark.axaml
  - DialogEditor.Avalonia.Shared/Resources/Palette.HighContrast.axaml
  - DialogEditor.Avalonia.Shared/Resources/Palette.Light.axaml
  - DialogEditor.Avalonia.Shared/Resources/Tokens.axaml
  - DialogEditor.Avalonia.Shared/ThemeOnboardingWindow.axaml
  - DialogEditor.Avalonia/App.axaml
  - DialogEditor.Avalonia/Views/AnnotationView.axaml
---

## Decided
`DialogEditor.Avalonia.Shared/Resources/Tokens.axaml`: the switched-on ToggleButton fill, and the hovered ticked CheckBox and RadioButton fill, are `Palette.Sky.450` with `Palette.Ink.OnSignal` for text and marks (black on bright fills, white in Light). On a selected row in Compare Versions the chip also takes a `Brush.Selection.Foreground` rim (`DiffWindow.axaml`), because in Light the fill is close to the highlight.

## Tried and ruled out
- The selection navy `Palette.Azure.600`: white text passes, but the fill is only 1.5-2.5:1 against the dark surfaces, so "on" is hard to see, and it vanishes on a selected row.
- A middle blue with white text (about #1F74C4): under the High Contrast 7:1 text rule, and under 3:1 on the Subtle and Header surfaces.

## Watch out
A readable mark is not enough for a state: test the fill against its surroundings too (`ControlStateContrastTests.SwitchedOnFill_StandsOutFromEverySurface`). Changing a fill from dark to light means the Fluent glyph keys must change with it, or ticks and radio dots stay white.
