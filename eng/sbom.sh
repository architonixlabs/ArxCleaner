#!/usr/bin/env bash
# Writes a CycloneDX bill of materials for the shipped projects.
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/env.sh"
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)"
mkdir -p artifacts/packages
dotnet tool restore >/dev/null
dotnet tool run dotnet-CycloneDX src/ArxCleaner.Desktop/ArxCleaner.Desktop.csproj --recursive --output artifacts/packages --filename "arxcleaner-$version.cdx.json" --output-format Json --set-name ArxCleaner --set-version "$version"
