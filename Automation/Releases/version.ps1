function Get-ReleaseIncrements($Labels) {
    $increments = @{}
    foreach ($app in 'mobile','web') {
        $patch = $Labels -ccontains 'version:shared-patch' -or $Labels -ccontains "version:${app}-patch"
        $major = $Labels -ccontains "version:${app}-major"
        $minor = $Labels -ccontains 'release:shared' -or $Labels -ccontains "release:$app"
        if ($patch -and ($major -or $minor)) {
            throw "Conflicting $app increments. Remove either the patch label or the overlapping regular/major label."
        }
        if ($patch) { $increments[$app] = 'patch' }
        elseif ($major) { $increments[$app] = 'major' }
        elseif ($minor) { $increments[$app] = 'minor' }
    }
    return $increments
}

function Get-NextReleaseVersion($Versions, [ValidateSet('patch','minor','major')][string]$Increment) {
    $latest = $null
    foreach ($value in $Versions) {
        $parsed = [version]$value
        if ($parsed -gt $latest) { $latest = $parsed }
    }
    if (!$latest) { throw 'Missing application version history or baseline.' }
    if ($Increment -eq 'patch') {
        if ($latest.Build -eq [int]::MaxValue) { throw 'Patch version exhausted.' }
        $patch = [Math]::Max(0, $latest.Build) + 1
        return "$($latest.Major).$($latest.Minor).$patch"
    }
    if ($Increment -eq 'major') {
        if ($latest.Major -eq [int]::MaxValue) { throw 'Major version exhausted.' }
        return "$($latest.Major + 1).0"
    }
    if ($latest.Minor -eq [int]::MaxValue) { throw 'Minor version exhausted.' }
    return "$($latest.Major).$($latest.Minor + 1)"
}
