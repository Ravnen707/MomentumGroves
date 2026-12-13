param(
    [Parameter(Mandatory)][ValidateSet('setup','init','pair','connect','devices','inspect','mirror','deploy','build','publish','serve','firewall')]
    [string]$Action,
    [string]$Device,
    [string]$Address,
    [ValidateSet('Private','Public')][string]$Distribution
)
$ErrorActionPreference = 'Stop'
$root = "$env:LOCALAPPDATA\MomentumGrovesUpdates"
if ($Action -eq 'build' -and !$Distribution) { throw 'Select -Distribution Public or Private.' }
if ($Action -ne 'build' -and $Distribution -eq 'Public') { throw 'Public supports build only.' }
if (!$Distribution) { $Distribution = 'Private' }
[IO.Directory]::CreateDirectory($root) | Out-Null
$localJava = Get-ChildItem "$root\jdk-21*" -Directory -ErrorAction SilentlyContinue | Select-Object -First 1
if ($localJava) { $env:JAVA_HOME = $localJava.FullName }
$mobile = "$PSScriptRoot\..\..\Mobile"
$project = "$mobile\MomentumGroves.Mobile.csproj"
$dotnet = "$HOME\.dotnet\dotnet.exe"
if (!(Test-Path $dotnet)) { $dotnet = 'dotnet' }
$env:ADB = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe"
$tools = "$env:LOCALAPPDATA\Android\Sdk\build-tools\36.0.0"
$package = 'dk.momentumgroves.privatefood'
$endpoint = "$root\endpoint.txt"
$server = "$PSScriptRoot\MobileUpdates.csproj"
$productionSigner = "$env:LOCALAPPDATA\MomentumGrovesSigning\release.sha256"
$history = "$root\last-build.txt"

function Assert-CommandSuccess {
    if ($LASTEXITCODE -ne 0) { throw "Command failed ($LASTEXITCODE). Stopping." }
}

function Read-PrivateSetting([string]$Prompt) {
    $value = Read-Host $Prompt -AsSecureString
    try { return [Net.NetworkCredential]::new('', $value).Password }
    finally { $value.Dispose() }
}

function Read-WirelessAddress([string]$Prompt) {
    $value = (Read-Host $Prompt).Trim()
    if ($value -notmatch '^(\d{1,3}(?:\.\d{1,3}){3}):(\d{1,5})$' -or
        [int]$Matches[2] -lt 1 -or [int]$Matches[2] -gt 65535 -or !($Matches[1] -as [ipaddress])) {
        throw 'Enter the IPv4 address and port together, separated by a colon.'
    }
    return $value
}

function Connect-WirelessPhone([string]$Target) {
    & $env:ADB connect $Target | Out-Host
    Assert-CommandSuccess
    for ($attempt = 0; $attempt -lt 10; $attempt++) {
        $rows = & $env:ADB devices
        if ($LASTEXITCODE -eq 0 -and ($rows -match ('^' + [regex]::Escape($Target) + '\s+device\s*$'))) { return }
        Start-Sleep -Milliseconds 500
    }
    throw 'Phone unavailable. Check Wireless debugging and use the main screen port, not the pairing port.'
}

function Select-ConnectedPhone {
    $rows = & $env:ADB devices -l
    Assert-CommandSuccess
    $rows | Out-Host
    $serial = (Read-Host 'Enter the serial of the connected phone, or press Enter to connect over Wi-Fi').Trim()
    if (!$serial) {
        $serial = Read-WirelessAddress 'Main Wireless debugging screen IP and port'
        Connect-WirelessPhone $serial
    } elseif (!($rows -match ('^' + [regex]::Escape($serial) + '\s+device\s'))) {
        throw 'Choose the exact serial of a device marked device.'
    }
    return $serial
}

function Assert-ExpectedSigner($Identity) {
    if ($Identity.Certificate -ne (Get-Content "$root\signer.txt" -Raw).Trim()) {
        throw 'Signer mismatch. Keep the installation intact and recover the original signing key before deploying.'
    }
}

function Get-InstalledBuild {
    if ($Device) {
        $installed = Read-PhoneIdentity
        Assert-ExpectedSigner $installed
        return $installed.Build
    }

    # Publishing can run offline. Include every online copy of this package.
    $highest = 0L
    $rows = & $env:ADB devices
    Assert-CommandSuccess
    foreach ($row in $rows) {
        if ($row -notmatch '^(\S+)\s+device\s*$') { continue }
        $serial = $Matches[1]
        $details = & $env:ADB -s $serial shell dumpsys package $package
        Assert-CommandSuccess
        foreach ($line in $details) {
            if ($line -match '^\s*versionCode=(\d+)\b') {
                $highest = [Math]::Max($highest, [long]$Matches[1])
            }
        }
    }
    if (!$highest) { Write-Host 'No live installed build found. Using saved build numbers.' }
    return $highest
}

