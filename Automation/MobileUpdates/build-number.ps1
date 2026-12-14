$mobileRepo = 'Ravnen707/MomentumGroves'
$api = "repos/$mobileRepo"

function Get-MobileMetadata([string]$Endpoint) {
    $json = & gh api --hostname github.com "$api/$Endpoint"
    if ($LASTEXITCODE -or !$json) { throw "GitHub lookup failed for $Endpoint." }
    return ($json -join ' ' | ConvertFrom-Json)
}

function Get-MobileHighWater([long]$Candidate = 0) {
    # Last pre-allocator build, even if the historical v1.0 release is removed.
    $highest = 8L
    $refs = & gh api --hostname github.com --paginate "$api/git/matching-refs/tags/mobile-build-" --jq '.[].ref'
    if ($LASTEXITCODE) { throw 'Cannot read Mobile reservations.' }
    foreach ($ref in $refs) {
        if ($ref -cnotmatch '^refs/tags/mobile-build-([1-9][0-9]*)$') { throw 'Invalid Mobile reservation.' }
        $highest = [Math]::Max($highest, [long]$Matches[1])
    }
    for ($page = 1; ; $page++) {
        $releases = @(Get-MobileMetadata "releases?per_page=100&page=$page" | ForEach-Object { $_ })
        foreach ($release in $releases) {
            if ($release.draft) { continue }
            if ($release.assets -isnot [array]) { throw 'Invalid GitHub release metadata.' }
            foreach ($asset in $release.assets) {
                if (!$asset.name) { throw 'Missing release asset name.' }
                if ($asset.name -notlike '*.apk') { continue }
                if ($asset.name -cnotmatch '^MomentumGroves-Public-([1-9][0-9]{0,9})\.apk$') {
                    throw 'Cannot determine the Android build from a published APK name.'
                }
                if ($Candidate -and [long]$Matches[1] -ge $Candidate) {
                    throw 'A published APK already uses this build or a newer one.'
                }
                $highest = [Math]::Max($highest, [long]$Matches[1])
            }
        }
        if ($releases.Count -lt 100) { return $highest }
    }
}

function New-MobileReservation([long]$Floor) {
    $highest = [Math]::Max($Floor, (Get-MobileHighWater))
    if ($highest -ge 2100000000) { throw 'Android build number limit reached.' }
    $next = $highest + 1
    $sha = (Get-MobileMetadata 'git/ref/heads/main').object.sha
    if ($sha -notmatch '^[a-f0-9]{40}$') { throw 'Missing main commit.' }
    # Create only. Concurrent writers choosing the same number cannot both succeed.
    $ref = "refs/tags/mobile-build-$next"
    $created = & gh api --hostname github.com -X POST "$api/git/refs" -f "ref=$ref" -f "sha=$sha" --jq '.ref'
    if ($LASTEXITCODE -or $created -cne $ref) {
        throw 'Reservation failed. Check tag permissions or retry after a competing build.'
    }
    return $next
}
