---
title: "ProjectDiff: a deletion counts as the node being gone, not as a contribution"
author: Mikkel
date: 2026-12-31
branch: fix/411-412-removed-nodes
cost: { minutes: 4, tokens: 28459 }
id: l-50bc53fa
scope: repo
status: active
touches:
  - DialogEditor.Patch/Diff/ProjectDiff.cs
---

## Decided
- GitHub issue 411: in `DialogEditor.Patch/Diff/ProjectDiff.cs` a node deleted only in version B is Removed, and one deleted only in A is Added, even when the other patch never mentions it. Both deleted is no change. This needs no game files, so the diff stays patch-relative otherwise.
- GitHub issue 412: `DiffViewModel.LayOutWithRemoved` lays the canvas out again with the removed nodes, including the old version's links to them, so each lands about where it was.

## Watch out
- `ConversationChange.Added` also drives "Also bring in linked nodes". While a deletion counted as Added, ticking a node could bring in the deletion of a node it links to.
- A test that a removed node exists on the canvas says nothing about whether it can be seen; assert its position too.
