<#
.SYNOPSIS
    Returns the section of CHANGELOG.md that belongs to a version.
.DESCRIPTION
    A release needs its own section. A preview such as 1.1.0-rc.1 uses the section "Unveröffentlicht" if it has none.
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$Changelog
)

$ErrorActionPreference = 'Stop'

# Windows PowerShell does not know $PSScriptRoot yet while it evaluates default values.
if (-not $Changelog) { $Changelog = Join-Path (Split-Path $PSScriptRoot -Parent) 'CHANGELOG.md' }
$sections = [regex]::Matches([IO.File]::ReadAllText($Changelog), '(?ms)^## \[(?<name>[^\]]+)\][^\r\n]*\r?\n(?<text>.*?)(?=^## \[|\z)')
$section = $sections | Where-Object { $_.Groups['name'].Value -eq $Version } | Select-Object -First 1
if (-not $section -and $Version.Contains('-')) { $section = $sections | Select-Object -First 1 }
if (-not $section) { throw "CHANGELOG.md has no section [$Version]." }
$text = $section.Groups['text'].Value.Trim()
if (-not $text) { throw "The section [$Version] in CHANGELOG.md is empty." }
$text
