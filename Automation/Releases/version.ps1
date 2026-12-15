function Get-NextReleaseVersion($Versions, [ValidateSet('minor','major')][string]$Increment) {
    $latest = $null
    foreach ($value in $Versions) {
        $parsed = [version]$value
        if ($parsed -gt $latest) { $latest = $parsed }
    }
    if (!$latest) { throw 'Missing application version history or baseline.' }
    if ($Increment -eq 'major') {
        if ($latest.Major -eq [int]::MaxValue) { throw 'Major version exhausted.' }
        return "$($latest.Major + 1).0"
    }
    if ($latest.Minor -eq [int]::MaxValue) { throw 'Minor version exhausted.' }
    return "$($latest.Major).$($latest.Minor + 1)"
}