function Save-BuildNumber([string]$Path, [string]$Content) {
    $temporary = "$Path.$([guid]::NewGuid()).tmp"
    try {
        [IO.File]::WriteAllText($temporary, $Content, [Text.UTF8Encoding]::new($false))
        if ([IO.File]::Exists($Path)) {
            [IO.File]::Replace($temporary, $Path, [System.Management.Automation.Language.NullString]::Value)
        } else {
            [IO.File]::Move($temporary, $Path)
        }
    } finally {
        [IO.File]::Delete($temporary)
    }
}

function Open-BuildLock {
    try {
        return [IO.File]::Open("$root\build.lock", 'OpenOrCreate', 'Write', 'None')
    } catch [IO.IOException] {
        throw 'Cannot lock the build directory. Wait for any other deployment or publication to finish and retry.'
    }
}

function Get-SavedBuild {
    if (!(Test-Path -LiteralPath $history)) { return 0L }
    $number = [IO.File]::ReadAllText($history).Trim()
    if ($number -notmatch '^[1-9]\d*$') { throw 'Invalid build number in last-build.txt.' }
    return [long]$number
}

function Get-PublicReleaseBuild {
    # Include older releases and prereleases even when GitHub's "latest" designation changes.
    $highest = 0L
    $headers = @{ Accept = 'application/vnd.github+json'; 'X-GitHub-Api-Version' = '2026-03-10' }
    for ($page = 1; ; $page++) {
        $uri = "https://api.github.com/repos/Ravnen707/MomentumGroves/releases?per_page=100&page=$page"
        $response = Invoke-WebRequest -UseBasicParsing -Uri $uri -Headers $headers -UserAgent 'MomentumGroves-Build' -TimeoutSec 30 -MaximumRedirection 0
        if ($response.StatusCode -ne 200 -or $response.Content.TrimStart()[0] -ne '[') {
            throw 'Cannot determine the published Android build number.'
        }
        $releases = @($response.Content | ConvertFrom-Json | ForEach-Object { $_ })
        foreach ($release in $releases) {
            if ($release.assets -isnot [array]) { throw 'Invalid GitHub release metadata.' }
            foreach ($asset in $release.assets) {
                if ($asset.name -isnot [string] -or [string]::IsNullOrWhiteSpace($asset.name)) {
                    throw 'Missing GitHub release asset name.'
                }
                if ($asset.name -notlike '*.apk') { continue }
                if ($asset.name -cnotmatch '^MomentumGroves-Public-([1-9][0-9]{0,9})\.apk$') {
                    throw 'Cannot determine the Android build from a published APK name.'
                }
                $highest = [Math]::Max($highest, [long]$Matches[1])
            }
        }
        if ($releases.Count -lt 100) { return $highest }
    }
}

function Reserve-NextBuild {
    $installed = if ($Action -eq 'build') { 0L } else { Get-InstalledBuild }
    $source = [IO.File]::ReadAllText($project)
    $pattern = [regex]'<ApplicationVersion>\s*(\d+)\s*</ApplicationVersion>'
    $versions = $pattern.Matches($source)
    if ($versions.Count -ne 1) { throw 'Expected one numeric ApplicationVersion in the mobile project.' }
    $current = [long]$versions[0].Groups[1].Value
    $published = 0L
    $latest = "$root\latest.json"
    if (Test-Path -LiteralPath $latest) {
        $metadata = Get-Content -LiteralPath $latest -Raw | ConvertFrom-Json
        if ("$($metadata.build)" -notmatch '^[1-9]\d*$') { throw 'Invalid build in latest.json.' }
        $published = [long]$metadata.build
    }
    try {
        $published = [Math]::Max($published, (Get-PublicReleaseBuild))
    } catch {
        throw "Cannot verify published GitHub builds. No build number reserved. $($_.Exception.Message)"
    }
    $saved = Get-SavedBuild
    $highest = [Math]::Max([Math]::Max($installed, $published), [Math]::Max($current, $saved))
    if ($highest -ge 2100000000) { throw 'Android build number limit reached. No build was started.' }
    $next = $highest + 1
    Write-Host "Project $current | Installed $installed | Published $published | Saved $saved | Next build $next"
    Save-BuildNumber $project ($pattern.Replace($source, "<ApplicationVersion>$next</ApplicationVersion>"))
    Save-BuildNumber $history "$next"
    return $next
}

