function Assert-WebVersion([string]$Version) {
    if ($Version -cnotmatch '\A(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})(?:\.[1-9][0-9]{0,4})?\z' -or
        [int]$Matches[1] -gt 65534 -or [int]$Matches[2] -gt 65534 -or ([version]$Version).Build -gt 65534 -or
        $Version -eq '0.0') {
        throw 'Invalid or exhausted production Web version.'
    }
}

function Get-WebTag([string]$Version) {
    Assert-WebVersion $Version
    # Older standalone clients abort the entire update check on three-part web-v tags.
    if (([version]$Version).Build -gt 0) { return "web-patch-$Version" }
    return "web-v$Version"
}

function Get-WebTagVersion([string]$Tag) {
    $number = $Tag -creplace '^web-(?:v|patch-)', ''
    if ((Get-WebTag $number) -cne $Tag) { throw "Noncanonical Web tag: $Tag" }
    return $number
}

function Assert-PublicationDate($Release) {
    if (!$Release.published_at -or [datetimeoffset]$Release.published_at -eq [datetimeoffset]::MinValue) {
        throw 'Missing or invalid publication date.'
    }
}

function Get-PublicApk($Release) {
    Assert-PublicationDate $Release
    $apk = @($Release.assets | Where-Object { $_.name -like '*.apk' })
    if ([long]$Release.id -le 0 -or $Release.draft -isnot [bool] -or $Release.draft -or
        $Release.prerelease -isnot [bool] -or $Release.prerelease -or
        $Release.tag_name.Length -gt 65 -or $Release.tag_name -cnotmatch '\Av[0-9]+(?:\.[0-9]+){1,3}\z' -or
        $apk.Count -ne 1 -or $apk[0].name -cnotmatch '\AMomentumGroves-Public-([1-9][0-9]{0,9})\.apk\z') {
        throw 'Expected a stable Mobile release with one Public APK.'
    }
    return @{ Build=[long]$Matches[1]; File=$apk[0] }
}

function Get-MobileIdentity($Release) {
    $apk = Get-PublicApk $Release
    $build = $apk.Build
    $file = $apk.File
    if ($build -gt 2100000000 -or [long]$file.id -le 0 -or $file.url -cne "$url/assets/$($file.id)" -or
        $file.state -cne 'uploaded' -or [long]$file.size -le 0 -or [long]$file.size -gt [int]::MaxValue -or
        $file.digest -cnotmatch '\Asha256:[a-fA-F0-9]{64}\z') {
        throw 'Invalid Mobile APK metadata.'
    }
    return "$($Release.id)/$($Release.tag_name)/$build/$($file.id)/$($file.size)/$($file.digest)"
}

function Assert-MobileLatest([string]$Expected) {
    $latest = Get-MobileMetadata 'releases/latest'
    $public = Invoke-RestMethod -Uri "$url/latest" -MaximumRedirection 0 -Headers @{ 'Cache-Control'='no-cache' }
    if ((Get-MobileIdentity $latest) -cne $Expected -or (Get-MobileIdentity $public) -cne $Expected) {
        throw 'Mobile latest changed. Stop releases and reconcile latest.'
    }
}

