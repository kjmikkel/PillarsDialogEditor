---
title: A git-conflicted project with zero reported conflicts still has to go through MergeBuilder
author: Mikkel
date: 2026-12-29
branch: fix/git-conflict-and-poe1-new-nodes
cost: { minutes: 31, tokens: 360956 }
id: l-ac0f1ff5
scope: repo
status: active
touches:
  - ".github/workflows/guard.yml"
---

## Decided
- `GitMergeAnalyzer.Analyze` reports only what is contested. One-sided content (another conversation, notes, comments) is `MergeBuilder.Build`'s job, so `LoadConflictedProjectAsync` in `MainWindowViewModel.cs` runs it even with no conflicts and marks the result unsaved. Opening "mine" there lost the other branch at the next save.
- Link edits only theirs has, or edited differently, become a whole-conversation conflict: there is no per-link conflict kind.
- Node comments and canvas notes never conflict. Differing texts are both kept (comments joined with " / ", notes duplicated under a new id), because they never reach the game. A comments-only conversation conflict would show identical counts for both sides, so the user would choose blind.
- PoE1: an unset SpeakerGuid or ListenerGuid is left out of the XML, in `Poe1ConversationSerializer.cs`. Empty makes the game's XmlSerializer throw "Unrecognized Guid format." and the whole conversation fails to load.

## Tried and ruled out
- Writing the all-zero GUID for an unset PoE1 speaker: the game accepts it, but `Poe1ConversationParser` reads it back as Narrator, so the node changes category on the next open.

## Watch out
- Anything new added to `DialogProject` or `ConversationPatch` needs either a comparison in `GitMergeAnalyzer` or a union in `MergeBuilder`, or the merge drops theirs silently. `GameState` is deliberately mine-only.
- PoE2 also writes an empty GUID, but its loader (`ConversationBundle.ParseGuid`) catches the format error and uses Guid.Empty, so it needs no fix.
