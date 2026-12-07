# Started inside Windows Sandbox by Start-SandboxTests.ps1.
$ErrorActionPreference = 'Stop'

# A second barrier in case the script is started on a real system by mistake.
if ($env:USERNAME -ne 'WDAGUtilityAccount') { throw 'This script runs only inside Windows Sandbox.' }

$results = 'C:\IPSwitcher\results'
$exitCode = -1
try {
    # The network of a fresh sandbox can take a moment to come up.
    for ($attempt = 0; $attempt -lt 30 -and -not $adapter; $attempt++) {
        $adapter = Get-NetAdapter | Where-Object Status -eq 'Up' | Select-Object -First 1
        if (-not $adapter) { Start-Sleep -Seconds 1 }
    }
    if (-not $adapter) { throw 'No connected network adapter found.' }

    Get-NetIPConfiguration -Detailed | Out-File "$results\environment.txt" -Encoding utf8
    $env:IPSWITCHER_ALLOW_NETWORK_CHANGES = '1'
    $env:IPSWITCHER_TEST_INTERFACE = $adapter.InterfaceGuid
    & C:\IPSwitcher\tests\IPSwitcher.IntegrationTests.exe | Tee-Object "$results\result.txt"
    $exitCode = $LASTEXITCODE
}
catch {
    $_ | Out-String | Out-File "$results\error.txt" -Encoding utf8
    throw
}
finally {
    # Tells the host that the run is over.
    $exitCode | Out-File "$results\exitcode.txt" -Encoding ascii

    # Closing the window from outside leaves the virtual machine behind for a while, which blocks the next run.
    Stop-Computer -Force
}
