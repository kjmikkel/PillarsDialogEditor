<#
.SYNOPSIS
    Package source code for each distributable application into separate zip files.

.DESCRIPTION
    Copies the project folders required to build each app (excluding bin/, obj/,
    and other non-source artefacts), plus any repo files those projects pull in
    from outside their own folders, writes a trimmed solution file, and zips
    everything into ./dist/. Each archive must build standalone once extracted;
    tools/ci/Test-SourceArchives.ps1 checks that (and CI runs it). Does NOT wipe existing dist/ contents, so it can be
    run alongside build-dist.ps1. Use build.ps1 to run both together with a clean
    slate and a test gate.

.PARAMETER Product
    Editor, Patcher, or All (default). See build-dist.ps1 for the two products.

.PARAMETER Version
    Editor version, embedded in its zip name. Reads ./VERSION if omitted.

.PARAMETER PatcherVersion
    Patcher version, embedded in its zip name. Reads ./PATCHER_VERSION if omitted.

.EXAMPLE
    .\build-source.ps1
    .\build-source.ps1 -Product Patcher -PatcherVersion 1.0.1
#>
param(
    [ValidateSet("All", "Editor", "Patcher")]
    [string]$Product        = "All",
    [string]$Version        = "",
    [string]$PatcherVersion = ""
)

$ErrorActionPreference = "Stop"
$Root                  = $PSScriptRoot
$Dist                  = Join-Path $Root "dist"
$Staging               = Join-Path $Dist "_src-staging"

. (Join-Path $Root "tools\build\Read-VersionFile.ps1")

$buildEditor  = $Product -in "All", "Editor"
$buildPatcher = $Product -in "All", "Patcher"

if ($buildEditor  -and -not $Version)        { $Version        = Read-VersionFile -Root $Root -Product Editor }
if ($buildPatcher -and -not $PatcherVersion) { $PatcherVersion = Read-VersionFile -Root $Root -Product Patcher }

# Directories to exclude when copying source trees
$ExcludeDirs = @("bin", "obj", ".vs", ".git", ".idea", ".vscode", "dist", "_staging", "_src-staging", "_bin-staging")

# ── Helpers ───────────────────────────────────────────────────────────────────

function Copy-ProjectSource {
    param(
        [string]$ProjectDir,
        [string]$DestRoot
    )

    $src  = Join-Path $Root $ProjectDir
    $dest = Join-Path $DestRoot $ProjectDir

    if (-not (Test-Path $src)) { throw "Project directory not found: $src" }

    Get-ChildItem $src -Recurse -Force |
        Where-Object {
            $rel      = $_.FullName.Substring($src.Length).TrimStart('\/')
            $segments = $rel -split '[/\\]'
            -not ($segments | Where-Object { $ExcludeDirs -contains $_ })
        } |
        ForEach-Object {
            $relPath = $_.FullName.Substring($src.Length).TrimStart('\/')
            $target  = Join-Path $dest $relPath
            if ($_.PSIsContainer) {
                New-Item $target -ItemType Directory -Force | Out-Null
            } else {
                $targetDir = Split-Path $target -Parent
                if (-not (Test-Path $targetDir)) {
                    New-Item $targetDir -ItemType Directory -Force | Out-Null
                }
                Copy-Item $_.FullName -Destination $target -Force
            }
        }
}

