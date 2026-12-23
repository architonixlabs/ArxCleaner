# Builds everything. Warnings are errors.
. "$PSScriptRoot/env.ps1"
dotnet build "$root/ArxCleaner.slnx" -c Release @args
exit $LASTEXITCODE
