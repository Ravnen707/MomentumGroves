$mobileRepo = 'Ravnen707/MomentumGroves'
$api = "repos/$mobileRepo"

function Get-MobileMetadata([string]$Endpoint) {
    $json = & gh api --hostname github.com "$api/$Endpoint"
    if ($LASTEXITCODE -or !$json) { throw "GitHub lookup failed for $Endpoint." }
    return ($json -join ' ' | ConvertFrom-Json)
}

function Get-MobileList([string]$Endpoint) {
    $json = & gh api --hostname github.com --paginate --slurp "$api/$Endpoint"
    if ($LASTEXITCODE -or !$json) { throw "GitHub lookup failed for $Endpoint." }
    # Keep empty pages distinct from a missing response on both PowerShell 5 and 7.
    $pages = (ConvertFrom-Json ('{"pages":' + ($json -join ' ') + '}')).pages
    if ($pages -isnot [array] -or !$pages.Count) { throw "Missing pages for $Endpoint." }
    foreach ($page in $pages) {
        if ($page -isnot [array]) { throw "Invalid page for $Endpoint." }
        foreach ($item in $page) {
            if (!$item) { throw "Invalid entry for $Endpoint." }
            $item
        }
    }
}

function Get-MobileHistory([switch]$ForRelease, [long]$DraftId = 0, [long]$Candidate = 0, [string]$ReservedVersion) {
    # Permanent pre-allocator baselines, even if v1.0 and its tag disappear.
    $highest = 8L
    $versions = [Collections.Generic.List[string]]::new()
    $versions.Add('1.0')
    $draftFound = $false
    $claimed = $false
    $prefix = if ($ForRelease) { 'tags/' } else { 'tags/mobile-build-' }
    foreach ($entry in (Get-MobileList "git/matching-refs/$prefix")) {
        if ($entry.ref -cnotmatch '^refs/tags/.+' -or $entry.object.sha -notmatch '^[a-f0-9]{40}$') {
            throw 'Invalid GitHub tag metadata.'
        }
        if ($entry.ref -cmatch '^refs/tags/mobile-build-([1-9][0-9]*)$') {
            $highest = [Math]::Max($highest, [long]$Matches[1])
        } elseif ($entry.ref -cmatch '^refs/tags/mobile-build-version-([0-9]+\.[0-9]+(?:\.[1-9][0-9]*)?)$') {
            if ($Matches[1] -cne $ReservedVersion) {
                $versions.Add($Matches[1])
                # Only display reservations identify production attempts. Local builds also point at main.
                if ($ForRelease -and $entry.object.sha -ceq $env:RELEASE_SHA) { $claimed = $true }
            }
        } elseif ($entry.ref -cmatch '^refs/tags/mobile-build-request-([a-f0-9]{40})$') {
            if ($entry.object.sha -cne $Matches[1]) { throw 'Invalid Mobile publication claim.' }
            # Read legacy claims defensively. Never create this format on older launchers' shared prefix.
            if ($ForRelease -and $entry.object.sha -ceq $env:RELEASE_SHA) { $claimed = $true }
        } elseif ($entry.ref -like 'refs/tags/mobile-build-*') {
            throw 'Invalid Mobile reservation.'
        } elseif ($entry.ref -cmatch '^refs/tags/v([0-9]+(?:\.[0-9]+){1,3})$') {
            # Only the post-upload check may see our draft's exact tag at the reserved commit.
            if ($DraftId -gt 0 -and $entry.ref -ceq "refs/tags/v$ReservedVersion") {
                if ($entry.object.type -cne 'commit' -or $entry.object.sha -cne $env:RELEASE_SHA) {
                    throw 'Release tag does not point to the reserved commit.'
                }
                continue
            }
            $versions.Add($Matches[1])
        }
    }
    if ($claimed -and ($env:GITHUB_EVENT_NAME -ceq 'push' -or [int]$env:GITHUB_RUN_ATTEMPT -gt 1)) {
        throw 'This commit already has a Mobile reservation. Inspect releases before a fresh manual dispatch.'
    }
    foreach ($release in (Get-MobileList 'releases?per_page=100')) {
        if ($release.id -le 0 -or !$release.tag_name -or $release.draft -isnot [bool] -or
            $release.assets -isnot [array]) { throw 'Invalid GitHub release metadata.' }
        if ($release.id -eq $DraftId) {
            if (!$release.draft -or $release.prerelease -or $release.tag_name -cne "v$ReservedVersion" -or
                $release.target_commitish -cne $env:RELEASE_SHA) {
                throw 'Release draft no longer matches the reservation.'
            }
            $draftFound = $true
            continue
        }
        $numeric = $release.tag_name -cmatch '^v([0-9]+(?:\.[0-9]+){1,3})$'
        if ($numeric) {
            $versions.Add($Matches[1])
            if ($ForRelease -and !$release.draft -and !$release.prerelease) {
                # Resolve the tag, since target_commitish can be a branch name.
                $commit = git rev-parse --verify "refs/tags/$($release.tag_name)^{commit}"
                if ($LASTEXITCODE -or !$commit) { throw 'Cannot verify published Mobile history.' }
                if ($commit -ceq $env:RELEASE_SHA) { throw 'Mobile already published for this commit. Check latest.' }
                if ($env:GITHUB_EVENT_NAME -ceq 'push') {
                    git merge-base --is-ancestor $commit HEAD
                    if ($LASTEXITCODE) { throw 'Published Mobile history is newer than this merge or unrelated.' }
                }
            }
        }
        foreach ($asset in $release.assets) {
            if (!$asset.name) { throw 'Missing release asset name.' }
            if ($asset.name -notlike '*.apk') { continue }
            if (($ForRelease -and !$numeric) -or
                $asset.name -cnotmatch '^MomentumGroves-Public-([1-9][0-9]{0,9})\.apk$') {
                throw 'Cannot determine Mobile release version or build.'
            }
            if ($Candidate -and [long]$Matches[1] -ge $Candidate) {
                throw 'Another release already uses this build or a newer one.'
            }
            $highest = [Math]::Max($highest, [long]$Matches[1])
        }
    }
    if ($DraftId -gt 0 -and !$draftFound) { throw 'Release draft missing from GitHub history.' }
    return [pscustomobject]@{ Build = $highest; Versions = $versions }
}

function New-MobileTag([string]$Name, [string]$Sha) {
    if ($Sha -notmatch '^[a-f0-9]{40}$') { throw 'Missing main commit.' }
    # Create only. Concurrent writers choosing the same number cannot both succeed.
    $ref = "refs/tags/$Name"
    $created = & gh api --hostname github.com -X POST "$api/git/refs" -f "ref=$ref" -f "sha=$Sha" --jq '.ref'
    if ($LASTEXITCODE -or $created -cne $ref) {
        throw 'Reservation failed. Check tag permissions or retry after a competing build.'
    }
}

function New-MobileReservation([long]$Floor, $History = (Get-MobileHistory), [string]$Sha) {
    $highest = [Math]::Max($Floor, [long]$History.Build)
    if ($highest -ge 2100000000) { throw 'Android build number limit reached.' }
    $next = $highest + 1
    if (!$Sha) { $Sha = (Get-MobileMetadata 'git/ref/heads/main').object.sha }
    New-MobileTag "mobile-build-$next" $sha
    return $next
}
