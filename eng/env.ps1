# Dot-sourced by the other scripts. Uses .\.dotnet when present, otherwise the SDK on PATH.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
if (Test-Path "$root/.dotnet/dotnet.exe") {
    $env:DOTNET_ROOT = "$root/.dotnet"
    $env:PATH = "$root/.dotnet;$env:PATH"
}
