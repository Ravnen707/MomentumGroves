param([Parameter(Mandatory)][ValidateSet('Reserve','Publish')][string]$Action)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/../MobileUpdates/build-number.ps1"
. "$PSScriptRoot/../Releases/version.ps1"
. "$PSScriptRoot/../Releases/target.ps1"
. "$PSScriptRoot/release-history.ps1"
$url = "https://api.github.com/$api/releases"
$headers = @{ Authorization = "Bearer $env:GH_TOKEN" }

function Assert-WebAsset($Release, [string]$Version, [long]$AssetId = 0) {
    if ($Release.assets.Count -ne 1) { throw 'Expected exactly one Web asset.' }
    $file = $Release.assets[0]
    if ([long]$file.id -le 0 -or $file.url -cne "$url/assets/$($file.id)" -or $file.state -cne 'uploaded' -or
        $file.name -cne "MomentumGroves-Web-$Version-win-x64.zip" -or [long]$file.size -le 0 -or [long]$file.size -gt 512MB -or
        $file.digest -cnotmatch '\Asha256:[a-f0-9A-F]{64}\z' -or
        ($AssetId -and ($file.id -ne $AssetId -or $file.size -ne $size -or $file.digest -cne $digest))) {
        throw 'Unexpected Web asset or SHA-256 digest.'
    }
}

function Assert-WebRelease($Release, [bool]$Draft) {
    if ($Release.id -ne $id -or $Release.draft -isnot [bool] -or $Release.draft -ne $Draft -or
        $Release.prerelease -isnot [bool] -or $Release.prerelease -or $Release.tag_name -cne $tag -or
        $Release.target_commitish -cne $env:RELEASE_SHA -or (!$Draft -and !$Release.published_at)) {
        throw 'Unexpected Web release metadata.'
    }
}

function Confirm-MobileLatest {
    try {
        Assert-MobileLatest $env:MOBILE_IDENTITY
    } catch {
        # Never overwrite an unrelated latest or change it on an ambiguous read.
        if ((Get-MobileMetadata 'releases/latest').id -eq $id) {
            $previous = $env:MOBILE_IDENTITY.Split('/')[0]
            if ((Get-MobileIdentity (Get-MobileMetadata "releases/$previous")) -ceq $env:MOBILE_IDENTITY) {
                Invoke-RestMethod -Method Patch -Uri "$url/$previous" -Headers $headers -ContentType application/json -Body '{"make_latest":"true"}' | Out-Null
                Assert-MobileLatest $env:MOBILE_IDENTITY
            }
        }
        throw 'Latest verification failed. Halt and reconcile Mobile before continuing.'
    }
}

Assert-ReleaseTarget
if ($env:WEB_INCREMENT -cnotin @('patch','minor','major')) { throw 'Invalid Web increment.' }
if ($Action -eq 'Reserve') {
    $plan = Get-WebPlan
    $version = $plan.Version
    Write-Host "Reserving Web $version at $env:RELEASE_SHA with Mobile $($plan.Mobile)"
    New-MobileTag "web-build-version-$version" $env:RELEASE_SHA
    Add-Content $env:GITHUB_ENV -Value @("WEB_VERSION=$version", "MOBILE_IDENTITY=$($plan.Mobile)")
    return
}

$version = $env:WEB_VERSION
Assert-WebVersion $version
$tag = Get-WebTag $version
$name = "MomentumGroves-Web-$version-win-x64.zip"
$zip = Get-Item -LiteralPath $env:WEB_ZIP
$size = $zip.Length
$digest = 'sha256:' + (Get-FileHash -LiteralPath $zip.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
if ($zip.Name -cne $name -or $size -le 0 -or $size -gt 512MB -or $digest -cne $env:WEB_DIGEST) {
    throw 'Archive changed after validation.'
}
$null = Get-WebPlan -Reserved $version
$body = @{ tag_name=$tag; target_commitish=$env:RELEASE_SHA; name="MomentumGroves Web $version"; draft=$true; prerelease=$false; make_latest='false' }
$draft = Invoke-RestMethod -Method Post -Uri $url -Headers $headers -ContentType application/json -Body ($body | ConvertTo-Json)
$id = [long]$draft.id
if ($id -le 0) { throw 'Missing Web draft ID.' }
Write-Host "Web draft $id for $tag at $env:RELEASE_SHA, $size bytes, $digest"
Assert-WebRelease $draft $true
$upload = "https://uploads.github.com/$api/releases/$id/assets?name=$name"
$asset = Invoke-RestMethod -Method Post -Uri $upload -Headers $headers -InFile $zip.FullName -ContentType application/zip
if ([long]$asset.id -le 0) { throw 'Missing upload ID.' }
Assert-ReleaseTarget
$null = Get-WebPlan -Reserved $version -DraftId $id
$check = Get-MobileMetadata "releases/$id"
Assert-WebRelease $check $true
Assert-WebAsset $check $version $asset.id

try {
    $published = Invoke-RestMethod -Method Patch -Uri "$url/$id" -Headers $headers -ContentType application/json -Body '{"draft":false,"make_latest":"false"}'
} finally {
    Confirm-MobileLatest
}
Assert-WebRelease $published $false
Assert-WebAsset $published $version $asset.id
$ref = Get-MobileMetadata "git/ref/tags/$tag"
if ($ref.object.type -cne 'commit' -or $ref.object.sha -cne $env:RELEASE_SHA) { throw 'Published tag mismatch.' }
Write-Host "Published $tag without changing Mobile latest."