function Read-ApkIdentity([string]$Path) {
    $cert = & "$tools\apksigner.bat" verify --print-certs $Path
    Assert-CommandSuccess
    $signers = @($cert | Select-String '^Signer #\d+ certificate SHA-256 digest: ([a-fA-F0-9]{64})$')
    $badging = & "$tools\aapt.exe" dump badging $Path
    Assert-CommandSuccess
    if ($signers.Count -ne 1 -or $badging[0] -notmatch "^package: name='([^']+)' versionCode='(\d+)' versionName='([^']+)'") {
        throw 'Cannot verify APK identity or single signer.'
    }
    $identity = [pscustomobject]@{ Package=$Matches[1]; Build=[long]$Matches[2]; Version=$Matches[3]; Certificate=$signers[0].Matches[0].Groups[1].Value }
    if ($identity.Package -ne $package) { throw 'Incorrect application ID.' }
    return $identity
}

function Read-PhoneIdentity {
    if (!$Device) { throw 'Supply the exact serial from devices.' }
    $paths = & $env:ADB -s $Device shell pm path $package
    Assert-CommandSuccess
    $base = @($paths | Where-Object { $_ -match '^package:/.+/base\.apk$' })
    if ($base.Count -ne 1) { throw "Cannot identify installed $package. No changes made." }
    $temporary = [IO.Path]::GetTempFileName()
    try {
        & $env:ADB -s $Device pull $base[0].Substring(8) $temporary | Out-Host
        Assert-CommandSuccess
        return Read-ApkIdentity $temporary
    } finally { Remove-Item -LiteralPath $temporary -ErrorAction SilentlyContinue }
}

