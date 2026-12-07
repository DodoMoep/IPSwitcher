# Started inside Windows Sandbox by Start-SandboxTests.ps1.
$ErrorActionPreference = 'Stop'

# A second barrier in case the script is started on a real system by mistake.
if ($env:USERNAME -ne 'WDAGUtilityAccount') { throw 'This script runs only inside Windows Sandbox.' }

$adapter = Get-NetAdapter | Where-Object Status -eq 'Up' | Select-Object -First 1
if (-not $adapter) { throw 'No connected network adapter found.' }

$env:IPSWITCHER_ALLOW_NETWORK_CHANGES = '1'
$env:IPSWITCHER_TEST_INTERFACE = $adapter.InterfaceGuid
& C:\IPSwitcher\tests\IPSwitcher.IntegrationTests.exe | Tee-Object C:\IPSwitcher\results\result.txt
