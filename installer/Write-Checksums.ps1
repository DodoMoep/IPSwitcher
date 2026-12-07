# Writes SHA256SUMS.txt for all packages in a directory. The update function of the app reads this file.
param([string]$Directory)

$ErrorActionPreference = 'Stop'
if (-not $Directory) { $Directory = Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts\release' }
$packages = Get-ChildItem $Directory -File | Where-Object Extension -in '.exe', '.zip' | Sort-Object Name
if (-not $packages) { throw "There are no packages in '$Directory'." }
$lines = $packages | ForEach-Object { '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name }

# No byte order mark and Unix line ends, so that "sha256sum --check" works.
[IO.File]::WriteAllText((Join-Path $Directory 'SHA256SUMS.txt'), ($lines -join "`n") + "`n")
$lines
