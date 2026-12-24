$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/version.ps1"
. "$PSScriptRoot/../Web/release-history.ps1"
. "$PSScriptRoot/../MobileUpdates/build-number.ps1"

function Assert-Equal($Actual, $Expected) {
    if ($Actual -cne $Expected) { throw "Expected '$Expected', received '$Actual'." }
}

function Assert-Rejected([scriptblock]$Operation, [string]$Message) {
    try { & $Operation } catch {
        if ($_.Exception.Message -like $Message) { return }
        throw
    }
    throw "Expected rejection matching '$Message'."
}

function Assert-Plan([string[]]$Labels, [string]$Mobile, [string]$Web) {
    $plan = Get-ReleaseIncrements $Labels
    $mobileVersion = if ($plan.ContainsKey('mobile')) { Get-NextReleaseVersion '2.2' $plan.mobile } else { '' }
    $webVersion = if ($plan.ContainsKey('web')) { Get-NextReleaseVersion '1.7' $plan.web } else { '' }
    Assert-Equal $mobileVersion $Mobile
    Assert-Equal $webVersion $Web
}

Assert-Plan @() '' ''
Assert-Plan @('version:mobile-patch') '2.2.1' ''
Assert-Plan @('version:web-patch') '' '1.7.1'
Assert-Plan @('version:shared-patch','version:mobile-patch') '2.2.1' '1.7.1'
Assert-Plan @('version:shared-patch') '2.2.1' '1.7.1'
Assert-Plan @('version:mobile-patch','release:web') '2.2.1' '1.8'
Assert-Plan @('version:web-patch','version:mobile-major') '3.0' '1.7.1'
Assert-Plan @('release:shared','version:web-major') '2.3' '2.0'
Assert-Plan @('version:mobile-major','release:mobile') '3.0' ''
Assert-Plan @('release:web') '' '1.8'
Assert-Plan @('release:shared') '2.3' '1.8'
Assert-Rejected { Get-ReleaseIncrements @('version:mobile-major','version:shared-patch') } 'Conflicting mobile*'
Assert-Rejected { Get-ReleaseIncrements @('version:web-patch','release:shared') } 'Conflicting web*'
Assert-Rejected { Get-ReleaseIncrements @('version:mobile-patch','release:mobile') } 'Conflicting mobile*'

Assert-Equal (Get-NextReleaseVersion '2.2.1' patch) '2.2.2'
Assert-Equal (Get-NextReleaseVersion '2.2.9' patch) '2.2.10'
Assert-Equal (Get-NextReleaseVersion @('2.2.10','2.2','2.2.9') patch) '2.2.11'
Assert-Equal (Get-NextReleaseVersion '2.2.2' minor) '2.3'
Assert-Equal (Get-NextReleaseVersion '2.2.2' major) '3.0'
Assert-Equal (Get-NextReleaseVersion @('1.10','1.9.9') minor) '1.11'
Assert-Equal (Get-WebTagVersion 'web-v1.7') '1.7'
Assert-Equal (Get-WebTagVersion 'web-patch-1.7.10') '1.7.10'
Assert-Rejected { Get-WebTagVersion 'web-v1.7.1' } 'Noncanonical*'
foreach ($invalid in '1.7.0','1.7.01','1.7.65535','1.7.1.1','0.0') {
    Assert-Rejected { Assert-WebVersion $invalid } 'Invalid*'
}

# Exercise the production history reader without repository or network access.
$sha = 'a' * 40
function Get-MobileList([string]$Endpoint) {
    if ($Endpoint -eq 'releases?per_page=100') {
        return @{ id=12; draft=$true; prerelease=$false; tag_name='v2.2.8'; assets=@() }
    }
    if ($Endpoint -ne 'git/matching-refs/tags/') { throw 'Unexpected metadata request.' }
    foreach ($name in 'mobile-build-100','v2.2','mobile-build-version-2.2.9') {
        @{ ref="refs/tags/$name"; object=@{ sha=$sha; type='commit' } }
    }
}

function New-MobileTag([string]$Name, [string]$Sha) {
    Assert-Equal $Name 'mobile-build-101'
    Assert-Equal $Sha ('a' * 40)
}

$env:RELEASE_SHA = $sha
$env:GITHUB_EVENT_NAME = 'push'
Assert-Rejected { Get-MobileHistory -ForRelease } 'This commit already*'
$history = Get-MobileHistory -ForRelease -ReservedVersion '2.2.9'
Assert-Equal (Get-NextReleaseVersion $history.Versions patch) '2.2.9'
$env:GITHUB_EVENT_NAME = 'workflow_dispatch'
$env:GITHUB_RUN_ATTEMPT = '1'
$history = Get-MobileHistory -ForRelease
Assert-Equal (Get-NextReleaseVersion $history.Versions patch) '2.2.10'
Assert-Equal (New-MobileReservation -Floor 8 -History $history -Sha $sha) 101
$env:GITHUB_RUN_ATTEMPT = '2'
Assert-Rejected { Get-MobileHistory -ForRelease } 'This commit already*'
