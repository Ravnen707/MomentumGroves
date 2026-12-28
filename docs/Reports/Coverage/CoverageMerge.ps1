# Coverlet emits the portable Mobile and Operations sources inside the NUnit assembly. Attribute code
# by physical source path, never by namespace (tests also use production namespaces).
function Get-CoverageSource([string] $Assembly, [string] $FileName, [string[]] $Sources) {
    if ([string]::IsNullOrWhiteSpace($FileName)) { throw "Missing source path in $Assembly." }
    $portable = $Assembly -eq 'MomentumGroves.Mobile.Tests'
    if ($portable) { $Assembly = 'MomentumGroves.Mobile' }
    $path = $FileName.Replace('\', '/')
    if ($Assembly -eq 'MomentumGroves.Operations.Tests') {
        if ($path -notmatch '(?:^|/)(MomentumGroves\.Batch(?:Manager)?)/(.+)$') { return }
        $Assembly = $Matches[1]
        $path = "$Assembly/$($Matches[2])"
    }
    if (!$projects.Contains($Assembly)) { return }
    $root = $repositoryRoot.Replace('\', '/') + '/'
    $folder = $projects[$Assembly]
    if ($path.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) {
        $path = $path.Substring($root.Length)
    }
    else {
        # Source roots vary between hosts and between Windows and Unix.
        foreach ($directory in $Sources) {
            if (!$directory -or ![IO.Path]::IsPathRooted($directory) -or $path -match '^\w+:') { continue }
            $candidate = [IO.Path]::GetFullPath([IO.Path]::Combine($directory, $path)).Replace('\', '/')
            if ($candidate.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) {
                $path = $candidate.Substring($root.Length)
                break
            }
        }
        $path = $path -replace '^/_/', ''
        $prefix = if ($Assembly -eq 'MomentumGroves.BatchManager') { 'MomentumGroves\.Batch(?:Manager)?' } else { [regex]::Escape($folder) }
        if ($path -match "(?:^|/)($prefix/.+)$") { $path = $Matches[1] }
        elseif ($path -notmatch '^(?:/|\w+:)' -and !$path.StartsWith('../')) { $path = "$folder/$path" }
    }
    if ($portable -and $path -notmatch '^Mobile/(?:src/|DTO/|Views/|Platforms/|[^/]+\.cs$)') { return }
    if ($path -match '^Mobile/tests/') { return }
    if ($path -match '^MomentumGroves\.Batch/') { $Assembly = 'MomentumGroves.Batch' }
    if ($Assembly -eq 'MomentumGroves.Browser' -and $path -match '/Microsoft\.Interop\.JavaScript\.JSImportGenerator/.+/JSExports\.g\.cs$' -and $path -notmatch '/generated/') {
        $emitted = $path.Replace('/Microsoft.Interop.JavaScript.JSImportGenerator/', '/generated/Microsoft.Interop.JavaScript.JSImportGenerator/')
        if (Test-Path -LiteralPath (Join-Path $repositoryRoot $emitted) -PathType Leaf) { $path = $emitted }
    }
    return @{ Assembly = $Assembly; Path = $path }
}

function New-CoverageUnion {
    return @{
        Document = [xml]'<CoverageSession><Modules /></CoverageSession>'
        Modules = @{}
        Files = @{}
        Classes = [Collections.Generic.Dictionary[string,Xml.XmlElement]]::new([StringComparer]::Ordinal)
        Methods = [Collections.Generic.Dictionary[string,Xml.XmlElement]]::new([StringComparer]::Ordinal)
        Sources = @{}
        InputMethods = 0
    }
}

# A method's IL offsets are comparable only across matching builds. Reject a
# conflicting layout rather than inventing additional decisions or discarding hits.
function Merge-CoveragePoints($Target, $Incoming, [string] $Identity) {
    if ($Target.GetAttribute('cyclomaticComplexity') -ne $Incoming.GetAttribute('cyclomaticComplexity')) {
        throw "Incompatible method complexity for $Identity. Collect one consistent build."
    }
    $points = @{}
    foreach ($point in $Target.SelectNodes('SequencePoints/SequencePoint|BranchPoints/BranchPoint')) {
        $key = "$($point.LocalName):$($point.sl):$($point.GetAttribute('offset')):$($point.GetAttribute('offsetend')):$($point.GetAttribute('path')):$($point.GetAttribute('ordinal'))"
        $points.Add($key, $point)
    }
    foreach ($point in $Incoming.SelectNodes('SequencePoints/SequencePoint|BranchPoints/BranchPoint')) {
        $key = "$($point.LocalName):$($point.sl):$($point.GetAttribute('offset')):$($point.GetAttribute('offsetend')):$($point.GetAttribute('path')):$($point.GetAttribute('ordinal'))"
        if (!$points.ContainsKey($key)) { throw "Incompatible coverage points for $Identity. Collect one consistent build." }
        $existing = $points[$key]
        $existing.SetAttribute('vc', [string]([long]$existing.vc + [long]$point.vc))
        $points.Remove($key)
    }
    if ($points.Count) { throw "Missing coverage points for $Identity. Collect one consistent build." }
}

function Add-CoverageModule($Union, [Xml.XmlElement] $Module) {
    $assembly = $Module.SelectSingleNode('ModuleName').InnerText
    if (!$projects.Contains($assembly) -and $assembly -notin 'MomentumGroves.Mobile.Tests', 'MomentumGroves.Operations.Tests') { return }
    $files = @{}
    foreach ($file in $Module.SelectNodes('Files/File')) {
        $files.Add($file.GetAttribute('uid'), (Get-CoverageSource $assembly ($file.GetAttribute('fullPath')) @()))
    }
    $document = $Union.Document
    foreach ($class in $Module.SelectNodes('Classes/Class')) {
        $className = $class.SelectSingleNode('FullName').InnerText
        foreach ($method in $class.SelectNodes('Methods/Method[SequencePoints/SequencePoint]')) {
            $reference = $method.SelectSingleNode('FileRef').GetAttribute('uid')
            if (!$files.ContainsKey($reference)) { throw "Unresolved source for $className in $assembly." }
            $source = $files[$reference]
            if (!$source) { continue }
            $owner = $source.Assembly
            $path = $source.Path
            $Union.InputMethods++
            $Union.Sources[$assembly] = $true
            if (!$Union.Modules.ContainsKey($owner)) {
                $output = $document.CreateElement('Module')
                $output.InnerXml = "<ModulePath>$owner.dll</ModulePath><ModuleName>$owner</ModuleName><Files/><Classes/>"
                [void]$document.DocumentElement.SelectSingleNode('Modules').AppendChild($output)
                $Union.Modules[$owner] = $output
            }
            $output = $Union.Modules[$owner]
            if (!$Union.Files.ContainsKey($path)) {
                $file = $document.CreateElement('File')
                $file.SetAttribute('uid', [string]($Union.Files.Count + 1))
                $file.SetAttribute('fullPath', $path)
                [void]$output.SelectSingleNode('Files').AppendChild($file)
                $Union.Files[$path] = $file
            }
            $file = $Union.Files[$path]
            if (![object]::ReferenceEquals($file.ParentNode.ParentNode, $output)) { throw "Conflicting ownership for $path." }
            $classKey = "$($file.uid)|$className"
            if (!$Union.Classes.ContainsKey($classKey)) {
                $entry = $document.CreateElement('Class')
                [void]$entry.AppendChild($document.ImportNode($class.SelectSingleNode('FullName'), $true))
                [void]$entry.AppendChild($document.CreateElement('Methods'))
                [void]$output.SelectSingleNode('Classes').AppendChild($entry)
                $Union.Classes.Add($classKey, $entry)
            }
            $identity = "$classKey|$($method.SelectSingleNode('Name').InnerText)"
            if ($Union.Methods.ContainsKey($identity)) {
                Merge-CoveragePoints $Union.Methods[$identity] $method $identity
                continue
            }
            $copy = $document.ImportNode($method, $true)
            $copy.SelectSingleNode('FileRef').SetAttribute('uid', $file.uid)
            foreach ($point in $copy.SelectNodes('.//*[@fileid]')) {
                if ($point.fileid -ne $reference) { throw "Expected a single Coverlet document per method in $identity." }
                $point.SetAttribute('fileid', $file.uid)
            }
            foreach ($obsolete in $copy.SelectNodes('Summary|MethodPoint')) { [void]$copy.RemoveChild($obsolete) }
            [void]$Union.Classes[$classKey].SelectSingleNode('Methods').AppendChild($copy)
            $Union.Methods.Add($identity, $copy)
        }
    }
}

# ReportGenerator consumes OpenCover method attributes. Recalculate them after the
# union so complementary hits influence risk rather than taking the best suite score.
function Complete-CoverageUnion($Union) {
    $culture = [Globalization.CultureInfo]::InvariantCulture
    foreach ($method in $Union.Methods.Values) {
        $lines = $method.SelectNodes('SequencePoints/SequencePoint')
        $covered = $method.SelectNodes('SequencePoints/SequencePoint[@vc > 0]').Count
        $branches = $method.SelectNodes('BranchPoints/BranchPoint')
        $visited = $method.SelectNodes('BranchPoints/BranchPoint[@vc > 0]').Count
        $fraction = $covered / $lines.Count
        $complexity = [int]$method.GetAttribute('cyclomaticComplexity')
        if ($complexity -lt 1) { throw 'Missing Coverlet method complexity.' }
        $risk = $complexity * $complexity * [Math]::Pow(1 - $fraction, 3) + $complexity
        $branchPercent = if ($branches.Count) { 100.0 * $visited / $branches.Count } else { 100.0 }
        $method.SetAttribute('sequenceCoverage', (100.0 * $fraction).ToString('0.######', $culture))
        $method.SetAttribute('branchCoverage', $branchPercent.ToString('0.######', $culture))
        $method.SetAttribute('crapScore', $risk.ToString('0.######', $culture))
        $method.SetAttribute('visited', [string]($covered -gt 0))
        $exits = @{}
        foreach ($branch in $branches) {
            if ([long]$branch.vc -gt 0) { $exits[$branch.sl] = 1 + [int]$exits[$branch.sl] }
        }
        foreach ($line in $lines) {
            $line.SetAttribute('bev', [string][int]$exits[$line.sl])
        }
    }
}

# Historical Cobertura reports have no reliable branch-path identity. Keep their
# native ReportGenerator interpretation separate from fresh OpenCover runs.
function Convert-CoberturaSources([xml] $Coverage) {
    $directories = @($Coverage.SelectNodes('/coverage/sources/source') | ForEach-Object { $_.InnerText })
    $packages = $Coverage.SelectSingleNode('/coverage/packages')
    $groups = @{}
    foreach ($package in @($packages.SelectNodes('package'))) {
        $assembly = $package.GetAttribute('name')
        foreach ($class in @($package.SelectNodes('classes/class[lines/line]'))) {
            $source = Get-CoverageSource $assembly ($class.GetAttribute('filename')) $directories
            if (!$source) { continue }
            $owner = $source.Assembly
            if (!$groups.ContainsKey($owner)) {
                $group = $package.CloneNode($false)
                $group.SetAttribute('name', $owner)
                $groups[$owner] = $group.AppendChild($Coverage.CreateElement('classes'))
                [void]$packages.AppendChild($group)
            }
            $class.SetAttribute('filename', $source.Path)
            [void]$groups[$owner].AppendChild($class)
        }
        [void]$packages.RemoveChild($package)
    }
    foreach ($directory in $Coverage.SelectNodes('/coverage/sources/source')) { $directory.InnerText = $repositoryRoot }
}
