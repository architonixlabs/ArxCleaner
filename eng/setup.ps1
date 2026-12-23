# Installs the pinned .NET SDK into .\.dotnet (project-local, no elevation),
# verifying the archive against the SHA-512 committed in eng/dotnet-sdk.sha512.
# If a suitable SDK is already on PATH, nothing is downloaded.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $PSScriptRoot
$version = (Get-Content "$root/global.json" -Raw | ConvertFrom-Json).sdk.version
$local = Join-Path $root '.dotnet'

function Test-PathSdk {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { return $false }
    Push-Location $root
    try { $ErrorActionPreference = 'Continue'; & dotnet --version *> $null; return $LASTEXITCODE -eq 0 } finally { Pop-Location }
}

if (Test-Path "$local/sdk/$version") { Write-Host "SDK $version already installed in .dotnet" }
elseif (Test-PathSdk) { Write-Host 'Using the SDK on PATH' }
else {
    $arch = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'x64' }
    $file = "dotnet-sdk-$version-win-$arch.zip"
    $line = Get-Content "$PSScriptRoot/dotnet-sdk.sha512" | Where-Object { $_.EndsWith("  $file") }
    if (-not $line) { throw "No committed hash for $file" }
    $expected = $line.Split(' ')[0]
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid())
    New-Item -ItemType Directory $tmp | Out-Null
    try {
        Write-Host "Downloading $file"
        Invoke-WebRequest "https://builds.dotnet.microsoft.com/dotnet/Sdk/$version/$file" -OutFile "$tmp/$file" -UseBasicParsing
        $actual = (Get-FileHash "$tmp/$file" -Algorithm SHA512).Hash
        if ($actual -ne $expected) { throw "SHA-512 mismatch for $file; refusing to install" }
        Expand-Archive "$tmp/$file" -DestinationPath $local -Force
        Write-Host "Installed SDK $version in .dotnet"
    } finally { Remove-Item $tmp -Recurse -Force }
}
Write-Host 'Next: ./eng/build.ps1'
