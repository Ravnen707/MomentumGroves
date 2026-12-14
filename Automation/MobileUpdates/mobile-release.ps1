param([Parameter(Mandatory)][ValidateSet('Reserve','Publish')][string]$Action)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\build-number.ps1"
. "$PSScriptRoot\apk-identity.ps1"

$version = $env:DISPLAY_VERSION
if ($version.Length -gt 64 -or $version -notmatch '\A[0-9]+(\.[0-9]+){1,3}\z') {
    throw 'Expected two to four numeric version components.'
}
$tag = "v$version"
function Assert-ReleaseTarget {
    if ((Get-MobileMetadata 'git/ref/heads/main').object.sha -cne $env:GITHUB_SHA) {
        throw 'Dispatch again from the current main commit.'
    }
    $refs = @(Get-MobileMetadata "git/matching-refs/tags/$tag")
    if ($refs.ref -contains "refs/tags/$tag") { throw 'Version tag already exists.' }
}

Assert-ReleaseTarget
if ($Action -eq 'Reserve') {
    if ($env:BUILD_FLOOR -notmatch '\A[0-9]{1,10}\z') { throw 'Invalid build floor.' }
    $tags = & gh api --paginate "$api/releases?per_page=100" --jq '.[].tag_name'
    if ($LASTEXITCODE -or $tags -contains $tag) { throw 'Release lookup failed or version already used.' }
    $project = [xml](Get-Content Mobile/MomentumGroves.Mobile.csproj -Raw)
    $current = $project.SelectSingleNode('/Project/PropertyGroup/ApplicationVersion').InnerText
    if ($current -notmatch '^[1-9][0-9]*$') { throw 'Invalid project build.' }
    $number = New-MobileReservation ([Math]::Max([long]$current, [long]$env:BUILD_FLOOR))
    Add-Content -LiteralPath $env:GITHUB_ENV -Value "BUILD_NUMBER=$number"
    return
}

$number = [long]$env:BUILD_NUMBER
$tools = "$env:ANDROID_HOME\build-tools\36.0.0"
$package = 'dk.momentumgroves.privatefood'
$apk = (Resolve-Path "Mobile\bin\Release\net10.0-android\$package-Signed.apk").Path
$identity = Read-ApkIdentity $apk
Assert-PublicMarker $apk
if ($identity.Build -ne $number -or $identity.Version -cne $version -or
    $identity.Certificate -ne $env:ANDROID_CERTIFICATE_SHA256) { throw 'Unexpected production APK.' }

function Assert-Reservation {
    if ((Get-MobileHighWater -Candidate $number) -ne $number -or
        (Get-MobileMetadata "git/ref/tags/mobile-build-$number").object.sha -cne $env:GITHUB_SHA) {
        throw 'Stale or missing reservation. Reserve a newer build.'
    }
}
Assert-Reservation
$name = "MomentumGroves-Public-$number.apk"
$size = (Get-Item -LiteralPath $apk).Length
$digest = 'sha256:' + (Get-FileHash -LiteralPath $apk -Algorithm SHA256).Hash.ToLowerInvariant()
$headers = @{ Authorization = "Bearer $env:GH_TOKEN" }
$url = "https://api.github.com/$api/releases"
$body = @{ tag_name=$tag; target_commitish=$env:GITHUB_SHA; name="MomentumGroves $tag"; draft=$true; prerelease=$false }
$draft = Invoke-RestMethod -Method Post -Uri $url -Headers $headers -ContentType application/json -Body ($body | ConvertTo-Json)
$id = [long]$draft.id
if ($id -le 0 -or !$draft.draft -or $draft.tag_name -cne $tag) { throw 'Unexpected release draft.' }
$upload = "https://uploads.github.com/$api/releases/$id/assets?name=$name"
$asset = Invoke-RestMethod -Method Post -Uri $upload -Headers $headers -InFile $apk -ContentType application/vnd.android.package-archive
$check = Get-MobileMetadata "releases/$id"
$file = $check.assets[0]
if (!$check.draft -or $check.prerelease -or $check.tag_name -cne $tag -or
    $check.target_commitish -cne $env:GITHUB_SHA -or $check.assets.Count -ne 1 -or
    $file.id -le 0 -or $file.id -ne $asset.id -or $file.url -cne "$url/assets/$($file.id)" -or
    $file.state -cne 'uploaded' -or $file.name -cne $name -or $file.size -ne $size -or
    $file.digest -cne $digest) { throw 'Draft or uploaded APK failed validation.' }

Assert-ReleaseTarget
Assert-Reservation
$published = Invoke-RestMethod -Method Patch -Uri "$url/$id" -Headers $headers -ContentType application/json -Body '{"draft":false,"make_latest":"true"}'
if ($published.draft -or $published.prerelease -or (Get-MobileMetadata 'releases/latest').id -ne $id) {
    throw 'Check release state manually before retrying.'
}
Write-Host "Published $tag build $number."
