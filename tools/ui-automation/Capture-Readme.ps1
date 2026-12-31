<#
.SYNOPSIS
    Take the canvas screenshot used by the README and the Nexus pages (#70, #73).

.DESCRIPTION
    Opens the canonical PoE2 conversation in a scratch project, at the zoom the app
    itself opens it at, and saves "<tag>-canvas.png" (nothing selected) and
    "<tag>-details.png" (start node selected, so Node Details is filled in).
    Needs a Debug build and a real interactive desktop; close any running editor
    first. The user's settings and dock layout are restored afterwards.

    The canonical fixture is used because every line in it is original: a real
    conversation would publish the game's dialogue. Keep it that way. The copy the
    editor opens gets invented speaker names, and with -Text Story a short original
    scene in place of the fixture's lines, which describe what each node tests.

.EXAMPLE
    ./tools/ui-automation/Capture-Readme.ps1 -OutDir $env:TEMP\readme-shots
#>
param(
    [Parameter(Mandatory)][string]$OutDir,
    [string[]]$Themes = @('Dark', 'Light'),
    [ValidateSet('Fixture', 'Story')][string]$Text = 'Story',
    # Just large enough for the whole conversation at the opening zoom. GitHub scales
    # README images down to about 900 px, so every spare pixel costs legibility.
    [int]$Width = 1800,
    [int]$Height = 760
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'CaptureSurfaces.ps1')
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
Initialize-CaptureSurfaces
if (-not ('ReadmeWin32' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
public class ReadmeWin32 {
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int ht, bool repaint);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out DriveRect r, int size);
    public struct DriveRect { public int Left, Top, Right, Bottom; }
}
"@
}

if (Get-Process DialogEditor.Avalonia -ErrorAction SilentlyContinue) {
    throw 'The Dialog Editor is already running. Close it first.'
}

# A copy, because the editor writes to its game folder (backups, Test Patch).
$scratch = Join-Path ([System.IO.Path]::GetTempPath()) "PillarsDialogEditor.readme.$PID"
New-Item -ItemType Directory -Force $scratch | Out-Null
$game = Join-Path $scratch 'game'
Copy-Item -Recurse (Join-Path $repo 'DialogEditor.Tests\Fixtures\Canonical\poe2') $game
$exported = Join-Path $game 'PillarsOfEternityII_Data\exported'

# Without a speakers bundle every card is headed "Unknown speaker".
$gameData = New-Item -ItemType Directory -Force (Join-Path $exported 'design\gamedata')
@{ GameDataObjects = @(
    @{ ID = 'c0a1c0a1-0000-4000-8000-000000000122'; DebugName = 'SPK_NPC_Innkeeper' }
    @{ ID = '6a99a109-0000-0000-0000-000000000000'; DebugName = 'SPK_Narrator' }
) } | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $gameData 'speakers.gamedatabundle') -Encoding utf8

if ($Text -eq 'Story') {
    # Node IDs as in the fixture's README: 1-3 are the player's choices, 8 and 9 the bank.
    $lines = [ordered]@{
        0  = "Greetings, [Player Name]. You're soaked through! Sit by the fire and tell me what brings you out here."
        1  = 'I need a room for the night.'
        2  = 'What do people say about the old bridge?'
        3  = "Let's start again from the beginning."
        7  = 'The innkeeper takes a key from the wall and <i>quietly</i> slides it over.'
        8  = 'They say it sings when the river is high.'
        9  = 'They say nobody crosses it twice in one day.'
        10 = 'Sleep well, then. The road will still be there tomorrow.'
    }
    $table = Join-Path $exported 'localized\en\text\conversations\canonical.stringtable'
    $xml = [xml](Get-Content $table -Raw)
    $entries = $xml.SelectSingleNode('/StringTableFile/Entries')
    $entries.RemoveAll()
    foreach ($id in $lines.Keys) {
        $entry = $entries.AppendChild($xml.CreateElement('Entry'))
        $entry.AppendChild($xml.CreateElement('ID')).InnerText = "$id"
        $entry.AppendChild($xml.CreateElement('DefaultText')).InnerText = $lines[[object]$id]
        $entry.AppendChild($xml.CreateElement('FemaleText')) | Out-Null
    }
    $xml.SelectSingleNode('/StringTableFile/EntryCount').InnerText = "$($lines.Count)"
    $xml.Save($table)
}
$project = Join-Path $scratch 'MyMod.dialogproject'
New-ScratchProject -RepoRoot $repo -Path $project -Name 'My Mod'

