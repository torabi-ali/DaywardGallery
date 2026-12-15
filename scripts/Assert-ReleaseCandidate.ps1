param(
    [Parameter(Mandatory)]
    [string] $Tag,

    [Parameter(Mandatory)]
    [AllowEmptyCollection()]
    [object[]] $Releases
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

$commit = git rev-parse --verify "refs/tags/${Tag}^{commit}"
if ($LASTEXITCODE -ne 0) { throw "Cannot resolve release tag $Tag." }
$head = git rev-parse --verify HEAD
if ($LASTEXITCODE -ne 0 -or $commit -cne $head) {
    throw "Release tag $Tag does not point to the checked-out commit."
}
git merge-base --is-ancestor $commit refs/remotes/origin/main
if ($LASTEXITCODE -ne 0) {
    throw "Cannot confirm that $Tag ($commit) is on origin/main."
}

$candidate = [version] $Tag.Substring(1)
foreach ($release in $Releases) {
    if ($release.draft -or $release.prerelease) { continue }
    if ($release.tag_name -cnotmatch '^v([0-9]+\.[0-9]+\.[0-9]+)$') { continue }

    # A retry can verify the same published tag without promoting it again.
    if ($release.tag_name -cne $Tag -and [version] $Matches[1] -ge $candidate) {
        throw "Cannot publish $Tag because stable release $($release.tag_name) already exists."
    }
}
