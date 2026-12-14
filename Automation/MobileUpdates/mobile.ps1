param(
    [Parameter(Mandatory)][ValidateSet('setup','pair','connect','devices','inspect','mirror','deploy','build')]
    [string]$Action,
    [string]$Device,
    [string]$SigningDirectory = "$env:LOCALAPPDATA\MomentumGrovesSigning",
    [string]$JavaHome
)
$ErrorActionPreference = 'Stop'
$root = "$env:LOCALAPPDATA\MomentumGrovesUpdates"
[IO.Directory]::CreateDirectory($root) | Out-Null
$localJava = Get-ChildItem "$root\jdk-21*" -Directory -ErrorAction SilentlyContinue | Select-Object -First 1
if ($JavaHome) { $env:JAVA_HOME = $JavaHome }
elseif ($localJava) { $env:JAVA_HOME = $localJava.FullName }
$mobile = "$PSScriptRoot\..\..\Mobile"
$project = "$mobile\MomentumGroves.Mobile.csproj"
$dotnet = "$HOME\.dotnet\dotnet.exe"
if (!(Test-Path $dotnet)) { $dotnet = 'dotnet' }
$env:ADB = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe"
$tools = "$env:LOCALAPPDATA\Android\Sdk\build-tools\36.0.0"
$package = 'dk.momentumgroves.privatefood'
$productionSigner = Join-Path $SigningDirectory 'release.sha256'
$history = "$root\last-build.txt"

function Assert-CommandSuccess {
    if ($LASTEXITCODE -ne 0) { throw "Command failed ($LASTEXITCODE). Stopping." }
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
        throw 'Cannot lock the build directory. Wait for any other deployment or build to finish and retry.'
    }
}

function Get-SavedBuild {
    if (!(Test-Path -LiteralPath $history)) { return 0L }
    $number = [IO.File]::ReadAllText($history).Trim()
    if ($number -notmatch '^[1-9]\d*$') { throw 'Invalid build number in last-build.txt.' }
    return [long]$number
}

. "$PSScriptRoot\build-number.ps1"
. "$PSScriptRoot\apk-identity.ps1"

function Reserve-NextBuild {
    $installed = 0L
    if ($Action -eq 'deploy') {
        $identity = Read-PhoneIdentity
        Assert-ExpectedSigner $identity
        $installed = $identity.Build
    }
    $source = [IO.File]::ReadAllText($project)
    $pattern = [regex]'<ApplicationVersion>\s*(\d+)\s*</ApplicationVersion>'
    $versions = $pattern.Matches($source)
    if ($versions.Count -ne 1) { throw 'Expected one numeric ApplicationVersion in the mobile project.' }
    $current = [long]$versions[0].Groups[1].Value
    $saved = Get-SavedBuild
    $next = New-MobileReservation ([Math]::Max($installed, [Math]::Max($current, $saved)))
    Write-Host "Project $current | Installed $installed | Saved $saved | Reserved build $next"
    Save-BuildNumber $project ($pattern.Replace($source, "<ApplicationVersion>$next</ApplicationVersion>"))
    Save-BuildNumber $history "$next"
    return $next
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
}

function Invoke-MobileBuild {
    $production = if (Test-Path -LiteralPath $productionSigner) { [IO.File]::ReadAllText($productionSigner).Trim() }
    $configuration = 'Release'
    if ($Action -ne 'build') {
        $trusted = [IO.File]::ReadAllText("$root\signer.txt").Trim()
        if ($trusted -notmatch '^[a-fA-F0-9]{64}$') { throw 'Invalid installed signer record.' }
        if ($trusted -ne $production) {
            $configuration = 'Debug'
        }
    }
    if ($configuration -eq 'Release' -and "$production" -notmatch '^[a-fA-F0-9]{64}$') {
        throw 'Missing production signer. See Mobile/docs/mobile-updates.md.'
    }
    $next = Reserve-NextBuild
    if ($configuration -eq 'Release') {
        & "$PSScriptRoot\release-signing.ps1" Build -Directory $SigningDirectory -ReservationLock $buildLock
    } else {
        & $dotnet build $project -c Debug -p:AndroidPackageFormats=apk -t:SignAndroidPackage
        Assert-CommandSuccess
    }
    $apk = "$mobile\bin\$configuration\net10.0-android\$package-Signed.apk"
    $candidate = Read-ApkIdentity $apk
    Assert-PublicMarker $apk
    if ($configuration -eq 'Release' -and $candidate.Certificate -ne $production) {
        throw 'APK does not match the production certificate.'
    }
    if ($Action -ne 'build') { Assert-ExpectedSigner $candidate }
    $settings = ([xml](Get-Content $project -Raw)).SelectSingleNode('/Project/PropertyGroup[ApplicationVersion]')
    if ($candidate.Build -ne $next -or $candidate.Build -ne [long]$settings.ApplicationVersion -or $candidate.Version -cne $settings.ApplicationDisplayVersion) {
        throw 'APK does not match project version.'
    }
    if ($Action -eq 'build') {
        $output = "MomentumGroves-Public-$next.apk"
        Copy-Item -LiteralPath $apk -Destination "$mobile\bin\$output" -ErrorAction Stop
        Write-Host "Release build $next verified. No deployment or publication."
        Write-Host "Mobile\bin\$output"
        return
    }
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
}

$buildLock = Open-BuildLock
try {
    Invoke-MobileBuild
} finally {
    $buildLock.Dispose()
}