function Get-WebPlan([string]$Reserved, [long]$DraftId = 0) {
    $versions = [Collections.Generic.List[string]]::new()
    $refs = @{}
    $reservation = "web-build-version-$Reserved"
    $claimed = $false
    $entries = @(Get-MobileList 'git/matching-refs/tags/web-v')
    $entries += @(Get-MobileList 'git/matching-refs/tags/web-patch-')
    $entries += @(Get-MobileList 'git/matching-refs/tags/web-build-version-')
    foreach ($entry in $entries) {
        if ($entry.object.type -cne 'commit' -or $entry.object.sha -cnotmatch '\A[a-f0-9]{40}\z' -or
            $entry.ref -cnotmatch '\Arefs/tags/(web-(?:build-version-|patch-|v)(.+))\z') {
            throw 'Unexpected Web tag or reservation.'
        }
        $name = $Matches[1]
        $value = $Matches[2]
        if ($name.StartsWith('web-build-version-')) { Assert-WebVersion $value }
        else { $value = Get-WebTagVersion $name }
        $refs.Add($name, $entry.object.sha)
        if ($Reserved -and $name -ceq $reservation) { continue }
        if ($DraftId -and $name -ceq (Get-WebTag $Reserved) -and $entry.object.sha -ceq $env:RELEASE_SHA) { continue }
        if ($name.StartsWith('web-build-version-') -and $entry.object.sha -ceq $env:RELEASE_SHA) { $claimed = $true }
        $versions.Add($value)
    }
    # Cross-check the REST listing against Git's independent, public ref advertisement.
    $remote = @(git ls-remote --refs "https://github.com/$mobileRepo.git" 'refs/tags/web-v*' 'refs/tags/web-patch-*' 'refs/tags/web-build-version-*')
    if ($LASTEXITCODE -or $remote.Count -ne $refs.Count) { throw 'Incomplete Web reservation history.' }
    foreach ($line in $remote) {
        if ($line -cnotmatch '\A([a-f0-9]{40})\trefs/tags/(web-.+)\z' -or $refs[$Matches[2]] -cne $Matches[1]) {
            throw 'Inconsistent Web reference history.'
        }
    }
    if ($claimed -and ($env:GITHUB_EVENT_NAME -ceq 'push' -or [int]$env:GITHUB_RUN_ATTEMPT -gt 1)) {
        throw 'Web already reserved for this commit. Inspect releases before a new dispatch.'
    }

    $seen = @{}
    $draftFound = $false
    $expectedRelease = Get-MobileMetadata 'releases/latest'
    $mobile = Get-MobileIdentity $expectedRelease
    $latestBuild = (Get-PublicApk $expectedRelease).Build
    $latestFound = $false
    $published = 0
    foreach ($release in (Get-MobileList 'releases?per_page=100')) {
        if ([long]$release.id -le 0 -or !$release.tag_name -or $release.draft -isnot [bool] -or
            $release.prerelease -isnot [bool] -or $release.assets -isnot [array]) { throw 'Incomplete release history.' }
        if (!$release.draft) { $published++ }
        $tag = $release.tag_name
        if ($release.id -eq $expectedRelease.id) {
            if ((Get-MobileIdentity $release) -cne $mobile) { throw 'Inconsistent Mobile latest metadata.' }
            $latestFound = $true
        } elseif ($tag -cmatch '\Av[0-9]+(?:\.[0-9]+){1,3}\z' -and !$release.draft -and !$release.prerelease) {
            # Retired assets may be missing. Still reject a stale or ambiguous latest build.
            foreach ($asset in $release.assets) {
                if ($asset.name -cmatch '\AMomentumGroves-Public-([1-9][0-9]{0,9})\.apk\z' -and [long]$Matches[1] -ge $latestBuild) {
                    throw 'Another stable Mobile release advertises the same or a newer build.'
                }
            }
        }
        if ($tag -notlike 'web-v*' -and $tag -notlike 'web-patch-*') { continue }
        $value = Get-WebTagVersion $tag
        $seen.Add($value, $release.id)
        if ($release.id -eq $DraftId) {
            if (!$release.draft -or $value -cne $Reserved -or $release.target_commitish -cne $env:RELEASE_SHA) {
                throw 'Unexpected Web draft.'
            }
            $draftFound = $true
            continue
        }
        $versions.Add($value)
        if (!$release.draft -and !$release.prerelease) {
            $sha = $refs[$tag]
            Assert-PublicationDate $release
            if (!$sha -or $sha -ceq $env:RELEASE_SHA) { throw 'Incomplete Web history or Web already published for this commit.' }
            git merge-base --is-ancestor $sha HEAD
            if ($LASTEXITCODE) { throw 'Newer or unrelated Web release.' }
            Assert-WebAsset $release $value
        }
    }
    if ($published -ge 9999 -or ($DraftId -and !$draftFound)) { throw 'Unverifiable Web release list.' }
    if (!$latestFound) { throw 'Mobile latest missing from release history.' }
    if (($env:MOBILE_RELEASE_ID -and $expectedRelease.id.ToString() -cne $env:MOBILE_RELEASE_ID) -or
        ($Reserved -and $mobile -cne $env:MOBILE_IDENTITY)) { throw 'Expected Mobile release unavailable.' }
    $next = if ($versions.Count) { Get-NextReleaseVersion $versions $env:WEB_INCREMENT } else { '1.0' }
    Assert-WebVersion $next
    if ($Reserved -and ($refs[$reservation] -cne $env:RELEASE_SHA -or $Reserved -cne $next)) {
        throw 'Stale or missing Web reservation.'
    }
    Assert-MobileLatest $mobile
    return @{ Version=$next; Mobile=$mobile }
}
