<#
.SYNOPSIS
  Updates the app's list of Stern SPIKE 2 machines from VPMU's source on GitHub.

.DESCRIPTION
  Writes VPTableManager.Core\Services\Vpmu\Spike2Machines.cs from the list in VPMU's ROM builder (sets_data.cpp), which
  has each ROM set's name and what Stern calls its SD card image. Prints the rows that were added and removed. Stops
  without writing anything when it finds a row it can't read.

  Then lists the other makers' games in VPMU's README that Get ROM has no page for. Those are added by hand in
  VpmuUpdate.cs: VPMU's files don't say where the download is.

  Uses VPMU's latest release, because that's the version players have.

.EXAMPLE
  .\scripts\update-vpmu-machines.ps1
  .\scripts\update-vpmu-machines.ps1 -Ref v1.4.6
#>
[CmdletBinding()]
param(
    # The release tag, branch or commit to read. The latest release when left out.
    [string] $Ref
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$repo = 'VPMUnleashed/vpmu'
$folder = Join-Path $PSScriptRoot '..\VPTableManager.Core\Services\Vpmu' | Resolve-Path
$target = Join-Path $folder 'Spike2Machines.cs'

if (-not $Ref) {
    $Ref = (Invoke-RestMethod "https://api.github.com/repos/$repo/releases/latest").tag_name
}
Write-Host "Reading VPMU $Ref"
$raw = "https://raw.githubusercontent.com/$repo/$Ref"
$source = (Invoke-WebRequest "$raw/src/vpmu-app/rombuild/sets_data.cpp" -UseBasicParsing).Content
$readme = (Invoke-WebRequest "$raw/README.md" -UseBasicParsing).Content

# ---------- SPIKE 2

$block = [regex]::Match($source, '(?s)\bspike2_sets\[\]\s*=\s*\{(.*?)\n\};')
if (-not $block.Success) { throw "sets_data.cpp has no spike2_sets list. VPMU may have moved it." }

$machines = [ordered]@{}
function Add-Machine([string] $Set, [string] $Image, [string] $Title, [string] $BuiltAs) {
    if ($Set -cnotmatch '^([a-z0-9]+)_[0-9]{3}([a-z]*)$') { throw "Can't read the set name '$Set'." }
    $prefix = $Matches[1]
    $suffix = $Matches[2]
    if ($Title -cnotmatch '^(.+?) \d+\.\d+\.\d+') { throw "Can't read the title '$Title'." }
    $name = $Matches[1]
    # A mod made by players: Stern has no image of it. "Beastie Boys (Iron Maiden: ... LE 1.16.0 unofficial MOD)"
    if ($Title -cmatch '\bMOD\b') {
        if ($name -cmatch '^(.+?) \(.* (LE|Pro)$') { $name = "$($Matches[1]) $($Matches[2])" }
        $name += ' mod'
        $Image = ''
    }
    $row = [pscustomobject]@{ Prefix = $prefix; Suffix = $suffix; Image = $Image; Title = $name; BuiltAs = $BuiltAs }
    $key = "$prefix/$suffix"
    $old = $machines[$key]
    if ($old -and ($old.Image -cne $Image -or $old.Title -cne $name)) {
        throw "$Set is '$name' ($Image), but another version is '$($old.Title)' ($($old.Image))."
    }
    if (-not $old) { $machines[$key] = $row }
}

foreach ($line in $block.Groups[1].Value -split '\r?\n') {
    $line = $line.Trim()
    if (-not $line -or $line.StartsWith('//')) { continue }
    if ($line -cnotmatch '^\{ "([^"]+)", "([^"]+)", "([^"]+)", .*?(?:, "([^"]+)")? \},?$') { throw "Can't read this row: $line" }
    $set, $image, $title, $also = $Matches[1], $Matches[2], $Matches[3], $Matches[4]
    Add-Machine $set $image $title ''
    if ($also) {
        # Another set with the same files: "bm66_114s (Batman 66 SLE 1.14.0)"
        if ($also -cnotmatch '^(\S+) \((.+)\)$') { throw "Can't read this row: $line" }
        $other, $otherTitle = $Matches[1], $Matches[2]
        Add-Machine $other $image $otherTitle ($set -creplace '^.*_[0-9]{3}', '')
    }
}
if ($machines.Count -lt 50) { throw "Only found $($machines.Count) machines. VPMU's list may have changed." }

# By name, with the LE first.
$rows = $machines.Values |
    Sort-Object Prefix, @{ Expression = { if ($_.Suffix) { 0 } else { 1 } } }, Suffix |
    ForEach-Object {
        $image = if ($_.Image) { "`"$($_.Image)`"" } else { 'null' }
        $built = if ($_.BuiltAs) { ", BuiltAs: `"$($_.BuiltAs)`"" } else { '' }
        "        new(`"$($_.Prefix)`", `"$($_.Suffix)`", $image, `"$($_.Title)`"$built),"
    }

$text = @"
namespace VPTableManager.Services;

/// <summary>
/// The SPIKE 2 machines VPMU runs. ROM names hold the version, so one row covers every version of an edition.
/// Written by scripts/update-vpmu-machines.ps1 from VPMU's source: run that instead of editing this.
/// </summary>
static class Spike2Machines
{
    public static readonly Spike2Machine[] All =
    [
$($rows -join "`n")
    ];
}

"@ -replace "`r`n", "`n"

$before = if (Test-Path $target) { @(Get-Content $target -Encoding UTF8 | Where-Object { $_ -match '^\s+new\(' }) } else { @() }
[IO.File]::WriteAllText($target, $text, (New-Object Text.UTF8Encoding $false))
Write-Host "$($machines.Count) SPIKE 2 machines"
$rows | Where-Object { $before -cnotcontains $_ } | ForEach-Object { Write-Host "  added    $($_.Trim())" }
$before | Where-Object { $rows -cnotcontains $_ } | ForEach-Object { Write-Host "  removed  $($_.Trim())" }

# ---------- The other makers

$known = @([regex]::Matches((Get-Content (Join-Path $folder 'VpmuUpdate.cs') -Raw), '\("([a-z0-9]+_[a-z0-9]*)", ') |
    ForEach-Object { $_.Groups[1].Value })
if (-not $known) { throw "Found no games in VpmuUpdate.cs." }
$spike2 = @($machines.Values | ForEach-Object { $_.Prefix + '_' })
function Test-Known([string] $Set) { [bool]($known + $spike2 | Where-Object { $Set.StartsWith($_, [StringComparison]::Ordinal) }) }
$missing = [regex]::Matches($readme, '(?m)^\| *([^|]+?) *\| *`([a-z0-9]+_)([a-z0-9]+)` *\|') |
    Where-Object { -not (Test-Known ($_.Groups[2].Value + $_.Groups[3].Value)) }
Write-Host "Other makers' games with no page in VpmuUpdate.cs:"
$missing | ForEach-Object { Write-Host "  $($_.Groups[2].Value)$($_.Groups[3].Value)  $($_.Groups[1].Value)" }
if (-not $missing) { Write-Host '  none' }
