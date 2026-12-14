param(
    [Parameter(Mandatory)][ValidateSet('Initialize','Build','RunnerBuild','Verify','Backup','Restore')][string]$Action,
    [string]$Directory = "$env:LOCALAPPDATA\MomentumGrovesSigning",
    [string]$Apk, [string]$SignerJar, [string]$BackupPath,
    [string]$JavaHome = $env:JAVA_HOME,
    [IO.FileStream]$ReservationLock
)
$ErrorActionPreference = 'Stop'
if (!$JavaHome) {
    $JavaHome = (Get-ChildItem "$env:LOCALAPPDATA\MomentumGrovesUpdates\jdk-21*" -Directory |
        Select-Object -First 1).FullName
}
$checkout = [IO.Path]::GetFullPath("$PSScriptRoot\..\..\")
foreach ($path in $Directory,$BackupPath) {
    if ($path -and (![IO.Path]::IsPathRooted($path) -or
        [IO.Path]::GetFullPath($path).StartsWith($checkout, [StringComparison]::OrdinalIgnoreCase))) {
        throw 'Use an absolute signing or backup path outside the repository.'
    }
}
$store = Join-Path $Directory 'release.p12'
$protected = Join-Path $Directory 'password.dpapi'
$identity = Join-Path $Directory 'release.sha256'

# The standalone Build entry point must reserve exactly once, like menu option B.
if ($Action -eq 'Build') {
    if (!$ReservationLock) {
        & "$PSScriptRoot\mobile.ps1" build -SigningDirectory $Directory -JavaHome $JavaHome
        return
    }
    if (!$ReservationLock.CanWrite -or $ReservationLock.Name -ne "$env:LOCALAPPDATA\MomentumGrovesUpdates\build.lock") {
        throw 'Expected the active Mobile build lock.'
    }
}

function New-SigningDirectory {
    if (Test-Path -LiteralPath $Directory) { throw 'Signing directory exists. Recover the original key instead.' }
    $owner = [Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl = [Security.AccessControl.DirectorySecurity]::new()
    $acl.SetAccessRuleProtection($true, $false)
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new(
        $owner, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
    [IO.Directory]::CreateDirectory($Directory, $acl) | Out-Null
}

function ConvertTo-CertificateFingerprint([string]$Fingerprint) {
    if ($Fingerprint -cnotmatch '\A[0-9A-Fa-f]{64}\z') {
        throw 'Expected a 64-character hexadecimal SHA-256 certificate fingerprint.'
    }
    return $Fingerprint.ToUpperInvariant()
}

function Get-SignerDigest([string]$Path, [string]$PasswordFile) {
    $report = & "$JavaHome\bin\keytool.exe" '-J-Duser.language=en' -list -v -keystore $Path -alias momentumgroves '-storepass:file' $PasswordFile
    $digest = @($report | Select-String '^\s*SHA256:\s+([A-Fa-f0-9:]+)$')
    if ($LASTEXITCODE -or $digest.Count -ne 1 -or !($report -match 'PrivateKeyEntry') -or
        !($report -match '^Owner: CN=MomentumGroves Release$')) { throw 'Invalid production key or password.' }
    return ConvertTo-CertificateFingerprint ($digest[0].Matches[0].Groups[1].Value.Replace(':',''))
}

function Copy-SigningKey($Source, $SourcePass, $Destination, $DestinationPass) {
    if (Test-Path -LiteralPath $Destination) { throw 'Refusing to overwrite an existing key.' }
    $options = @('-importkeystore','-srckeystore',$Source,'-srcstorepass:file',$SourcePass,
        '-destkeystore',$Destination,'-deststoretype','PKCS12','-deststorepass:file',$DestinationPass,
        '-srcalias','momentumgroves','-noprompt')
    & "$JavaHome\bin\keytool.exe" @options > $null
    if ($LASTEXITCODE -or (Get-SignerDigest $Source $SourcePass) -cne (Get-SignerDigest $Destination $DestinationPass)) {
        throw 'Keystore copy or certificate verification failed.'
    }
}

if ($Action -eq 'Verify') {
    $expected = ConvertTo-CertificateFingerprint ([IO.File]::ReadAllText($identity).Trim())
    $report = & "$JavaHome\bin\java.exe" -jar $SignerJar verify --print-certs $Apk
    $digests = @($report | Select-String '^Signer #\d+ certificate SHA-256 digest: ([a-fA-F0-9]{64})$')
    if ($LASTEXITCODE -or $digests.Count -ne 1 -or
        (ConvertTo-CertificateFingerprint $digests[0].Matches[0].Groups[1].Value) -cne $expected -or
        !($report -match '^Signer #1 certificate DN: CN=MomentumGroves Release$')) {
        throw 'Release APK signature or production identity mismatch. Do not distribute.'
    }
    return
}

$temp = Join-Path $Directory ("session-" + [guid]::NewGuid() + ".pass")
$backupPass = "$temp.backup"
try {
    if ($Action -eq 'RunnerBuild') {
        if (!$env:RUNNER_TEMP -or $Directory -ne "$env:RUNNER_TEMP\mobile-signing" -or
            $env:BUILD_NUMBER -notmatch '^[1-9][0-9]{0,9}$' -or
            $env:DISPLAY_VERSION -notmatch '^[0-9]+(\.[0-9]+){1,3}$' -or
            [string]::IsNullOrWhiteSpace($env:ANDROID_KEYSTORE_PASSWORD) -or
            $env:ANDROID_KEYSTORE_PASSWORD -match '[\r\n]') {
            throw 'Invalid runner signing configuration.'
        }
        $expected = ConvertTo-CertificateFingerprint $env:ANDROID_CERTIFICATE_SHA256
        New-SigningDirectory
        [IO.File]::WriteAllBytes($store, [Convert]::FromBase64String($env:ANDROID_KEYSTORE_BASE64))
        [IO.File]::WriteAllText($identity, $expected)
        $password = ConvertTo-SecureString $env:ANDROID_KEYSTORE_PASSWORD -AsPlainText -Force
        $env:ANDROID_KEYSTORE_BASE64 = $env:ANDROID_KEYSTORE_PASSWORD = $null
    }
    if ($Action -in 'Initialize','Restore') {
        if ($Action -eq 'Restore' -and (!$BackupPath -or ![IO.File]::Exists($BackupPath))) {
            throw 'Provide an existing offline backup.'
        }
        New-SigningDirectory
        $random = [byte[]]::new(36)
        [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($random)
        $password = ConvertTo-SecureString ([Convert]::ToBase64String($random)) -AsPlainText -Force
        [IO.File]::WriteAllText($protected, (ConvertFrom-SecureString $password))
    }
    if ($Action -ne 'RunnerBuild') {
        if (!(Test-Path -LiteralPath $protected)) { throw 'Production signing is not provisioned. See Mobile/docs/mobile-updates.md.' }
        $password = ConvertTo-SecureString ([IO.File]::ReadAllText($protected))
    }
    # apksigner consumes one line for the store and another for the private key.
    $credential = [Net.NetworkCredential]::new('', $password)
    [IO.File]::WriteAllLines($temp, [string[]]@($credential.Password, $credential.Password))
    if ($Action -in 'Backup','Restore') {
        if (!$BackupPath -or ![IO.Path]::IsPathRooted($BackupPath)) { throw 'Provide an absolute offline backup path.' }
        $pass = Read-Host 'Offline backup passphrase (at least 24 characters)' -AsSecureString
        if ($pass.Length -lt 24) { throw 'Backup passphrase is too short.' }
        if ($Action -eq 'Backup') {
            $confirm = Read-Host 'Repeat backup passphrase' -AsSecureString
            if ([Net.NetworkCredential]::new('', $pass).Password -cne [Net.NetworkCredential]::new('', $confirm).Password) {
                throw 'Backup passphrases differ.'
            }
        }
        [IO.File]::WriteAllText($backupPass, [Net.NetworkCredential]::new('', $pass).Password)
    }
    if ($Action -eq 'Initialize') {
        $options = @('-genkeypair','-storetype','PKCS12','-keystore',$store,'-alias','momentumgroves',
            '-keyalg','RSA','-keysize','4096','-sigalg','SHA256withRSA','-validity','12000',
            '-dname','CN=MomentumGroves Release','-storepass:file',$temp,'-noprompt')
        & "$JavaHome\bin\keytool.exe" @options > $null
        if ($LASTEXITCODE) { throw 'Production key generation failed.' }
    } elseif ($Action -eq 'Restore') {
        Copy-SigningKey $BackupPath $backupPass $store $temp
    }
    $digest = Get-SignerDigest $store $temp
    if ($Action -in 'Initialize','Restore') {
        [IO.File]::WriteAllText($identity, $digest)
        Write-Host 'Production signing provisioned. Back up the key before distribution.'
        return
    }
    $expected = ConvertTo-CertificateFingerprint ([IO.File]::ReadAllText($identity).Trim())
    if ($digest -cne $expected) { throw 'Production signer mismatch.' }
    if ($Action -eq 'Backup') {
        Copy-SigningKey $store $temp $BackupPath $backupPass
        return
    }
    $dotnet = "$HOME\.dotnet\dotnet.exe"
    if (!(Test-Path $dotnet)) { $dotnet = 'dotnet' }
    $options = @('-c','Release','-p:AndroidPackageFormats=apk',
        '-t:SignAndroidPackage',"-p:MobileSigningDirectory=$Directory","-p:MobileSigningPasswordFile=$temp")
    if ($Action -eq 'RunnerBuild') {
        $dotnet = 'dotnet'
        $options += @("-p:ApplicationVersion=$env:BUILD_NUMBER","-p:ApplicationDisplayVersion=$env:DISPLAY_VERSION",
            "-p:JavaSdkDirectory=$JavaHome","-p:AndroidSdkDirectory=$env:ANDROID_HOME")
    }
    & $dotnet build "$PSScriptRoot\..\..\Mobile\MomentumGroves.Mobile.csproj" @options
    if ($LASTEXITCODE) { throw 'Production build failed.' }
} finally {
    foreach ($file in $temp,$backupPass) {
        if ([IO.File]::Exists($file)) { [IO.File]::Delete($file) }
    }
}
