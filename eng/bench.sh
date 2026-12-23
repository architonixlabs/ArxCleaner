#!/usr/bin/env bash
# Benchmarks a scan of a synthetic tree: ./eng/bench.sh 100000
# Prints a first and a repeated scan. For a true cold run, see docs/performance.md.
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/env.sh"
count="${1:-10000}"
dotnet build bench/ArxCleaner.Benchmarks -c Release -v quiet >/dev/null
run=(dotnet bench/ArxCleaner.Benchmarks/bin/Release/net10.0/ArxCleaner.Benchmarks.dll)
parent="$(mktemp -d)"
trap 'rm -rf "$parent"' EXIT
"${run[@]}" create "$parent/tree" "$count"
if [ -n "${BENCH_BEFORE_COLD:-}" ]; then sync; eval "$BENCH_BEFORE_COLD"; echo "cold:"; else echo "first:"; fi
"${run[@]}" scan "$parent/tree"
echo "warm:"
"${run[@]}" scan "$parent/tree"