function Save-VisibleWindow {
    # GetWindowRect includes the invisible resize border, which would put a strip of
    # desktop around the image. DWM's extended frame bounds (attribute 9) don't, but
    # their outermost pixel is a translucent border showing what is behind: trim it.
    param($Process, [IntPtr]$Handle, [string]$Path)
    Set-EditorForeground -Process $Process
    $r = New-Object ReadmeWin32+DriveRect
    [ReadmeWin32]::DwmGetWindowAttribute($Handle, 9, [ref]$r, 16) | Out-Null
    [System.Windows.Forms.Application]::DoEvents()   # let the backdrop repaint
    $bmp = New-Object System.Drawing.Bitmap ($r.Right - $r.Left - 2), ($r.Bottom - $r.Top - 2)
    try {
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        try { $g.CopyFromScreen($r.Left + 1, $r.Top + 1, 0, 0, $bmp.Size) } finally { $g.Dispose() }
        $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $bmp.Dispose() }
}

# The window's rounded corners show whatever is behind it, and that would be published.
$backdrop = New-Object System.Windows.Forms.Form -Property @{
    FormBorderStyle = 'None'; StartPosition = 'Manual'; ShowInTaskbar = $false
    BackColor = [System.Drawing.Color]::Gray
    Bounds = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
}
Backup-EditorSettings
try {
    $backdrop.Show()
    [System.Windows.Forms.Application]::DoEvents()
    # Default dock layout, not the user's. The backup above puts theirs back.
    if (Test-Path $script:LayoutPath) { Remove-Item $script:LayoutPath -Force }

    Invoke-CaptureMatrix -RepoRoot $repo -OutDir $OutDir -Themes $Themes -FontScales 1.0 `
                         -GameDirectory $game -ProjectPath $project -Capture {
        param($p, $win, $tag, $out)
        $h = [IntPtr]$script:EditorMainHandles[$p.Id]
        [CaptureWin32]::ShowWindow($h, 9) | Out-Null   # SW_RESTORE
        [ReadmeWin32]::MoveWindow($h, 60, 40, $Width, $Height, $true) | Out-Null
        Start-Sleep -Seconds 1

        Open-BrowserConversation -Process $p -Window $win -Conversation 'canonical'
        # Park the pointer on the title bar, or a tooltip ends up in the shot.
        [DriveAppWin32]::SetCursorPos(400, 48)
        Start-Sleep -Seconds 2
        Save-VisibleWindow $p $h (Join-Path $out "$tag-canvas.png")

        # A card's UIA name is "<speaker>: <text> (node <id>)" (Node_AutomationName).
        $any = [System.Windows.Automation.Condition]::TrueCondition
        $card = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $any) |
                Where-Object { $_.Current.Name -like '*(node 0)' } | Select-Object -First 1
        if (-not $card) { throw 'The start node was not found on the canvas.' }
        $b = $card.Current.BoundingRectangle
        [DriveAppWin32]::Click([int]($b.X + $b.Width / 2), [int]($b.Y + $b.Height / 2))
        [DriveAppWin32]::SetCursorPos(400, 48)
        Start-Sleep -Seconds 2
        Save-VisibleWindow $p $h (Join-Path $out "$tag-details.png")
    }
}
finally {
    $backdrop.Dispose()
    # Invoke-CaptureMatrix restores on its own; this covers a failure before it got that far.
    if ((Test-Path $script:SettingsBackupPath) -or (Test-Path $script:LayoutBackupPath) -or
        (Test-Path $script:LayoutAbsentMarker)) { Restore-EditorSettings }
    Remove-Item -Recurse -Force $scratch -ErrorAction SilentlyContinue
}
