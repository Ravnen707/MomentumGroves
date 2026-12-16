$ErrorActionPreference = 'Stop'
$event = Get-Content -LiteralPath $env:GITHUB_EVENT_PATH -Raw | ConvertFrom-Json -AsHashtable
if ($env:GITHUB_REF -cne 'refs/heads/main' -or $env:GITHUB_REPOSITORY -cne 'Ravnen707/MomentumGroves' -or
    $env:RELEASE_SHA -cnotmatch '\A[a-f0-9]{40}\z' -or (git rev-parse HEAD) -cne $env:RELEASE_SHA) {
    throw 'Invalid production checkout.'
}
git merge-base --is-ancestor HEAD refs/remotes/origin/main
if ($LASTEXITCODE) { throw 'Production commit is outside main.' }

if ($env:GITHUB_EVENT_NAME -ceq 'workflow_dispatch') {
    $increment = $env:INCREMENT
    $legacy = $env:LEGACY_MOBILE_INCREMENT
    if ($env:RELEASE_SHA -cne $env:GITHUB_SHA -or $env:APPLICATION -cnotin @('mobile','web') -or
        $increment -cnotin @('default','minor','major')) {
        throw 'Invalid manual release request.'
    }
    if ($legacy) {
        if ($env:APPLICATION -cne 'mobile' -or $legacy -cnotin @('minor','major') -or
            ($increment -cne 'default' -and $increment -cne $legacy)) {
            throw 'Invalid or conflicting legacy Mobile increment.'
        }
        $increment = $legacy
    }
    $labels = @("release:$env:APPLICATION")
    if ($increment -ceq 'major') { $labels += "version:$($env:APPLICATION)-major" }
} else {
    if ($env:GITHUB_EVENT_NAME -cne 'push' -or $event.ref -cne $env:GITHUB_REF -or
        $event.deleted -or $event.forced -or $event.after -cne $env:GITHUB_SHA -or
        $env:RELEASE_SHA -cne $env:GITHUB_SHA) {
        throw 'Invalid production push.'
    }

    function Get-ReleaseRecords([string]$Path) {
        $json = gh api --paginate --slurp "repos/$env:GITHUB_REPOSITORY/${Path}?per_page=100"
        if ($LASTEXITCODE -or !$json) { throw "Cannot read $Path." }
        $pages = ConvertFrom-Json -InputObject ($json -join "`n") -AsHashtable -NoEnumerate
        foreach ($page in $pages) {
            if ($page -isnot [array]) { throw "Unexpected response for $Path." }
            $page
        }
    }

    $matchesForCommit = @(Get-ReleaseRecords "commits/$env:RELEASE_SHA/pulls" | Where-Object {
        $_.merged_at -and $_.merge_commit_sha -ceq $env:RELEASE_SHA -and
        $_.base.repo.id -eq $event.repository.id -and $_.head.repo.id -eq $event.repository.id -and
        $_.base.ref -ceq 'main' -and $_.head.ref -ceq 'dev-master'
    })
    if (!$matchesForCommit.Count) { Write-Host 'No matching production PR. Skipping publication.'; return }
    if ($matchesForCommit.Count -ne 1) { throw 'Ambiguous production merge.' }
    $pr = $matchesForCommit[0]
    $parents = (git show -s --format=%P HEAD) -split ' '
    if ($LASTEXITCODE -or $parents.Count -ne 2 -or $parents[0] -cne $event.before -or $parents[1] -cne $pr.head.sha) {
        throw 'Expected a regular merge of the approved dev-master commit.'
    }

    # Queued runs and reruns must ignore label changes after the merge.
    $labels = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $foundMerge = $false
    foreach ($entry in (Get-ReleaseRecords "issues/$($pr.number)/timeline")) {
        if ($entry.event -ceq 'merged' -and $entry.commit_id -ceq $env:RELEASE_SHA) {
            $foundMerge = $true
            break
        }
        if ($entry.event -ceq 'labeled') { [void]$labels.Add($entry.label.name) }
        if ($entry.event -ceq 'unlabeled') { [void]$labels.Remove($entry.label.name) }
    }
    if (!$foundMerge) { throw 'Cannot verify labels at merge.' }
}

$increments = @{}
foreach ($app in 'mobile','web') {
    $selected = $labels -ccontains 'release:shared' -or $labels -ccontains "release:$app"
    $major = $labels -ccontains "version:$app-major"
    if ($major -and !$selected) { throw "Major increment requires a $app release target." }
    if ($selected) { $increments[$app] = if ($major) { 'major' } else { 'minor' } }
}
foreach ($app in $increments.Keys) {
    Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "$app=$($increments[$app])"
}