if ($Action -eq 'setup' -or $Action -eq 'pair') {
    if (!$Device) {
        Write-Host 'On the phone, enable Wireless debugging and tap Pair device with pairing code.'
        $Device = Read-WirelessAddress 'Pairing dialog IP and port'
    }
    & $env:ADB pair $Device
    Assert-CommandSuccess
    if ($Action -eq 'pair') { return }
    $Device = Read-WirelessAddress 'Return to the main Wireless debugging screen. Enter its IP and port'
    Connect-WirelessPhone $Device
    $Action = 'inspect'
}
if (!$Device -and $Action -in 'inspect','deploy','mirror') {
    $Device = Select-ConnectedPhone
}
switch ($Action) {
    'devices' { & $env:ADB devices -l; Assert-CommandSuccess; return }
    'connect' {
        if (!$Device) { $Device = Read-WirelessAddress 'Main Wireless debugging screen IP and port' }
        Connect-WirelessPhone $Device
        & $env:ADB devices -l
        return
    }
    'mirror' {
        if (!$Device) { throw 'Supply a connected serial.' }
        $exe = Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\Genymobile.scrcpy_*\*\scrcpy.exe" |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if (!$exe) { $exe = Get-Item (Get-Command scrcpy.exe).Source }
        Start-Process -FilePath $exe.FullName -ArgumentList @('--serial',$Device)
        return
    }
    'inspect' {
        $installed = Read-PhoneIdentity
        $installed | Format-List Package,Version,Build
        Assert-ExpectedSigner $installed
        $buildLock = Open-BuildLock
        try {
            if ($installed.Build -gt (Get-SavedBuild)) {
                Save-BuildNumber $history "$($installed.Build)"
            }
        } finally {
            $buildLock.Dispose()
        }
        Write-Host 'Package and signer are compatible. Deploy will automatically select a newer build.'
        return
    }
    'init' {
        if (!$Address) { $Address = Read-PrivateSetting 'Private LAN IPv4 address of this PC' }
        $port = Read-PrivateSetting 'Private HTTPS port'
        if ($port -notmatch '^\d{1,5}$' -or [int]$port -lt 1 -or [int]$port -gt 65535) { throw 'Invalid HTTPS port.' }
        "https://${Address}:$port/" | & $dotnet run --project $server -- init
        Assert-CommandSuccess
        return
    }
}
if ($Distribution -eq 'Private' -and !(Test-Path -LiteralPath $endpoint)) {
    throw 'Missing private update configuration. Run mobile.ps1 init first.'
}
if ($Action -in 'serve','firewall') {
    [uri]$origin = $null
    if (![uri]::TryCreate(([IO.File]::ReadAllText($endpoint).Split('|')[0]), 'Absolute', [ref]$origin)) {
        throw 'Invalid private update configuration.'
    }
    $Address = $origin.Host
    $adapter = Get-NetIPAddress -IPAddress $Address -ErrorAction SilentlyContinue
    if ($adapter.PrefixLength -ne 24 -or (Get-NetConnectionProfile -InterfaceIndex $adapter.InterfaceIndex).NetworkCategory -ne 'Private') {
        throw 'Expected the configured private /24 LAN.'
    }
}
if ($Action -eq 'firewall') {
    $subnet = ($Address -replace '\.\d+$','.0/24')
    try {
        New-NetFirewallRule -DisplayName 'MomentumGroves LAN updates' -Direction Inbound -Action Allow -Profile Private -Protocol TCP -LocalPort $origin.Port -LocalAddress $Address -RemoteAddress $subnet -InterfaceAlias $adapter.InterfaceAlias | Out-Null
    } catch { throw 'Failed to configure the private update firewall rule.' }
    return
}
if ($Action -eq 'serve') {
    & $dotnet run -c Release --project $server -- serve
    Assert-CommandSuccess
    return
}
function Invoke-MobileBuild {
    $production = if (Test-Path -LiteralPath $productionSigner) { [IO.File]::ReadAllText($productionSigner).Trim() }
    $configuration = 'Release'
    if ($Action -ne 'build') {
        $trusted = [IO.File]::ReadAllText("$root\signer.txt").Trim()
        if ($trusted -notmatch '^[a-fA-F0-9]{64}$') { throw 'Invalid installed signer record.' }
        if ($trusted -ne $production) {
            if ($Action -eq 'publish') {
                throw 'Production signing differs from the trusted installation. Publication blocked pending migration.'
            }
            $configuration = 'Debug'
        }
    }
    if ($configuration -eq 'Release' -and "$production" -notmatch '^[a-fA-F0-9]{64}$') {
        throw 'Missing production signer. See Mobile/docs/mobile-updates.md.'
    }
    $next = Reserve-NextBuild
    if ($configuration -eq 'Release') {
        & "$PSScriptRoot\release-signing.ps1" Build -Distribution $Distribution
    } else {
        & $dotnet build $project -c Debug -p:MobileDistribution=Private -p:AndroidPackageFormats=apk -t:SignAndroidPackage
        Assert-CommandSuccess
    }
    $apk = "$mobile\bin\$Distribution\$configuration\net10.0-android\$package-Signed.apk"
    $candidate = Read-ApkIdentity $apk
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($apk)
    try {
        $reader = [IO.StreamReader]::new($archive.GetEntry('assets/distribution.txt').Open())
        try { $marker = $reader.ReadToEnd().Trim() } finally { $reader.Dispose() }
        if ($marker -ne $Distribution) { throw 'Signed APK distribution mismatch.' }
    } finally { $archive.Dispose() }
    if ($configuration -eq 'Release' -and $candidate.Certificate -ne $production) {
        throw 'APK does not match the production certificate.'
    }
    if ($Action -ne 'build') { Assert-ExpectedSigner $candidate }
    $settings = ([xml](Get-Content $project -Raw)).SelectSingleNode('/Project/PropertyGroup[ApplicationVersion]')
    if ($candidate.Build -ne $next -or $candidate.Build -ne [long]$settings.ApplicationVersion -or $candidate.Version -cne $settings.ApplicationDisplayVersion) {
        throw 'APK does not match project version.'
    }
    if ($Action -eq 'build') {
        $output = "MomentumGroves-$Distribution-$next.apk"
        Copy-Item -LiteralPath $apk -Destination "$mobile\bin\$Distribution\$output" -ErrorAction Stop
        Write-Host "$Distribution build $next verified. No deployment or publication."
        Write-Host "Mobile\bin\$Distribution\$output"
        return
    }
    if ($Action -eq 'deploy') {
        $installed = Read-PhoneIdentity
        $installed | Format-List Package,Version,Build
        if ($installed.Certificate -ne $candidate.Certificate -or $candidate.Build -le $installed.Build) {
            throw 'Signer mismatch or installed build changed. Inspect the installation before retrying.'
        }
        & $env:ADB -s $Device install -r $apk
        Assert-CommandSuccess
        $actual = Read-PhoneIdentity
        if ($actual.Certificate -ne $candidate.Certificate -or $actual.Build -ne $candidate.Build -or $actual.Version -cne $candidate.Version) {
            throw 'Installation could not be confirmed. Inspect the phone before retrying.'
        }
        Write-Host "Confirmed $package version $($actual.Version) build $($actual.Build). Open it from the phone launcher."
        return
    }
    if ($Action -ne 'publish' -or $Distribution -ne 'Private') { throw 'Invalid publication request.' }
    & $dotnet run --project $server -- publish $apk $candidate.Version $candidate.Build
    Assert-CommandSuccess
    Write-Host "Published version $($candidate.Version) build $next."
}

$buildLock = Open-BuildLock
try {
    Invoke-MobileBuild
} finally {
    $buildLock.Dispose()
}
