[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string[]] $CoverageFiles
)

$ErrorActionPreference = 'Stop'
$reports = @(foreach ($file in $CoverageFiles) {
    $item = Get-Item -LiteralPath $file
    if ($item.PSIsContainer -or $item.Extension -ne '.xml' -or $item.FullName.Contains(';')) {
        throw "Supply a Cobertura XML file without semicolons in its path: $file"
    }
    $coverage = [xml] [IO.File]::ReadAllText($item.FullName)
    if (-not $coverage.SelectSingleNode('/coverage/packages/package[@name="MomentumGroves"]/classes/class/lines/line')) {
        throw "No MomentumGroves line coverage was found in: $file"
    }
    $item.FullName
})

$reportDirectory = Join-Path $PSScriptRoot 'Report'
$repositoryRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$sourceDirectory = Join-Path $repositoryRoot 'src'
$index = Join-Path $reportDirectory 'index.html'

Push-Location -LiteralPath $PSScriptRoot
try {
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) {
        throw "ReportGenerator tool restore failed with exit code $LASTEXITCODE."
    }

    dotnet tool run reportgenerator "--" "-reports:$($reports -join ';')" "-targetdir:$reportDirectory" `
        "-sourcedirs:$repositoryRoot;$sourceDirectory" '-reporttypes:Html' '-assemblyfilters:+MomentumGroves' `
        '-title:MomentumGroves Code Coverage'
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $index -PathType Leaf)) {
        throw "ReportGenerator did not produce a usable HTML report. Exit code: $LASTEXITCODE."
    }

    # Keep checkout paths out of the source labels and their matching HTML anchors.
    $sourcePrefix = [System.Net.WebUtility]::HtmlEncode($repositoryRoot + [IO.Path]::DirectorySeparatorChar)
    $anchorPrefix = $repositoryRoot -replace '[^a-zA-Z0-9]', ''
    foreach ($page in Get-ChildItem -LiteralPath $reportDirectory -Filter '*.html' -File) {
        $html = [IO.File]::ReadAllText($page.FullName)
        $portableHtml = $html.Replace($sourcePrefix, '').Replace('href="#' + $anchorPrefix, 'href="#').Replace('id="' + $anchorPrefix, 'id="')
        if ($portableHtml -cne $html) {
            [IO.File]::WriteAllText($page.FullName, $portableHtml)
        }
    }

    Write-Output $index
}
finally {
    Pop-Location
}
