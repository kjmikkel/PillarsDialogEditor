---
title: "Ticked boxes and radio buttons keep one colour in every state, not Windows blue at rest"
author: Mikkel
date: 2026-12-30
branch: fix/toggle-checked-contrast
cost: { minutes: 1, tokens: 0 }
id: l-d76319e1
scope: repo
status: active
touches:
  - DialogEditor.Avalonia.Shared/Resources/Tokens.axaml
---

## Decided
The maintainer asked for this on 2026-12-30 after seeing a tick go from Windows blue with a white mark to light blue with a black one on hover. `DialogEditor.Avalonia.Shared/Resources/Tokens.axaml` now sets fill, rim and mark for checked and part-checked CheckBox and RadioButton at rest, hovered and pressed. This replaces the hover-only colours of the earlier note on switched-on fills.

## Watch out
Fluent has separate keys for fill, stroke and glyph, each with a PointerOver and a Pressed variant. Leaving one out brings the Windows accent back in that state only: a pressed tick was 2.3:1 in the dark themes. `ControlStateContrastTests.SwitchedOnFill_StandsOutFromEverySurface` compares them all.
