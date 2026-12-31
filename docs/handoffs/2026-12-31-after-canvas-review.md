# Handoff: after the canvas review (2026-12-31)

**Goal:** finish the 1.0 milestone. No plan was being executed; the work came from issues. Canvas spec:
[readable cards](../superpowers/specs/2026-10-15-canvas-readable-cards-design.md).

**Done:** #410 (canvas fixes, GUI test tooling; fixed #408, #409), #413 (removed nodes in Compare Versions; fixed
#411, #412), Dependabot #404–#407. CI on `main` is green. #17 and #20 carry the Avalonia 12 findings.

**Open:** no code PRs. #82 only needs the maintainer to accept the look and close it.

## Next, sorted by how many human decisions it needs

One session, worktree and PR per item, branched from an up-to-date `main`.
**A. None until review**
1. **#70, README screenshot. Start here.** Capture the `canonical` fixture: its text is original, so the "shows game
   dialogue" worry in #70 doesn't apply. The same image serves `docs/nexus/editor.md` (#73). The maintainer picks one.
2. **#414, links of removed nodes.** The issue has the design limits. Show captures in the PR.
3. **#17, report 3.** Refresh the draft in the issue. The maintainer posts it upstream, never an agent.
4. **#80, player docs.** Check `docs/patcher/README.md` against "Done when"; fix gaps or propose closing it.

**B. One or two decisions**
5. **#2, dock the analysis windows.** Write the spec, stop for sign-off, then build.
6. **#346, character conditions.** Decide which facts the Game State panel asks for. Semantics come from the games'
   code; never commit any of it.

**C. Mostly the maintainer**
7. **#138**: play both mods with `docs/canonical-mod-checklist.md`. An agent can prepare setup and file failures.
8. **#67**: clean Windows 10 and 11 VMs. **#69**: SignPath application. **#73, #81**: Nexus pages. **#68**: release, last.

**Parallel:** 1, 3 and 4 touch no app code. 2 and 6 touch different features. Hold 5 until 2 has merged (both can touch
the canvas and shell). Only one session at a time may use the desktop, and it asks the maintainer first.

**First command:** `gh issue view 70 --comments`. Learnings: `.trail/learnings/2026-12-31-*.md`.

## Gotchas
- Test with `--filter "Category!=Gui"`. A bare `dotnet test` opens the app and takes over the mouse.
- `DialogEditor.Tests` runs serially by design and takes about two minutes. Avoid running it in several worktrees at once.
- GUI runs replace the real settings and restore them afterwards. Never start one while the editor is open.
- Stay on Avalonia 11.3.x: 12 restores and may build, but the canvas can fail at run time (#20).
