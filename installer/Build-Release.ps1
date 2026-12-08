<#
.SYNOPSIS
    Builds the release packages for one processor architecture.
.DESCRIPTION
    Creates a self-contained build and from it the portable ZIP and the installer in artifacts\release. Used in the same
    way on a developer machine and by the release workflow.

    To sign, set IPSWITCHER_SIGN_THUMBPRINT to the thumbprint of a code signing certificate in the certificate store of
    the current user. Without it the packages are not signed.
.PARAMETER Version
    Semantic version without a leading "v", for example 1.0.0 or 1.1.0-rc.1.
.PARAMETER Repository
    GitHub repository ("owner/name") in which the app looks for updates. Empty hides the update function.
.PARAMETER SkipInstaller
    Creates only the portable package, for machines without Inno Setup.
#>
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$')][string]$Version,
    [ValidateSet('x64', 'arm64')][string]$Architecture = 'x64',
    [ValidatePattern('^$|^[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9._-]+$')][string]$Repository = '',
    [string]$InnoSetup = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $root "artifacts\publish\$Architecture"
$stage = Join-Path $root "artifacts\portable\$Architecture"
$release = Join-Path $root 'artifacts\release'

function Invoke-Checked([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path $Program -Leaf) failed with exit code $LASTEXITCODE." }
}

function Add-Signature([string[]]$Files) {
    if (-not $env:IPSWITCHER_SIGN_THUMBPRINT) { return }
    $signTool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" | Sort-Object FullName | Select-Object -Last 1
    if (-not $signTool) { throw 'signtool.exe was not found. Install the Windows SDK.' }
    Invoke-Checked $signTool.FullName (@('sign', '/sha1', $env:IPSWITCHER_SIGN_THUMBPRINT, '/fd', 'SHA256', '/tr', 'http://timestamp.digicert.com', '/td', 'SHA256') + $Files)
}

foreach ($directory in $publish, $stage) {
    if (Test-Path $directory) { Remove-Item $directory -Recurse -Force }
}
New-Item -ItemType Directory -Force $release | Out-Null

Invoke-Checked 'dotnet' @(
    'publish', (Join-Path $root 'src\IPSwitcher.App'), '-c', 'Release', '-r', "win-$Architecture", '--self-contained',
    "-p:Version=$Version", "-p:UpdateRepository=$Repository", '-o', $publish)
foreach ($file in 'IPSwitcher.exe', 'IPSwitcher.ElevatedHelper.exe', 'LICENSE.txt', 'licenses\NOTICE.txt',
    'licenses\ADDITIONAL-PERMISSION.txt', 'licenses\Apache-2.0.txt',
    'licenses\CommunityToolkit.Mvvm\License.md', 'licenses\WPF-UI\LICENSE.md', 'licenses\Microsoft.NETCore.App\LICENSE.TXT',
    'licenses\Microsoft.WindowsDesktop.App\LICENSE') {
    if (-not (Test-Path (Join-Path $publish $file))) { throw "$file is missing in the build." }
}
Add-Signature (Get-ChildItem $publish -Filter 'IPSwitcher*' | Where-Object Extension -in '.exe', '.dll' | ForEach-Object FullName)

# The folder inside the archive keeps unpacking tidy. The marker file switches the app to portable mode.
$portable = Join-Path $stage 'IPSwitcher'
New-Item -ItemType Directory $stage | Out-Null
Copy-Item $publish $portable -Recurse
Set-Content (Join-Path $portable 'portable.txt') 'This file makes IPSwitcher keep its data in the folder "data" next to the program.' -Encoding ascii
$zip = Join-Path $release "IPSwitcher-Portable-v$Version-$Architecture.zip"
if (Test-Path $zip) { Remove-Item $zip }
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip)

if (-not $SkipInstaller) {
    if (-not (Test-Path $InnoSetup)) { throw "Inno Setup was not found at '$InnoSetup'. Install it or use -SkipInstaller." }
    Invoke-Checked $InnoSetup @(
        '/Qp', "/DAppVersion=$Version", "/DNumericVersion=$($Version.Split('-')[0])", "/DArchitecture=$Architecture",
        "/DSourceDir=$publish", "/DOutputDir=$release", (Join-Path $PSScriptRoot 'IPSwitcher.iss'))
    Add-Signature (Join-Path $release "IPSwitcher-Setup-v$Version-$Architecture.exe")
}

Get-ChildItem $release | ForEach-Object { '{0}  {1:N1} MB' -f $_.Name, ($_.Length / 1MB) }
