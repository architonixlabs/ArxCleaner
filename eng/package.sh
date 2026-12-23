#!/usr/bin/env bash
# Builds a portable, self-contained archive with the desktop app and command line sharing one engine.
# Usage: ./eng/package.sh [win-x64|linux-x64|osx-arm64]   Output: artifacts/packages
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/env.sh"
case "$(uname -s)" in Darwin) default=osx-arm64 ;; Linux) default=linux-x64 ;; *) default=win-x64 ;; esac
rid="${1:-$default}"
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)"
name="arxcleaner-$version-$rid"
stage="artifacts/stage/$name"
rm -rf "$stage"
mkdir -p "$stage" artifacts/packages
for project in ArxCleaner.Cli ArxCleaner.Desktop; do
  dotnet publish "src/$project" -c Release -r "$rid" --self-contained true -p:DebugType=none -p:DebugSymbols=false -v quiet --nologo -o "$stage"
done
cp LICENSE NOTICE THIRD-PARTY-NOTICES.md docs/INSTALL.md "$stage/"
cd artifacts/stage
if [ "$rid" = win-x64 ]; then
  file="$name.zip"
  rm -f "../packages/$file"
  if command -v zip >/dev/null; then zip -qr "../packages/$file" "$name"
  else powershell -NoProfile -Command "Compress-Archive -Path '$name' -DestinationPath '../packages/$file'"; fi
else
  file="$name.tar.gz"
  tar -czf "../packages/$file" "$name"
fi
cd ../packages
if command -v sha256sum >/dev/null; then sha256sum "$file"; else shasum -a 256 "$file"; fi > "$file.sha256"
echo "artifacts/packages/$file"