function Write-SolutionFile {
    param(
        [string]   $DestRoot,
        [string]   $SolutionName,
        [string[]] $Projects
    )

    $lines = @('<Solution>')
    foreach ($p in $Projects) {
        $lines += "  <Project Path=`"$p/$p.csproj`" />"
    }
    $lines += '</Solution>'

    $slnxPath = Join-Path $DestRoot "$SolutionName.slnx"
    $lines -join [Environment]::NewLine | Set-Content $slnxPath -Encoding UTF8
}

function New-SourcePackage {
    param(
        [string]   $ZipBaseName,
        [string]   $ZipVersion,
        [string]   $StagingSubDir,
        [string]   $SolutionName,
        [string[]] $Projects,
        # Repo-relative files the projects reference from outside their own
        # folders (e.g. <Content Include="..\CHANGELOG.md">). Copied at the same
        # relative path so those references resolve in the extracted archive.
        [string[]] $ExtraFiles = @()
    )

    $stageDir = Join-Path $Staging $StagingSubDir
    New-Item $stageDir -ItemType Directory -Force | Out-Null

    Write-Host ""
    Write-Host "Packaging $ZipBaseName source..." -ForegroundColor Cyan

    foreach ($project in $Projects) {
        Write-Host "  collecting $project"
        Copy-ProjectSource -ProjectDir $project -DestRoot $stageDir
    }

    # Root files recipients need to build and orient themselves.
    # Directory.Packages.props is required: projects carry no package versions of
    # their own (Central Package Management), so without it nothing restores.
    # CONTRIBUTING.md and docs/building.md hold the build instructions the README links to
    # (issue 70), so they keep their relative paths. canvas.png is the README's screenshot.
    foreach ($file in @("README.md", "CONTRIBUTING.md", "docs/building.md", "docs/images/canvas.png", "VERSION", "PATCHER_VERSION", "LICENSE", "THIRD_PARTY_LICENSES.md", "Directory.Packages.props")) {
        $src = Join-Path $Root $file
        if (-not (Test-Path $src)) { continue }
        $target = Join-Path $stageDir $file
        New-Item (Split-Path $target -Parent) -ItemType Directory -Force | Out-Null
        Copy-Item $src -Destination $target -Force
    }

    # Unlike the root files above, a missing extra file is a hard error: the
    # build needs it, so skipping it would just ship a broken archive.
    foreach ($file in $ExtraFiles) {
        $src = Join-Path $Root $file
        if (-not (Test-Path $src -PathType Leaf)) { throw "Extra file not found: $file" }
        $target = Join-Path $stageDir $file
        New-Item (Split-Path $target -Parent) -ItemType Directory -Force | Out-Null
        Copy-Item $src -Destination $target -Force
    }

    Write-SolutionFile -DestRoot $stageDir -SolutionName $SolutionName -Projects $Projects

    $zipPath = Join-Path $Dist "$ZipBaseName-$ZipVersion-src.zip"
    Compress-Archive -Path "$stageDir\*" -DestinationPath $zipPath -Force
    Write-Host "  -> $(Split-Path $zipPath -Leaf)" -ForegroundColor Green
}

# ── Clean only our own staging area ───────────────────────────────────────────

if (Test-Path $Staging) { Remove-Item $Staging -Recurse -Force }
New-Item $Dist    -ItemType Directory -Force | Out-Null
New-Item $Staging -ItemType Directory        | Out-Null

# ── Package each app ──────────────────────────────────────────────────────────

# Each archive holds exactly what its app needs to build, and nothing more.
#
# DialogEditor.Tests is deliberately in none of them. It tests the whole
# repository, not one app: it references DialogEditor.Avalonia and
# tools/DialogEditor.UiaMcp.Core, and its source-scanning tests locate the repo
# root by DialogEditor.slnx and walk every project (PatchManager's XAML
# included). No per-app subset can satisfy that, so the tests live in the full
# repository checkout only.

if ($buildEditor) {
    New-SourcePackage `
        -ZipBaseName   "PillarsDialogEditor" `
        -ZipVersion    $Version `
        -StagingSubDir "editor-src" `
        -SolutionName  "PillarsDialogEditor" `
        -Projects      @(
            "DialogEditor.Core",
            "DialogEditor.Patch",
            "DialogEditor.ViewModels",
            "DialogEditor.Avalonia.Shared",
            "DialogEditor.Avalonia"
        ) `
        -ExtraFiles    @(
            # Both copied to the editor's output by DialogEditor.Avalonia.csproj
            # (Help > Changelog and Help > Open Walkthrough).
            "CHANGELOG.md",
            "docs/walkthrough.md"
        )
}

if ($buildPatcher) {
    # One archive for the whole Pillars Dialog Patcher (issue #77), matching its
    # binary zip: the Patch Manager GUI and the dialog-patcher CLI in one solution.
    New-SourcePackage `
        -ZipBaseName   "PillarsDialogPatcher" `
        -ZipVersion    $PatcherVersion `
        -StagingSubDir "patcher-src" `
        -SolutionName  "PillarsDialogPatcher" `
        -Projects      @(
            "DialogEditor.Core",
            "DialogEditor.Patch",
            "DialogEditor.ViewModels",
            "DialogEditor.Avalonia.Shared",
            "DialogEditor.PatchManager",
            "DialogEditor.PatchCli"
        )
}

# ── Tidy ──────────────────────────────────────────────────────────────────────

Remove-Item $Staging -Recurse -Force

# ── Summary ───────────────────────────────────────────────────────────────────

Write-Host ""
Write-Host "Source archives written to: $Dist" -ForegroundColor Green
Get-ChildItem $Dist -Filter "*-src.zip" | Sort-Object Name | ForEach-Object {
    $sizeKB = [math]::Round($_.Length / 1KB, 0)
    Write-Host ("  {0,-50} {1,6} KB" -f $_.Name, $sizeKB)
}
