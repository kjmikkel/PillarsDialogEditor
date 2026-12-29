---
title: "Fluent repaints a focused TextBox and fades its placeholder, so colours set on the control don't hold"
author: Mikkel
date: 2026-12-29
branch: fix/text-contrast
cost: { minutes: 27, tokens: 839268 }
id: l-592758d5
scope: repo
status: active
touches:
  - DialogEditor.Avalonia.Shared/PatchManagerView.axaml
  - DialogEditor.Avalonia.Shared/Resources/SharedStrings.axaml
  - DialogEditor.Patch/ConflictDetector.cs
  - DialogEditor.Tests/Patch/PatchManagerTests.cs
  - DialogEditor.Tests/ViewModels/LowPriorityViewModelTests.cs
  - DialogEditor.Tests/ViewModels/PatchEntryStatusTextTests.cs
  - DialogEditor.Tests/ViewModels/PatchOverlapGroupTests.cs
  - DialogEditor.Tests/Views/PatchManagerConflictLayoutTests.cs
  - DialogEditor.ViewModels/ViewModels/PatchEntryViewModel.cs
  - DialogEditor.ViewModels/ViewModels/PatchManagerViewModel.cs
---

## Decided
- `DialogEditor.Avalonia.Shared/Resources/ControlStates.axaml` sets placeholder text for both apps. Its selector is `TextBox:not(:disabled) /template/ TextBlock#PART_Watermark`, because Fluent's template writes `Opacity="0.5"` on the placeholder and only a selector with a state outranks a template value.
- A box on a coloured fill (a note's title in `AnnotationView.axaml`) needs `PART_BorderElement` kept Transparent on `:focus` and `:pointerover`. Fluent paints it white in Light and black in the dark themes, and `Background="Transparent"` on the TextBox does not stop it: the title was white on white.
- Checked toggles, hovered ticked check boxes and links take the Windows accent. `Tokens.axaml` overrides Fluent's resource keys instead of adding styles, because an Expander's header is a ToggleButton too and would turn blue when open.
- `Brush.Diff.*.Fill` is an outline, a list square, a colour key and a badge fill at once, so it has to reach 3:1 on every surface; the badge's glyph has its own `Brush.Diff.Glyph`.

## Watch out
- Contrast checked on tokens alone misses all of this. `ControlStateContrastTests` renders each control in its hovered, focused and pressed states and measures through `RenderedContrast`, which blends every layer behind the text.
- `Brush.Text.Muted` has no contrast to spare: use `Brush.Text.Hint` on the canvas, on `Surface.Subtle` and on tinted panels.
