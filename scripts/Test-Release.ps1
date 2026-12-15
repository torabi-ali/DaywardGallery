[CmdletBinding(DefaultParameterSetName = 'Tag')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Tag')]
    [Parameter(ParameterSetName = 'Installer')]
    [ValidateNotNullOrEmpty()]
    [string] $Tag,

    [Parameter(Mandatory, ParameterSetName = 'Installer')]
    [ValidateNotNullOrEmpty()]
    [string] $InstallerPath
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../src/DaywardGallery.csproj'
$metadata = dotnet msbuild $project -nologo -p:Configuration=Release `
    '-getProperty:Product,Company,AssemblyTitle,Copyright,Version'
if ($LASTEXITCODE -ne 0) { throw "MSBuild could not read the project metadata." }

$properties = ($metadata | ConvertFrom-Json).Properties
$projectTag = "v$($properties.Version)"
if ($Tag -and ($Tag -cnotmatch '\Av(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}\z' -or $Tag -cne $projectTag)) {
    throw "Release tag '$Tag' must match the three-part project version '$projectTag'."
}
if ($Tag) { Write-Host "Verified release tag $Tag against the project version." }
if (!$InstallerPath) { return }

Write-Host "Checking executable metadata against project version $projectTag."
$version = (Get-Item -LiteralPath $InstallerPath).VersionInfo
$fileTag = "v$($version.FileMajorPart).$($version.FileMinorPart).$($version.FileBuildPart)"
if ($fileTag -cne $projectTag) {
    throw "Executable version '$fileTag' must match project version '$projectTag'."
}

$expected = @{
    ProductName = $properties.Product
    CompanyName = $properties.Company
    FileDescription = $properties.AssemblyTitle
    LegalCopyright = $properties.Copyright
    FileVersion = "$($properties.Version).0"
    ProductVersion = $properties.Version
}
foreach ($field in $expected.Keys) {
    if (!$expected[$field] -or $version.$field -cne $expected[$field]) {
        throw "Executable $field is '$($version.$field)'. Expected '$($expected[$field])'."
    }
}
