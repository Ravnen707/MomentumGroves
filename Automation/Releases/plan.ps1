$ErrorActionPreference = 'Stop'
$event = Get-Content -LiteralPath $env:GITHUB_EVENT_PATH -Raw | ConvertFrom-Json -AsHashtable
if ($env:GITHUB_REF -cne 'refs/heads/main' -or $env:GITHUB_REPOSITORY -cne 'Ravnen707/MomentumGroves' -or
    $env:RELEASE_SHA -cnotmatch '\A[a-f0-9]{40}\z' -or (git rev-parse HEAD) -cne $env:RELEASE_SHA) {
    throw 'Invalid production checkout.'
}
git merge-base --is-ancestor HEAD refs/remotes/origin/main
if ($LASTEXITCODE) { throw 'Production commit is outside main.' }

if ($env:GITHUB_EVENT_NAME -ceq 'workflow_dispatch') {
    if ($env:RELEASE_SHA -cne $env:GITHUB_SHA -or $env:MOBILE_INCREMENT -cnotin @('minor','major')) {
        throw 'Invalid manual release request.'
    }
    $labels = @('release:mobile')
    if ($env:MOBILE_INCREMENT -ceq 'major') { $labels += 'version:mobile-major' }
} else {
    $pr = $event.pull_request
    if ($env:GITHUB_EVENT_NAME -cne 'pull_request' -or $event.action -cne 'closed' -or $pr.merged -ne $true -or
        $pr.base.repo.id -ne $event.repository.id -or $pr.head.repo.id -ne $event.repository.id -or
        $pr.base.ref -cne 'main' -or $pr.head.ref -cne 'dev-master' -or $pr.merge_commit_sha -cne $env:RELEASE_SHA) {
        throw 'Invalid production merge event.'
    }
    $parents = (git show -s --format=%P HEAD) -split ' '
    if ($LASTEXITCODE -or $parents.Count -ne 2 -or $parents[1] -cne $pr.head.sha) {
        throw 'Expected a regular merge of the approved dev-master commit.'
    }
    $labels = @($pr.labels | ForEach-Object { $_.name })
}

$increments = @{}
foreach ($app in 'mobile','web') {
    $selected = $labels -ccontains 'release:shared' -or $labels -ccontains "release:$app"
    $major = $labels -ccontains "version:$app-major"
    if ($major -and !$selected) { throw "Major increment requires a $app release target." }
    if ($selected) { $increments[$app] = if ($major) { 'major' } else { 'minor' } }
}
if ($increments.ContainsKey('web')) { throw 'Web publication is unavailable. The entire release request was rejected.' }
foreach ($app in $increments.Keys) {
    Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "$app=$($increments[$app])"
}
