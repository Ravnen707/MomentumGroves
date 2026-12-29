$ErrorActionPreference = 'Stop'
$results = Join-Path $env:RUNNER_TEMP 'results'
$summary = Join-Path $env:RUNNER_TEMP 'ci-summary.md'
$valid = $true

function Write-CoverageSummary([string[]] $Files) {
    & "$PSScriptRoot/../docs/Reports/Coverage/GenerateCoverageReport.ps1" -CoverageFiles $Files -NoOpen
    $coverage = [xml]::new()
    $coverage.XmlResolver = $null
    $coverage.Load((Resolve-Path "$PSScriptRoot/../docs/Reports/Coverage/Report/Summary.xml").Path)
    Add-Content $summary "`n| Assembly | Lines hit / total | Branches hit / total |`n|---|---:|---:|"
    foreach ($suffix in '', '.Core', '.Browser', '.Mobile', '.Infrastructure', '.Infrastructure.Server', '.Batch', '.BatchManager') {
        $name = "MomentumGroves$suffix"
        $stats = $coverage.SelectSingleNode("/CoverageReport/Coverage/Assembly[@name='$name']")
        $lines = 'Unmeasured'
        $branches = 'Unmeasured'
        if ([long]$stats.coverablelines -gt 0) { $lines = "$([long]$stats.coveredlines) / $([long]$stats.coverablelines)" }
        if ([long]$stats.totalbranches -gt 0) { $branches = "$([long]$stats.coveredbranches) / $([long]$stats.totalbranches)" }
        Add-Content $summary "| $name | $lines | $branches |"
    }
}

# Only fixed labels and numeric counters may leave the runner.
Set-Content $summary "## Test results`n`n| Suite | Passed | Failed | Skipped |`n|---|---:|---:|---:|"
try {
    foreach ($suite in 'mobile', 'operations', 'UnitTests', 'PlaywrightTests', 'typescript') {
        $xml = [xml]::new()
        $xml.XmlResolver = $null
        $path = if ($suite -eq 'typescript') { 'typescript.xml' } else { "$suite/tests.trx" }
        if (!(Test-Path -LiteralPath "$results/$path" -PathType Leaf)) {
            Add-Content $summary "| $suite | Missing results | - | - |"
            $valid = $false
            continue
        }
        try {
            $xml.Load("$results/$path")
        } catch {
            Add-Content $summary "| $suite | Unreadable results | - | - |"
            $valid = $false
            continue
        }
        if ($suite -eq 'typescript') {
            $skipped = [int]$xml.testsuites.skipped
            $failed = [int]$xml.testsuites.failures + [int]$xml.testsuites.errors
            $passed = [int]$xml.testsuites.tests - $skipped - $failed
        } else {
            $counts = $xml.TestRun.ResultSummary.Counters
            $passed = [int]$counts.passed
            $failed = [int]$counts.failed + [int]$counts.error
            $skipped = [int]$counts.total - $passed - $failed
        }
        Add-Content $summary "| $suite | $passed | $failed | $skipped |"
        if ($passed -le 0 -or $failed -ne 0) { $valid = $false }
    }

    Add-Content $summary "`n## Managed coverage`n`nAndroid application unmeasured. Portable Mobile tests link source files and do not instrument the APK. Browser probes do not trace WebAssembly. Operations measures linked Batch and BatchManager sources. Windows hosting runs in a separate advisory job."
    $files = foreach ($suite in 'UnitTests', 'PlaywrightTests', 'mobile', 'operations') {
        $reports = @()
        if (Test-Path -LiteralPath "$results/$suite" -PathType Container) {
            $reports = @(Get-ChildItem -LiteralPath "$results/$suite" -Recurse -File -Filter coverage.opencover.xml)
        }
        if (!$reports.Count) {
            Add-Content $summary "`n$suite coverage unavailable. Totals include only available attachments."
            $valid = $false
            continue
        }
        $reports.FullName
    }
    if ($files) {
        Write-CoverageSummary -Files $files
    }
} catch {
    Add-Content $summary "`nReport incomplete. See the validation steps for diagnostics."
    if ($env:VALIDATION_STATUS -ne 'failure') { throw }
    # GitHub's pwsh wrapper propagates the last native exit code even after a caught error.
    exit 0
} finally {
    Get-Content $summary | Add-Content $env:GITHUB_STEP_SUMMARY
}
if (!$valid -and $env:VALIDATION_STATUS -ne 'failure') {
    throw 'Required test results or coverage missing, failed or incomplete. See test steps.'
}
