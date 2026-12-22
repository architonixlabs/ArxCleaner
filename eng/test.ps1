# Builds, then runs both test projects.
. "$PSScriptRoot/env.ps1"
dotnet build "$root/ArxCleaner.slnx" -c Release -v quiet
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$failed = 0
foreach ($project in 'ArxCleaner.Tests', 'ArxCleaner.Desktop.Tests') {
    dotnet test "$root/tests/$project" -c Release --no-build
    if ($LASTEXITCODE -ne 0) { $failed = 1 }
}
exit $failed
