# Sourced by the other scripts. Uses ./.dotnet when present, otherwise the SDK on PATH.
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 AVALONIA_TELEMETRY_OPTOUT=1
if [ -x "$root/.dotnet/dotnet" ]; then
  export DOTNET_ROOT="$root/.dotnet"
  export PATH="$root/.dotnet:$PATH"
fi
cd "$root"
