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
    'MomentumGroves.Mobile'                = 'Mobile'
    'MomentumGroves.Core'                  = 'MomentumGroves.Core'
    'MomentumGroves.Browser'               = 'MomentumGroves.Browser'
    'MomentumGroves.Infrastructure'        = 'MomentumGroves.Infrastructure'
    'MomentumGroves.Infrastructure.Server' = 'MomentumGroves.Infrastructure.Server'
}

function Invoke-CoverageCollection([string] $TestProject) {
    $projectFile = Join-Path $repositoryRoot "Web/tests/$TestProject/$TestProject.csproj"
    $results = Join-Path $runDirectory $TestProject
    $collector = @(
        'DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Include=[MomentumGroves*]*'
        'DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.ExcludeByFile=**/*.cshtml'
    )
    # Keep console output out of the list of XML paths returned by this function.
    & $dotnet test $projectFile -c Debug --collect 'XPlat Code Coverage' --results-directory $results -- @collector | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$TestProject failed. No report was published." }
    $files = @(Get-ChildItem -LiteralPath $results -Filter 'coverage.cobertura.xml' -Recurse -File)
    if (!$files.Count) { throw "No Cobertura attachment from $TestProject. Check the collector output." }
    return $files.FullName
}

# Coverlet can use different <sources> roots for the same file in different test hosts.
# Resolve to one checkout-relative name before ReportGenerator matches classes and files.
function Get-SourceName([string] $FileName, [string[]] $Sources, [string] $Project) {
    $relative = $FileName.Replace('\', '/') -replace '^/_/', ''
    $root = $repositoryRoot.Replace('\', '/') + '/'
    $prefix = "$Project/"
    $position = $relative.IndexOf("/$prefix", [StringComparison]::OrdinalIgnoreCase)
    if ($relative.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) {
        return $relative.Substring($root.Length)
    }
    if ($position -ge 0) {
        $relative = $relative.Substring($position + 1)
    }
    if ($relative.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $relative }
    if ($relative -match '^[a-zA-Z]+://') { return $relative }
    foreach ($directory in @($repositoryRoot) + $Sources + @((Join-Path $repositoryRoot $Project))) {
        if (!$directory -or ![IO.Path]::IsPathRooted($directory)) { continue }
        $candidate = [IO.Path]::GetFullPath([IO.Path]::Combine($directory, $relative)).Replace('\', '/')
        if ($candidate.StartsWith($root, [StringComparison]::OrdinalIgnoreCase) -and [IO.File]::Exists($candidate)) {
            return $candidate.Substring($root.Length)
        }
    }
    # Keep generated or unavailable source in the metrics even without annotations.
    return $relative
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
        if (!$stats -or [long]$stats.coverablelines -le 0) {
            $reason = switch ($assembly) {
                'MomentumGroves.Mobile' { 'Portable tests link source files. No Android app coverage was supplied.' }
                'MomentumGroves.Browser' { 'The .NET test host does not collect browser WebAssembly execution.' }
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
<p>Totals include measured code only. <strong>0%</strong> means no hits on measured code.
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
    if ($Collect) {
        Set-Location -LiteralPath $repositoryRoot
        Write-Host "Fresh coverage run: $runDirectory"
        $CoverageFiles = @(
            Invoke-CoverageCollection 'MomentumGroves.UnitTests'
            Invoke-CoverageCollection 'MomentumGroves.PlaywrightTests'
        )
    }
    foreach ($file in $CoverageFiles) {
        $item = Get-Item -LiteralPath $file
        if ($item.PSIsContainer -or $item.Extension -ne '.xml' -or $item.FullName.Contains(';')) {
            throw "Supply a Cobertura XML file without semicolons in its path: $file"
        }
        $hash = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash
        if ($seen.ContainsKey($hash)) { continue }
        $seen[$hash] = $true

        $coverage = [xml]::new()
        $coverage.XmlResolver = $null
        $coverage.Load($item.FullName)
        if (!$coverage.SelectSingleNode('/coverage/packages')) {
            throw "Expected a Cobertura coverage document in: $file"
        }
        $sources = @($coverage.SelectNodes('/coverage/sources/source') | ForEach-Object { $_.InnerText })
        foreach ($package in @($coverage.SelectNodes('/coverage/packages/package'))) {
            $name = $package.GetAttribute('name')
            if (!$projects.Contains($name) -or !$package.SelectSingleNode('classes/class/lines/line')) {
                [void]$package.ParentNode.RemoveChild($package)
                continue
            }
            foreach ($class in $package.SelectNodes('classes/class[@filename]')) {
                $path = Get-SourceName $class.GetAttribute('filename') $sources $projects[$name]
                $class.SetAttribute('filename', $path)
            }
        }
        if (!$coverage.SelectSingleNode('/coverage/packages/package')) {
            if ($Collect) { throw "No application line coverage in fresh input: $file" }
            Write-Warning "Skipping input without line data for the six application assemblies: $file"
            continue
        }
        foreach ($source in $coverage.SelectNodes('/coverage/sources/source')) {
            $source.InnerText = $repositoryRoot
        }
        $normalized = Join-Path $inputs "$hash.xml"
        $reports.Add($normalized)
        $coverage.Save($normalized)
    }
    if (!$reports.Count) { throw 'No application line coverage was found in the supplied files.' }

    Set-Location -LiteralPath $PSScriptRoot
    & $dotnet tool restore
    if ($LASTEXITCODE -ne 0) {
        throw "ReportGenerator tool restore failed with exit code $LASTEXITCODE."
    }

    # Use one merge for both views. Never add per-run counts or average percentages.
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
    $table = Get-ProjectTable $summary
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
