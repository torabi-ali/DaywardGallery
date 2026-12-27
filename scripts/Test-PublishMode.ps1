param(
    [Parameter(Mandatory)] [string] $Executable,
    [switch] $SourceBuild
)

$ErrorActionPreference = 'Stop'
$executablePath = (Resolve-Path -LiteralPath $Executable).Path
$environment = $env:DOTNET_ENVIRONMENT
$extractionBase = $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR
$directory = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
try {
    $env:DOTNET_ENVIRONMENT = 'Development'
    function Test-ExecutableMode([string] $Path, [int] $Expected) {
        $process = Start-Process -FilePath $Path -ArgumentList '--verify-publish' -WindowStyle Hidden -PassThru -Wait
        if ($process.ExitCode -ne $Expected) {
            throw "$Path returned $($process.ExitCode), expected $Expected."
        }
        Write-Host "Verified $Path"
    }

    if ($SourceBuild) {
        Test-ExecutableMode $executablePath 1
        return
    }

    New-Item -ItemType Directory -Path $directory | Out-Null
    # Measure a cold launch without reusing the installed app's extraction cache.
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $directory 'extracted'
    foreach ($name in 'DaywardGallery.exe', 'DaywardGallery-update.exe', 'DaywardGallery-maintenance.exe') {
        $copy = Join-Path $directory $name
        Copy-Item -LiteralPath $executablePath -Destination $copy
        Test-ExecutableMode $copy 0
        if ($name -eq 'DaywardGallery.exe') {
            $files = Get-ChildItem -LiteralPath $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR -Recurse -File
            $assembly = $files | Where-Object Name -eq 'DaywardGallery.dll'
            if (-not (Test-Path -LiteralPath (Join-Path $assembly.DirectoryName 'Microsoft.WinUI.dll') -PathType Leaf)) {
                throw 'The published app cannot start without Microsoft.WinUI.dll.'
            }
            dotnet run --file "$PSScriptRoot/VerifyReadyToRun.cs" -- $assembly.FullName
            if ($LASTEXITCODE -ne 0) { throw 'ReadyToRun verification failed.' }
            $bytes = ($files | Measure-Object -Property Length -Sum).Sum
            Write-Host "Bundle bytes: $((Get-Item -LiteralPath $copy).Length). Extracted bytes: $bytes."
        }
    }
}
finally {
    $env:DOTNET_ENVIRONMENT = $environment
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $extractionBase
    if (Test-Path -LiteralPath $directory) {
        Remove-Item -LiteralPath $directory -Recurse -Force
    }
}
