#Requires -Version 7.4
param(
    [Parameter(Mandatory)]
    [string] $Repository,

    [Parameter(Mandatory)]
    [ValidatePattern('^v[0-9]+\.[0-9]+\.[0-9]+$')]
    [string] $Tag,

    [Parameter(Mandatory)]
    [string] $InstallerPath
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$env:GH_TOKEN) { throw 'Set GH_TOKEN to publish a GitHub release.' }

$file = Get-Item -LiteralPath $InstallerPath
if ($file.Length -eq 0) { throw 'The installer is empty.' }
$digest = 'sha256:' + (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
$title = "Dayward Gallery $Tag"
$notesPath = Join-Path $PSScriptRoot "../docs/release-notes/$($Tag.Substring(1)).md"
$body = (Get-Content -LiteralPath $notesPath -Encoding utf8) -join "`n"
if ([string]::IsNullOrWhiteSpace($body)) { throw "Release notes for $Tag are empty." }

Write-Host "Checking $Repository releases for $Tag."
$allReleases = @(gh api --paginate "repos/$Repository/releases?per_page=100" --jq '.[] | @json' |
    ForEach-Object { ConvertFrom-Json $_ })
& "$PSScriptRoot/Assert-ReleaseCandidate.ps1" -Tag $Tag -Releases $allReleases
Write-Host "Verified $Tag against HEAD, origin/main and existing stable releases."
$releases = @($allReleases | Where-Object tag_name -CEQ $Tag)
$published = $releases | Where-Object { !$_.draft }
if ($published) {
    $release = $published
} elseif ($releases.Count -eq 1) {
    $release = $releases[0]
} elseif ($releases.Count -eq 0) {
    Write-Host "Creating a draft release for $Tag."
    $release = gh api -X POST "repos/$Repository/releases" -f "tag_name=$Tag" -f "name=$title" `
        -F draft=true -f "body=$body" |
        ConvertFrom-Json
} else {
    throw "Multiple drafts exist for $Tag. Review them before retrying."
}

if ($release.prerelease) { throw "Release $($release.id) is marked as a prerelease." }
if ($release.name -cne $title -or $release.body -cne $body) {
    throw "Release $($release.id) title or notes differ from the tagged release."
}
$endpoint = "repos/$Repository/releases/$($release.id)"
Write-Host "Checking release $($release.id) for $Tag (draft=$($release.draft))."
$name = $file.Name
if ($release.assets.Count -gt 1 -or ($release.assets.Count -eq 1 -and $release.assets[0].name -cne $name)) {
    throw "Release $($release.id): expected only $name. Found $($release.assets.name -join ', ')."
}
if ($release.assets.Count -eq 0) {
    Write-Host "Uploading $name ($($file.Length) bytes)."
    $headers = @{ Authorization = "Bearer $env:GH_TOKEN" }
    Invoke-RestMethod -Method Post -Uri "https://uploads.github.com/$endpoint/assets?name=$name" `
        -Headers $headers -ContentType 'application/octet-stream' -InFile $file.FullName | Out-Null
} else {
    Write-Host "Found $name on the release. Skipping upload."
}
$release = gh api $endpoint | ConvertFrom-Json
$asset = $release.assets | Select-Object -First 1
if ($release.assets.Count -ne 1 -or $asset.name -cne $name -or $asset.state -ne 'uploaded' -or
    $asset.size -ne $file.Length -or $asset.digest -cne $digest) {
    throw ("Release $($release.id): expected one uploaded $name, $($file.Length) bytes, $digest. " +
        "Found $($release.assets.Count) assets. First asset: $($asset.name), " +
        "state=$($asset.state), $($asset.size) bytes, digest=$($asset.digest).")
}
Write-Host "Verified $name ($($file.Length) bytes, $digest)."
if ($release.draft) {
    Write-Host "Publishing $Tag as the latest stable release."
    gh api -X PATCH $endpoint -F draft=false -f make_latest=true --silent
    Write-Host "Published $Tag to $Repository."
} else {
    Write-Host "$Tag is already published. Left the latest release unchanged."
}
