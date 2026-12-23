# Runs the command line from source: ./eng/arxcleaner.ps1 demo --goal 20GiB
. "$PSScriptRoot/env.ps1"
$log = dotnet build "$root/src/ArxCleaner.Cli" -c Release -v quiet --nologo
if ($LASTEXITCODE -ne 0) { $log | Out-Host; exit 1 }
dotnet "$root/src/ArxCleaner.Cli/bin/Release/net10.0/arxcleaner.dll" @args
exit $LASTEXITCODE
