---
name: running-the-app
description: Launch and drive the Pillars Dialog Editor GUI (Avalonia/Windows) for end-to-end verification — real window, real menus, real shortcuts, screenshots. Use this whenever a change needs to be seen working in the actual app (menu items, commands, shortcuts, window title/status behaviour), whenever the user says "run it", "run the app", "verify in the app", or asks for screenshots of the editor — unit tests passing is not the same as the app working.
---

# Running and driving the Dialog Editor

End-to-end GUI verification on the local Windows desktop: launch the built app,
drive it with UI Automation + synthetic input, screenshot the results. All the
non-obvious mechanics live in `tools/ui-automation/DriveApp.ps1` (dot-source it;
read its header comment — it documents the gotchas so you don't rediscover them).

**Prerequisites:** a Debug build (`dotnet build "DialogEditor.slnx"`), pwsh 7+,
and a real interactive desktop (screenshots/SendKeys fail on a headless session).

**Prefer the MCP server for inspection when it is registered.**
`tools/DialogEditor.UiaMcp` exposes `launch_app`, `read_tree`, `find`, `menu`,
`window_title`, `read_status_bar`, `build` and `run_tests` as tools, with the
gotchas below already encoded — including erroring on ambiguous names instead of
silently clicking the first match, and scoping menu queries to the app's own menu
so the OS "System" item cannot wedge a run. It also restores a stale settings
snapshot at startup, so a crashed run cannot strand `LastProjectPath`.

As of phase 3 it also acts: `invoke`, `focus`, `send_keys`, `set_value`, `invoke_menu` and
`screenshot`. It prefers real UIA patterns and reports every synthetic-input fallback, so a
result carrying a `WARNING:` about issue #15 is telling you about an app defect, not a
tooling problem.

Two limits to know: **secondary windows are invisible to it** (the tree is rooted at the
main window, so dialogs and tool windows need the PowerShell path — issue #16), and it
cannot rebuild itself while running. The PowerShell path below remains available for
anything it does not cover. See `tools/DialogEditor.UiaMcp/README.md` and
`docs/uia-fallback-inventory.md`.

## The golden path

Run from pwsh with the repo root in `$repo`:

```powershell
. "$repo\tools\ui-automation\DriveApp.ps1"
Initialize-DriveApp

# 1. Protect the user's real session state — ALWAYS. The app persists
#    LastProjectPath etc. in %LOCALAPPDATA%\PillarsDialogEditor\settings.json
#    and auto-reopens that project on launch.
Backup-EditorSettings
try {
    # 2. Decide the launch state. To start WITH a project open, write a scratch
    #    project via the app's own serializer and point settings at it:
    $proj = "$env:TEMP\ScratchProject.dialogproject"
    New-ScratchProject -RepoRoot $repo -Path $proj -Name "ScratchProject"
    Set-EditorLastProject -ProjectPath $proj
    #    (To start projectless: Set-EditorLastProject -ProjectPath "")

    # 3. Launch and grab the window.
    $p   = Start-DialogEditor -RepoRoot $repo
    $win = Get-EditorWindow -Process $p
    $p.MainWindowTitle           # e.g. "Pillars Dialog Editor [ScratchProject]"

    # 4. Drive it. Menus open via real clicks (Avalonia's top-level menu items
    #    don't implement UIA ExpandCollapse); shortcuts via SendKeys.
    Invoke-ElementClick -Window $win -Name "File"
    Get-MenuItemStates  -Window $win          # names + enabled, in menu order
    Send-EditorKeys     -Process $p -Keys "{ESC}"
    Send-EditorKeys     -Process $p -Keys "^w"   # Ctrl+W

    # 5. Observe. Screenshot and READ the png — don't trust a blind capture.
    #    Window title and settings.json are also cheap assertions:
    Save-WindowScreenshot -Process $p -Path "$env:TEMP\after.png"
    $p.Refresh(); $p.MainWindowTitle
}
finally {
    # 6. Tear down: kill the app FIRST (it saves settings on exit and would
    #    overwrite the restore), then put the user's settings back.
    if ($p -and -not $p.HasExited) { Stop-Process -Id $p.Id -Confirm:$false; Start-Sleep 1 }
    Restore-EditorSettings
}
```

## What to verify, and how

| To check… | Do… |
|---|---|
| A menu item exists / its position / enabled state | `Invoke-ElementClick` the top-level menu, then `Get-MenuItemStates` (items come back in visual order) |
| A keyboard shortcut | `Send-EditorKeys -Keys "^w"` etc. — dispatch lives in `MainWindow.axaml.cs` `OnKeyDownTunnel` |
| Title / project open state | `$p.Refresh(); $p.MainWindowTitle` — the title carries `[ProjectName]` and a `●` dirty marker |
| Persisted state changes | Read `%LOCALAPPDATA%\PillarsDialogEditor\settings.json` after the action |
| Anything visual | `Save-WindowScreenshot`, then **Read the png and look at it**; send before/after shots to the user via SendUserFile |

## Screenshot matrices (look-and-feel reviews)

For theme × font-scale sweeps, don't hand-roll the loop. Use
`tools/ui-automation/CaptureSurfaces.ps1`, and its ready-made captures:

```powershell
# Canvas, as opened + fit-to-screen (issue #82)
./tools/ui-automation/Capture-Canvas.ps1 -OutDir $env:TEMP\canvas -Conversation companion_eder_hub
# Conversations dock, collapsed + expanded, cropped to the dock (issue #85)
./tools/ui-automation/Capture-ConversationsDock.ps1 -OutDir $env:TEMP\dock -GameDirectory '<game folder>'
# Every dock, pane and secondary window it can open, one PNG each (issue #86).
# Self-contained: canonical PoE2 fixture + canonical mod project in a scratch git repo.
./tools/ui-automation/Capture-Windows.ps1 -OutDir $env:TEMP\windows -Only settings,about
# The README and Nexus screenshot, docs/images/canvas.png (issue #70): original text only
./tools/ui-automation/Capture-Readme.ps1 -OutDir $env:TEMP\readme
```

Pass array parameters (`-Only`, `-Themes`, `-FontScales`) from inside pwsh or through
`pwsh -Command "& './…ps1' -Only a,b"`: with `pwsh -File`, `a,b` arrives as one string.

**A known conversation to verify against:** `DialogEditor.Tests/Fixtures/Canonical/{poe1,poe2}`
each hold a miniature game install with one conversation, `canonical`, covering every node
type, enum value, condition/script shape, text variant and (PoE2) VO case. Copy the folder to
`$env:TEMP` first, never point `-GameDirectory` at the source tree, then pass
`-GameDirectory <copy> -Conversation canonical`. Its README maps each node ID to what it covers.

`Invoke-CaptureMatrix -Capture { param($p, $win, $tag, $out) … }` is the
building block for new surfaces. It refuses to start while an editor is
running, backs up and restores settings, and clears `PendingRestores` in the
temporary copy, so a capture can't write to the game folder. It also stops a
game folder that has never been backed up from starting the first-run backup
flow, and waits until the window really is maximized. Screenshots include the
desktop at the window edges if it isn't. Don't post captures publicly without
looking at them.

**Dialogs and tool windows** are separate windows. UIA lists an owned one (most
dialogs) as a child of its owner and an unowned one beside the main window, so
look for them with `Get-EditorSecondaryWindows`, which searches both. Inside a
`-Capture` block, open the window (menu item or shortcut), then:

```powershell
$dlg = Wait-EditorSecondaryWindow -Process $p -Name 'Settings'   # by title; omit -Name for "the first one"
Save-ElementScreenshot -Element $dlg -Path (Join-Path $out "$tag-settings.png")
Send-EditorKeys -Process $p -Keys '{ESC}'                        # close it before the next one
```

`Save-ElementScreenshot` also crops to any element inside a window (a dock, a
pane). `Get-EditorSecondaryWindows` lists every open one.

## Rules of the road

- **Never run against the user's real project/settings.** Backup → scratch
  project → restore, every time. The `finally` block is not optional.
- **Kill the app before restoring settings** — it writes settings on exit.
- **Privacy mode is on by default.** `Start-DialogEditor` launches the editor with
  `--privacy-mode` (and `Set-CaptureSettings` sets `PrivacyMode`), so screenshots and
  logs never show your user name or folder paths. Pass `-NoPrivacyMode` only when you
  need to see real paths, and never commit or post those captures. If you launch the
  editor or Patcher exe directly, pass `--privacy-mode` yourself (issue #270).
- Dialogs that need the file picker (Open/Save As) are not automatable this
  way; arrange the state via settings.json + scratch files instead.
- One instance at a time: `Get-EditorWindow` finds the window by PID, but
  SendKeys goes to whatever is foreground.
- The UIA element names are the localised strings from
  `DialogEditor.Avalonia/Resources/Strings.axaml` (e.g. "Close Project",
  "Merge Projects…" — note the ellipsis character `…`, not three dots).
- Per CLAUDE.md's "UI Automation Support" rule, controls are expected to stay
  UIA-discoverable; if an element can't be found by Name, that's likely a
  defect worth surfacing, not something to work around silently.
