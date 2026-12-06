# EVE MultiPreview: the local gate to run before tagging a release.
#
# It builds the Windows and Linux apps the way CI does (a warning fails the build) and then runs
# both test projects. Any failure stops it with a non-zero exit code. Run it from the repo root:
#
#   pwsh -File scripts/pre-release-check.ps1
#
# CI runs the same tests, but without Fixtures/real-configs (players' own files, local only and
# git-ignored). Here, on the owner's PC, those rows run too. If a test project is missing, this FAILS.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# Same exceptions as CI: NuGet's "known vulnerability" warnings (NU1901 to NU1904) stay warnings.
$warn = @('-warnaserror', '-warnnotaserror:NU1901;NU1902;NU1903;NU1904')
# Fresh build processes each run: an incremental WPF build here has lost its generated .g.cs files.
$fresh = @('--disable-build-servers', '-nodeReuse:false')

$testProjects = @(
    'tests/EveMultiPreview.Tests/EveMultiPreview.Tests.csproj',
    'tests/EveMultiPreview.Linux.Tests.csproj'
)
foreach ($p in $testProjects) {
    if (-not (Test-Path $p)) { throw "Test project missing: $p." }
}

function Invoke-Step([string]$name, [string[]]$dotnetArgs) {
    Write-Host "==> $name" -ForegroundColor Cyan
    & dotnet @dotnetArgs
    if ($LASTEXITCODE -ne 0) {
        Write-Host "FAILED: $name (exit $LASTEXITCODE)" -ForegroundColor Red
        exit $LASTEXITCODE
    }
}

Invoke-Step 'Build the app' (@('build', 'EveMultiPreview.csproj', '-c', 'Debug') + $warn + $fresh)
Invoke-Step 'Build the Linux app' (@('build', 'Linux/EveMultiPreview.Linux.csproj', '-c', 'Debug') + $warn + $fresh)
# LocalOnly tests run here (their files are on this PC). KnownFailing tests are bugs on main that are already
# known; they are skipped so this gate catches new failures, and listed so they are not forgotten.
foreach ($p in $testProjects) {
    Invoke-Step "Test $p" (@('test', $p, '-c', 'Debug', '--filter', 'Category!=KnownFailing') + $fresh)
}
$known = Get-ChildItem tests -Recurse -Filter *.cs | Select-String -Pattern 'Trait\("Category", "KnownFailing"\)'
if ($known) { Write-Host "Skipped $(@($known).Count) KnownFailing test(s): fix them before they pile up." -ForegroundColor Yellow }

Write-Host 'Pre-release check passed.' -ForegroundColor Green
exit 0
