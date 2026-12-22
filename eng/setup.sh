#!/usr/bin/env bash
# Installs the pinned .NET SDK into ./.dotnet (project-local, no elevation),
# verifying the archive against the SHA-512 committed in eng/dotnet-sdk.sha512.
# If a suitable SDK is already on PATH, nothing is downloaded.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
version="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' "$root/global.json")"

if [ -x "$root/.dotnet/dotnet" ] && "$root/.dotnet/dotnet" --list-sdks | grep -q "^$version "; then
  echo "SDK $version already installed in .dotnet"
elif command -v dotnet >/dev/null && (cd "$root" && dotnet --version >/dev/null 2>&1); then
  echo "Using SDK on PATH: $(cd "$root" && dotnet --version)"
else
  case "$(uname -s)" in Linux) os=linux ;; Darwin) os=osx ;; *) echo "Unsupported OS; on Windows run eng/setup.ps1" >&2; exit 1 ;; esac
  case "$(uname -m)" in x86_64) arch=x64 ;; arm64|aarch64) arch=arm64 ;; *) echo "Unsupported CPU $(uname -m)" >&2; exit 1 ;; esac
  file="dotnet-sdk-$version-$os-$arch.tar.gz"
  expected="$(awk -v f="$file" '$2 == f { print $1 }' "$root/eng/dotnet-sdk.sha512")"
  [ -n "$expected" ] || { echo "No committed hash for $file" >&2; exit 1; }
  tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
  echo "Downloading $file"
  curl -fsSL --retry 3 "https://builds.dotnet.microsoft.com/dotnet/Sdk/$version/$file" -o "$tmp/$file"
  if command -v sha512sum >/dev/null; then actual="$(sha512sum "$tmp/$file")"; else actual="$(shasum -a 512 "$tmp/$file")"; fi
  [ "${actual%% *}" = "$expected" ] || { echo "SHA-512 mismatch for $file; refusing to install" >&2; exit 1; }
  mkdir -p "$root/.dotnet"
  tar -xzf "$tmp/$file" -C "$root/.dotnet"
  echo "Installed SDK $version in .dotnet"
fi
echo "Next: ./eng/build.sh"
