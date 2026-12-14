function Read-ApkIdentity([string]$Path) {
    $cert = & "$tools\apksigner.bat" verify --print-certs $Path
    if ($LASTEXITCODE) { throw 'APK inspection failed.' }
    $signers = @($cert | Select-String '^Signer #\d+ certificate SHA-256 digest: ([a-fA-F0-9]{64})$')
    $badging = & "$tools\aapt.exe" dump badging $Path
    if ($LASTEXITCODE) { throw 'APK inspection failed.' }
    if ($signers.Count -ne 1 -or @($badging)[0] -cnotmatch "^package: name='([^']+)' versionCode='(\d+)' versionName='([^']+)'") {
        throw 'Cannot verify APK identity or single signer.'
    }
    $identity = [pscustomobject]@{ Package=$Matches[1]; Build=[long]$Matches[2]; Version=$Matches[3]; Certificate=$signers[0].Matches[0].Groups[1].Value }
    if ($identity.Package -cne $package) { throw 'Incorrect application ID.' }
    return $identity
}

function Assert-PublicMarker([string]$apk) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($apk)
    try {
        $markers = @($archive.Entries | Where-Object { $_.FullName -ceq 'assets/distribution.txt' })
        if ($markers.Count -ne 1) { throw 'Expected exactly one distribution marker.' }
        $reader = [IO.StreamReader]::new($markers[0].Open())
        try { $marker = $reader.ReadToEnd().Trim() } finally { $reader.Dispose() }
        if ($marker -cne 'Public') { throw 'Signed APK distribution mismatch.' }
    } finally { $archive.Dispose() }
}
