#!/usr/bin/env bash
# Builds once, then runs both test projects at the same time.
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/env.sh"
dotnet build ArxCleaner.slnx -c Release -v quiet
mkdir -p artifacts
pids=()
for project in ArxCleaner.Tests ArxCleaner.Desktop.Tests; do
  dotnet test "tests/$project" -c Release --no-build --logger "console;verbosity=normal" >"artifacts/$project.log" 2>&1 &
  pids+=($!)
done
status=0
for pid in "${pids[@]}"; do wait "$pid" || status=1; done
# Skipped tests are listed with their reason, never counted as passed.
for project in ArxCleaner.Tests ArxCleaner.Desktop.Tests; do
  echo "== $project"
  if grep -qE '^Test Run Successful' "artifacts/$project.log"; then grep -E '^\s+Skipped |^(Total tests|\s+(Passed|Failed|Skipped):)' "artifacts/$project.log"
  else cat "artifacts/$project.log"; fi
done
exit $status
