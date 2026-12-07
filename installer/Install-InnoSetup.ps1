# Installs a fixed version of Inno Setup on a build server. The download is checked before it is started.
param([string]$Destination = "${env:ProgramFiles(x86)}\Inno Setup 6")

$ErrorActionPreference = 'Stop'
$version = '6.7.3'
$sha256 = '9c73c3bae7ed48d44112a0f48e66742c00090bdb5bef71d9d3c056c66e97b732'
$url = "https://github.com/jrsoftware/issrc/releases/download/is-$($version.Replace('.', '_'))/innosetup-$version.exe"

$folder = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid())
New-Item -ItemType Directory $folder | Out-Null
try {
    $file = Join-Path $folder "innosetup-$version.exe"
    Invoke-WebRequest $url -OutFile $file -UseBasicParsing
    if ((Get-FileHash $file -Algorithm SHA256).Hash -ne $sha256) { throw 'The checksum of Inno Setup does not match.' }
    $process = Start-Process $file -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/DIR=`"$Destination`"" -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "The setup failed with exit code $($process.ExitCode)." }
}
finally {
    Remove-Item $folder -Recurse -Force
}
