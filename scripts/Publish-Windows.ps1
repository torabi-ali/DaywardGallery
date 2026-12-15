$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../src/DaywardGallery.csproj'
$output = Join-Path $PSScriptRoot '../artifacts/windows'
$installer = Join-Path $output 'DaywardGallery.exe'

dotnet publish $project -c Release -o $output --disable-build-servers -p:GenerateFullPaths=true
if ($LASTEXITCODE -ne 0) { throw "Windows publish failed with exit code $LASTEXITCODE." }

& "$PSScriptRoot/Test-Release.ps1" -InstallerPath $installer
Write-Host "Verified Windows x64 installer at $((Resolve-Path -LiteralPath $installer).Path)"
