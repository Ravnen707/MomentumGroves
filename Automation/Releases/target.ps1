function Assert-ReleaseTarget {
    if ($env:GITHUB_REF -cne 'refs/heads/main' -or $env:GITHUB_REPOSITORY -cne $mobileRepo -or
        $env:RELEASE_SHA -cnotmatch '\A[a-f0-9]{40}\z' -or (git rev-parse HEAD) -cne $env:RELEASE_SHA) {
        throw 'Invalid production checkout.'
    }
    $main = (Get-MobileMetadata 'git/ref/heads/main').object.sha
    if ($env:GITHUB_EVENT_NAME -ceq 'push') {
        if ($env:GITHUB_SHA -cne $env:RELEASE_SHA) { throw 'Unexpected push commit.' }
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
