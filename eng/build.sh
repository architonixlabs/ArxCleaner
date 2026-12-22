#!/usr/bin/env bash
# Builds everything. Warnings are errors.
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/env.sh"
dotnet build ArxCleaner.slnx -c "${CONFIGURATION:-Release}" "$@"
