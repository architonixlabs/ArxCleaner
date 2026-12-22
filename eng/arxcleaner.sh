#!/usr/bin/env bash
# Runs the command line from source: ./eng/arxcleaner.sh demo --goal 20GiB
set -euo pipefail
caller="$PWD"
source "$(dirname "${BASH_SOURCE[0]}")/env.sh"
log="$(dotnet build src/ArxCleaner.Cli -c Release -v quiet --nologo 2>&1)" || { echo "$log" >&2; exit 1; }
cd "$caller"
exec dotnet "$root/src/ArxCleaner.Cli/bin/Release/net10.0/arxcleaner.dll" "$@"
