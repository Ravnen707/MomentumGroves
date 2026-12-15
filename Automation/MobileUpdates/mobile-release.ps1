param([Parameter(Mandatory)][ValidateSet('Reserve','Publish')][string]$Action)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\build-number.ps1"
. "$PSScriptRoot\apk-identity.ps1"
. "$PSScriptRoot\..\Releases\version.ps1"

function Assert-ReleaseTarget {
    if ($env:GITHUB_REF -cne 'refs/heads/main' -or $env:GITHUB_REPOSITORY -cne $mobileRepo -or
        $env:RELEASE_SHA -cnotmatch '\A[a-f0-9]{40}\z' -or (git rev-parse HEAD) -cne $env:RELEASE_SHA) {
        throw 'Invalid Mobile production checkout.'
    }
    $main = (Get-MobileMetadata 'git/ref/heads/main').object.sha
    if ($env:GITHUB_EVENT_NAME -ceq 'pull_request') {
        if ($main -cne $env:RELEASE_SHA) {
            $comparison = Get-MobileMetadata "compare/$($env:RELEASE_SHA)...$main"
            if ($comparison.status -cne 'ahead' -or $comparison.merge_base_commit.sha -cne $env:RELEASE_SHA) {
                throw 'Production merge no longer belongs to main.'
            }
        }
    } elseif ($env:GITHUB_EVENT_NAME -cne 'workflow_dispatch' -or $main -cne $env:RELEASE_SHA -or $main -cne $env:GITHUB_SHA) {
        throw 'Dispatch again from the current main commit.'
    }
}

Assert-ReleaseTarget
if ($Action -eq 'Reserve') {
    $project = [xml](Get-Content Mobile/MomentumGroves.Mobile.csproj -Raw)
    $current = $project.SelectSingleNode('/Project/PropertyGroup/ApplicationVersion').InnerText
    if ($current -notmatch '^[1-9][0-9]*$') { throw 'Invalid project build.' }
    $history = Get-MobileHistory -ForRelease
    $version = Get-NextReleaseVersion $history.Versions $env:MOBILE_INCREMENT
    $number = New-MobileReservation -Floor $current -History $history -Sha $env:RELEASE_SHA
    # The protected display reservation doubles as the merge claim under mobile-production concurrency.
    New-MobileTag "mobile-build-version-$version" $env:RELEASE_SHA
    Add-Content -LiteralPath $env:GITHUB_ENV -Value @("DISPLAY_VERSION=$version", "BUILD_NUMBER=$number")
    return
}

$version = $env:DISPLAY_VERSION
if ($version -notmatch '\A[0-9]+\.[0-9]+\z' -or $env:BUILD_NUMBER -notmatch '\A[1-9][0-9]{0,9}\z') {
    throw 'Invalid Mobile reservation.'
}
$tag = "v$version"
$number = [long]$env:BUILD_NUMBER
$tools = "$env:ANDROID_HOME\build-tools\36.0.0"
$package = 'dk.momentumgroves.privatefood'
$apk = (Resolve-Path "Mobile\bin\Release\net10.0-android\$package-Signed.apk").Path
$identity = Read-ApkIdentity $apk
Assert-PublicMarker $apk
if ($identity.Build -ne $number -or $identity.Version -cne $version -or
    $identity.Certificate -ne $env:ANDROID_CERTIFICATE_SHA256) { throw 'Unexpected production APK.' }

function Assert-Reservation([long]$DraftId = 0) {
    $history = Get-MobileHistory -ForRelease -Candidate $number -ReservedVersion $version -DraftId $DraftId
    if ($history.Build -ne $number -or (Get-NextReleaseVersion $history.Versions $env:MOBILE_INCREMENT) -cne $version -or
        (Get-MobileMetadata "git/ref/tags/mobile-build-version-$version").object.sha -cne $env:RELEASE_SHA -or
        (Get-MobileMetadata "git/ref/tags/mobile-build-$number").object.sha -cne $env:RELEASE_SHA) {
        throw 'Stale or missing reservation. Reserve a newer build.'
    }
}
Assert-Reservation
$name = "MomentumGroves-Public-$number.apk"
$size = (Get-Item -LiteralPath $apk).Length
$digest = 'sha256:' + (Get-FileHash -LiteralPath $apk -Algorithm SHA256).Hash.ToLowerInvariant()
$headers = @{ Authorization = "Bearer $env:GH_TOKEN" }
$url = "https://api.github.com/$api/releases"
$body = @{ tag_name=$tag; target_commitish=$env:RELEASE_SHA; name="MomentumGroves $tag"; draft=$true; prerelease=$false }
$draft = Invoke-RestMethod -Method Post -Uri $url -Headers $headers -ContentType application/json -Body ($body | ConvertTo-Json)
$id = [long]$draft.id
if ($id -le 0 -or !$draft.draft -or $draft.tag_name -cne $tag) { throw 'Unexpected release draft.' }
$upload = "https://uploads.github.com/$api/releases/$id/assets?name=$name"
$asset = Invoke-RestMethod -Method Post -Uri $upload -Headers $headers -InFile $apk -ContentType application/vnd.android.package-archive
$check = Get-MobileMetadata "releases/$id"
$file = $check.assets[0]
if (!$check.draft -or $check.prerelease -or $check.tag_name -cne $tag -or
    $check.target_commitish -cne $env:RELEASE_SHA -or $check.assets.Count -ne 1 -or
    $file.id -le 0 -or $file.id -ne $asset.id -or $file.url -cne "$url/assets/$($file.id)" -or
    $file.state -cne 'uploaded' -or $file.name -cne $name -or $file.size -ne $size -or
    $file.digest -cne $digest) { throw 'Draft or uploaded APK failed validation.' }

Assert-ReleaseTarget
Assert-Reservation -DraftId $id
$published = Invoke-RestMethod -Method Patch -Uri "$url/$id" -Headers $headers -ContentType application/json -Body '{"draft":false,"make_latest":"true"}'
if ($published.draft -or $published.prerelease -or (Get-MobileMetadata 'releases/latest').id -ne $id) {
    throw 'Check release state manually before retrying.'
}
Write-Host "Published $tag build $number."
