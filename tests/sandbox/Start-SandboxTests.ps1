<#
.SYNOPSIS
    Runs the integration tests that change the network configuration in Windows Sandbox.
.DESCRIPTION
    Publishes the tests as a self-contained program and starts a sandbox that runs them. The host's own network
    configuration is not touched. Requires the optional Windows feature "Windows Sandbox".
    The result appears in artifacts\sandbox\results\result.txt.
.PARAMETER PrepareOnly
    Creates all files without starting the sandbox.
#>
param([switch]$PrepareOnly)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$output = Join-Path $root 'artifacts\sandbox'
$tests = Join-Path $output 'tests'
$results = Join-Path $output 'results'

if (Test-Path $output) { Remove-Item $output -Recurse -Force }
New-Item -ItemType Directory $tests, $results | Out-Null

dotnet publish (Join-Path $root 'tests\IPSwitcher.IntegrationTests') -c Release -r win-x64 --self-contained -o $tests
if ($LASTEXITCODE -ne 0) { throw 'Publishing the tests failed.' }
Copy-Item (Join-Path $PSScriptRoot 'Invoke-TestsInSandbox.ps1') $tests

$configuration = Join-Path $output 'IPSwitcher.wsb'
@"
<Configuration>
  <Networking>Enable</Networking>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$([Security.SecurityElement]::Escape($tests))</HostFolder>
      <SandboxFolder>C:\IPSwitcher\tests</SandboxFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
    <MappedFolder>
      <HostFolder>$([Security.SecurityElement]::Escape($results))</HostFolder>
      <SandboxFolder>C:\IPSwitcher\results</SandboxFolder>
      <ReadOnly>false</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -NoExit -ExecutionPolicy Bypass -File C:\IPSwitcher\tests\Invoke-TestsInSandbox.ps1</Command>
  </LogonCommand>
</Configuration>
"@ | Out-File $configuration -Encoding utf8

if ($PrepareOnly) { return $configuration }

if (-not (Test-Path "$env:SystemRoot\System32\WindowsSandbox.exe")) {
    throw 'Windows Sandbox is not installed. Enable the optional feature "Windows Sandbox" first.'
}

# Otherwise the sandbox opens, but does not run the tests.
if (Get-Process vmmemWindowsSandbox, WindowsSandbox* -ErrorAction SilentlyContinue) {
    throw 'A sandbox is still running or shutting down. Close it and try again in a moment.'
}

Start-Process $configuration
Write-Output "The result will be written to $results\result.txt"
