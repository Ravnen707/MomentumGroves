[CmdletBinding(DefaultParameterSetName = 'Collect')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Collect')]
    [switch] $Collect,

    [Parameter(Mandatory, ParameterSetName = 'Import', Position = 0)]
    [ValidateNotNullOrEmpty()]
    [string[]] $CoverageFiles,

    [switch] $NoOpen
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$reportDirectory = Join-Path $PSScriptRoot 'Report'
$runDirectory = Join-Path $repositoryRoot ('artifacts/coverage/' + [guid]::NewGuid().ToString('N'))
$staging = Join-Path $runDirectory 'Report'
$index = Join-Path $staging 'index.html'
$projects = [ordered]@{
    'MomentumGroves'                       = 'Web'
    'MomentumGroves.Batch'                 = 'MomentumGroves.Batch'
    'MomentumGroves.BatchManager'          = 'MomentumGroves.BatchManager'
    'MomentumGroves.Mobile'                = 'Mobile'
    'MomentumGroves.Core'                  = 'MomentumGroves.Core'
    'MomentumGroves.Browser'               = 'MomentumGroves.Browser'
    'MomentumGroves.Infrastructure'        = 'MomentumGroves.Infrastructure'
    'MomentumGroves.Infrastructure.Server' = 'MomentumGroves.Infrastructure.Server'
}

. "$PSScriptRoot/CoverageMerge.ps1"

function New-CoverageProbes {
    # Web builds the Browser static asset project. BatchManager builds Batch.
    # Only instrument private copies of managed output, never published assets.
    $manager = Join-Path $repositoryRoot 'MomentumGroves.BatchManager/MomentumGroves.BatchManager.csproj'
    & $dotnet build $manager -c Debug -p:EnableWindowsTargeting=true | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Batch coverage build failed. No report was published.' }
    $probes = Join-Path $runDirectory 'probes'
    if ($probes.Contains(',')) { throw 'Coverlet probe paths cannot contain commas.' }
    [void][IO.Directory]::CreateDirectory($probes)
    foreach ($assembly in 'MomentumGroves.Browser', 'MomentumGroves.Batch', 'MomentumGroves.BatchManager') {
        $framework = if ($assembly -eq 'MomentumGroves.BatchManager') { 'net10.0-windows' } else { 'net10.0' }
        foreach ($extension in 'dll', 'pdb') {
            $source = Join-Path $repositoryRoot "$assembly/bin/Debug/$framework/$assembly.$extension"
            Copy-Item -LiteralPath $source -Destination $probes
        }
    }
    return $probes
}

function Invoke-CoverageCollection([string] $TestProject, [string] $Probes) {
    $mobile = $TestProject -eq 'MomentumGroves.Mobile.Tests'
    $operations = $TestProject -eq 'MomentumGroves.Operations.Tests'
    $linked = $mobile -or $operations
    $application = if ($operations) { '.' } elseif ($mobile) { 'Mobile' } else { 'Web' }
    $projectFile = Join-Path $repositoryRoot "$application/tests/$TestProject/$TestProject.csproj"
    $results = Join-Path $runDirectory $TestProject
    $configuration = 'DataCollectionRunSettings.DataCollectors.DataCollector.Configuration'
    $collector = @(
        "$configuration.Include=[MomentumGroves*]*"
        "$configuration.Format=opencover"
        "$configuration.IncludeTestAssembly=$linked"
    )
    if ($Probes) { $collector += "$configuration.IncludeDirectory=$Probes" }
    & $dotnet test $projectFile -c Debug --collect 'XPlat Code Coverage' --results-directory $results -- @collector | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$TestProject failed. No report was published." }
    $files = @(Get-ChildItem -LiteralPath $results -Filter 'coverage.opencover.xml' -Recurse -File)
    if (!$files.Count) { throw "No OpenCover attachment from $TestProject. Check the collector output." }
    return $files.FullName
}

function Get-MetricCells([long] $Covered, [long] $Total, [string] $Percent) {
    if ($Total -le 0) { return '<td colspan="3" class="center">N/A</td>' }
    $width = [int][Math]::Round(100.0 * $Covered / $Total)
    $percentText = [System.Net.WebUtility]::HtmlEncode($Percent)
    return @"
<td class="right">$Covered / $Total</td><td class="right">$percentText%</td>
<td><table class="coverage" aria-hidden="true"><tr>
<td class="green covered$width">&nbsp;</td><td class="red covered$(100 - $width)">&nbsp;</td>
</tr></table></td>
"@
}

function Get-ProjectTable([xml] $Summary) {
    $rows = foreach ($assembly in $projects.Keys) {
        $stats = $Summary.SelectSingleNode("/CoverageReport/Coverage/Assembly[@name='$assembly']")
        $label = if ($assembly -eq 'MomentumGroves') { 'MomentumGroves (Web)' } else { $assembly }
        if ($assembly -eq 'MomentumGroves.Mobile' -and $union.Sources.ContainsKey('MomentumGroves.Mobile.Tests')) {
            $label += ' (linked production sources)'
        }
        if (!$stats -or [long]$stats.coverablelines -le 0) {
            $reason = switch ($assembly) {
                'MomentumGroves.Mobile' { 'No linked production lines or Android assembly data.' }
                'MomentumGroves.Browser' { 'No Browser instrumentation. WebAssembly execution is outside the .NET host.' }
                default { 'No instrumented lines in these inputs.' }
            }
            "<tr><td>$label</td><td colspan='6'><strong>Not measured</strong> &mdash; $reason</td></tr>"
            continue
        }
        $lines = Get-MetricCells $stats.coveredlines $stats.coverablelines $stats.coverage
        $branches = Get-MetricCells $stats.coveredbranches $stats.totalbranches $stats.branchcoverage
        "<tr><td>$label</td>$lines$branches</tr>"
    }
    return @"
<h1>Application projects</h1>
<p><strong>$scope</strong> Totals cover instrumented code only. Missing projects are outside the denominator.
Mobile portable tests measure linked production files, not Android execution. Playwright browser and child-server execution
are not independently traced. Browser and Batch probes establish managed code denominators only.</p>
<p>$missing</p>
<p> <strong>0%</strong> means no hits on measured code.
<strong>Not measured</strong> means no line data. <strong>N/A</strong> means no branch denominator.</p>
<div class="table-responsive"><table class="overview table-fixed stripped">
<colgroup><col class="column-min-200" />
<col class="column112" /><col class="column70" /><col class="column112" />
<col class="column112" /><col class="column70" /><col class="column112" /></colgroup>
<thead><tr class="header"><th>Assembly</th><th class="center" colspan="3">Line coverage</th><th class="center" colspan="3">Branch coverage</th></tr>
<tr><th></th><th class="right">Covered / coverable</th><th colspan="2">Percentage</th><th class="right">Covered / total</th><th colspan="2">Percentage</th></tr></thead>
<tbody>$($rows -join [Environment]::NewLine)</tbody></table></div>
"@
}

if ($repositoryRoot.Contains(';')) { throw 'ReportGenerator requires a checkout path without semicolons.' }
$inputs = Join-Path $runDirectory 'normalized'
$seen = @{}
$reports = [Collections.Generic.List[string]]::new()
$sourceDirectories = @($repositoryRoot) + @($projects.Values | ForEach-Object { Join-Path $repositoryRoot $_ })
$dotnet = 'dotnet'
$localSdk = Join-Path $HOME '.dotnet/dotnet.exe'
if ((Test-Path -LiteralPath $localSdk) -and (& $localSdk --version) -match '^10\.') {
    $dotnet = $localSdk
}
if ($PSCmdlet.ParameterSetName -eq 'Collect' -and !$Collect) { throw 'Specify -Collect or -CoverageFiles.' }
[void][IO.Directory]::CreateDirectory($inputs)
Push-Location
try {
    $union = New-CoverageUnion
    $format = $null
    if ($Collect) {
        Set-Location -LiteralPath $repositoryRoot
        Write-Host "Fresh coverage run: $runDirectory"
        $CoverageFiles = @(
            Invoke-CoverageCollection 'MomentumGroves.UnitTests'
            Invoke-CoverageCollection 'MomentumGroves.PlaywrightTests' (New-CoverageProbes)
            Invoke-CoverageCollection 'MomentumGroves.Mobile.Tests'
            Invoke-CoverageCollection 'MomentumGroves.Operations.Tests'
        )
    }
    foreach ($file in $CoverageFiles) {
        $item = Get-Item -LiteralPath $file
        if ($item.PSIsContainer -or $item.Extension -ne '.xml' -or $item.FullName.Contains(';')) {
            throw "Supply a Coverlet OpenCover or Cobertura XML file without semicolons in its path: $file"
        }
        $hash = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash
        if ($seen.ContainsKey($hash)) { continue }
        $seen[$hash] = $true

        $coverage = [xml]::new()
        $coverage.XmlResolver = $null
        $coverage.Load($item.FullName)
        $kind = $coverage.DocumentElement.LocalName
        if ($format -and $format -ne $kind) { throw 'Do not mix legacy Cobertura and OpenCover inputs.' }
        $format = $kind
        if ($coverage.SelectSingleNode('/CoverageSession/Modules')) {
            $before = $union.InputMethods
            foreach ($module in $coverage.SelectNodes('/CoverageSession/Modules/Module')) {
                Add-CoverageModule $union $module
            }
            if ($before -eq $union.InputMethods) {
                if ($Collect) { throw "No production sequence points in fresh attachment: $file" }
                Write-Warning "No production sequence points in $file"
            }
            continue
        }
        if ($Collect -or !$coverage.SelectSingleNode('/coverage/packages')) {
            throw "Expected Coverlet OpenCover or legacy Cobertura XML in: $file"
        }
        Convert-CoberturaSources $coverage
        if (!$coverage.SelectSingleNode('/coverage/packages/package')) {
            Write-Warning "No application lines in $file"
            continue
        }
        $normalized = Join-Path $inputs "$hash.xml"
        $reports.Add($normalized)
        $coverage.Save($normalized)
    }
    if ($format -eq 'CoverageSession') {
        if (!$union.Methods.Count) { throw 'No application sequence points in OpenCover input.' }
        if ($Collect -and !$union.Sources.ContainsKey('MomentumGroves.Operations.Tests')) {
            throw 'Operations attachment contains no linked production methods. Check IncludeTestAssembly and PDB paths.'
        }
        if ($Collect -and !$union.Sources.ContainsKey('MomentumGroves.Mobile.Tests')) {
            throw 'Mobile attachment contains no linked production methods. Check IncludeTestAssembly and PDB paths.'
        }
        Complete-CoverageUnion $union
        $normalized = Join-Path $inputs 'merged.xml'
        $reports.Add($normalized)
        $union.Document.Save($normalized)
        Copy-Item -LiteralPath $normalized -Destination (Join-Path $runDirectory 'merged.opencover.xml')
        $scope = 'Merged Coverlet OpenCover points.'
    }
    else {
        $scope = 'Legacy Cobertura import. Complementary branch hits and merged method risk cannot be verified.'
        Write-Warning $scope
    }
    if (!$reports.Count) { throw 'No application line coverage was found in the supplied files.' }

    Set-Location -LiteralPath $PSScriptRoot
    & $dotnet tool restore
    if ($LASTEXITCODE -ne 0) {
        throw "ReportGenerator tool restore failed with exit code $LASTEXITCODE."
    }

    # Generate both views from the same points and assembly scope.
    $filters = ($projects.Keys | ForEach-Object { "+$_" }) -join ';'
    $summaryFile = Join-Path $staging 'Summary.xml'
    $arguments = @(
        "-reports:$($reports -join ';')"
        "-targetdir:$staging"
        "-sourcedirs:$($sourceDirectories -join ';')"
        '-reporttypes:Html;XmlSummary'
        "-assemblyfilters:$filters"
        '-title:MomentumGroves Code Coverage'
    )
    & $dotnet tool run reportgenerator '--' @arguments
    if ($LASTEXITCODE -ne 0 -or ![IO.File]::Exists($index) -or ![IO.File]::Exists($summaryFile)) {
        throw "ReportGenerator did not produce the HTML and XML summary. Exit code: $LASTEXITCODE."
    }

    $summary = [xml][IO.File]::ReadAllText($summaryFile)
    if (!$summary.SelectSingleNode('/CoverageReport/Coverage/Assembly[@coverablelines > 0]')) {
        throw 'ReportGenerator found no measurable application assemblies.'
    }
    $absent = @($projects.Keys | Where-Object {
        !$summary.SelectSingleNode("/CoverageReport/Coverage/Assembly[@name='$_' and @coverablelines > 0]")
    })
    $missing = ''
    if ($absent.Count) {
        $missing = "Partial report. Missing production data: $($absent -join ', ')."
        Write-Warning $missing
    }
    $table = Get-ProjectTable $summary
    Copy-Item -LiteralPath $summaryFile -Destination (Join-Path $runDirectory 'Summary.xml')
    [ordered]@{
        GeneratedUtc = [DateTime]::UtcNow.ToString('o')
        Collection = [bool]$Collect
        Format = $format
        Inputs = @($seen.Keys)
        Missing = $absent
        Scope = $scope
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $runDirectory 'scope.json') -Encoding UTF8
    $sourcePrefix = [System.Net.WebUtility]::HtmlEncode($repositoryRoot + [IO.Path]::DirectorySeparatorChar)
    $anchorPrefix = $repositoryRoot -replace '[^a-zA-Z0-9]', ''
    foreach ($page in Get-ChildItem -LiteralPath $staging -Filter '*.html' -File) {
        $html = [IO.File]::ReadAllText($page.FullName)
        $portableHtml = $html.Replace($sourcePrefix, '').Replace('href="#' + $anchorPrefix, 'href="#').Replace('id="' + $anchorPrefix, 'id="')
        if ($page.FullName -eq $index) {
            # Keep the native summary cards first. Insert a sibling section before
            # the next heading, outside the cards and interactive report elements.
            $cards = $portableHtml.IndexOf('<div class="card-group">', [StringComparison]::Ordinal)
            if ($cards -lt 0) { throw 'Could not locate the ReportGenerator summary cards.' }
            $heading = $portableHtml.IndexOf('<h1>', $cards, [StringComparison]::Ordinal)
            if ($heading -lt 0) { throw 'Could not locate the section after the summary cards.' }
            $portableHtml = $portableHtml.Insert($heading, $table + [Environment]::NewLine)
        }
        if ($portableHtml -cne $html) {
            [IO.File]::WriteAllText($page.FullName, $portableHtml)
        }
    }
    # Swap complete directories so obsolete class pages cannot survive a new run.
    $previous = Join-Path $runDirectory 'previous-report'
    if ([IO.Directory]::Exists($reportDirectory)) {
        [IO.Directory]::Move($reportDirectory, $previous)
    }
    try {
        [IO.Directory]::Move($staging, $reportDirectory)
    }
    catch {
        if ([IO.Directory]::Exists($previous) -and ![IO.Directory]::Exists($reportDirectory)) {
            [IO.Directory]::Move($previous, $reportDirectory)
        }
        throw
    }
    $publishedIndex = Join-Path $reportDirectory 'index.html'
    Write-Output $publishedIndex
    if (!$NoOpen) { Start-Process -FilePath $publishedIndex }
}
finally {
    Pop-Location
    foreach ($report in $reports) { [IO.File]::Delete($report) }
    [IO.Directory]::Delete($inputs)
}
