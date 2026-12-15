param(
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$solution = Join-Path $PSScriptRoot '../DaywardGallery.slnx'

Write-Host "Building DaywardGallery.slnx ($Configuration)."
dotnet build $solution -c $Configuration
if ($LASTEXITCODE -ne 0) { throw "Solution build failed with exit code $LASTEXITCODE." }

Write-Host "Running tests against the $Configuration build."
dotnet test $solution -c $Configuration --no-build
if ($LASTEXITCODE -ne 0) { throw "Solution tests failed with exit code $LASTEXITCODE." }
