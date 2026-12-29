# Synthetic reporting checks. No application, test host, database or external tools.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/CoverageMerge.ps1"
$repositoryRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
$projects = [ordered]@{
    'MomentumGroves.Core' = 'MomentumGroves.Core'
    'MomentumGroves.Mobile' = 'Mobile'
    'MomentumGroves.Batch' = 'MomentumGroves.Batch'
    'MomentumGroves.BatchManager' = 'MomentumGroves.BatchManager'
    'MomentumGroves.Browser' = 'MomentumGroves.Browser'
}

function Assert-Equal($Actual, $Expected, [string] $Scenario) {
    if ($Actual -cne $Expected) { throw "$Scenario expected $Expected, received $Actual." }
}

function New-ModuleFixture([string] $Assembly, [string] $Path, [int] $First, [int] $Second) {
    $fixture = [xml]@"
<Module>
  <ModuleName>$Assembly</ModuleName>
  <Files><File uid="7" fullPath="$Path" /></Files>
  <Classes><Class><FullName>Example.Calculator</FullName><Methods>
    <Method cyclomaticComplexity="2" sequenceCoverage="0" branchCoverage="0">
      <Name>System.Int32 Example.Calculator::Select(System.Boolean)</Name>
      <FileRef uid="7" />
      <SequencePoints>
        <SequencePoint fileid="7" sl="12" ordinal="0" vc="$First" />
        <SequencePoint fileid="7" sl="13" ordinal="1" vc="$Second" />
      </SequencePoints>
      <BranchPoints>
        <BranchPoint fileid="7" sl="12" ordinal="0" offset="3" offsetend="5" path="0" vc="$First" />
        <BranchPoint fileid="7" sl="12" ordinal="1" offset="3" offsetend="8" path="1" vc="$Second" />
      </BranchPoints>
    </Method>
  </Methods></Class></Classes>
</Module>
"@
    return $fixture.DocumentElement
}

$union = New-CoverageUnion
Add-CoverageModule $union (New-ModuleFixture 'MomentumGroves.Core' 'C:\agent\MomentumGroves.Core\Rules.cs' 1 0)
Add-CoverageModule $union (New-ModuleFixture 'MomentumGroves.Core' '/_/MomentumGroves.Core/Rules.cs' 2 0)
Complete-CoverageUnion $union
$method = $union.Document.SelectSingleNode('//Method')
Assert-Equal $method.sequenceCoverage '50' 'Repeated line hits'
Assert-Equal $method.branchCoverage '50' 'Repeated hits on the same path'
Assert-Equal $method.crapScore '2.5' 'Complexity two with half of the lines unvisited'
Assert-Equal ($method.SelectSingleNode('SequencePoints/SequencePoint').vc) '3' 'Visit counts'
Add-CoverageModule $union (New-ModuleFixture 'MomentumGroves.Core' 'MomentumGroves.Core/Rules.cs' 0 1)
Complete-CoverageUnion $union
Assert-Equal $union.Methods.Count 1 'One shared method'
Assert-Equal $method.sequenceCoverage '100' 'Complementary lines'
Assert-Equal $method.branchCoverage '100' 'Complementary branches on one line'
Assert-Equal ($method.SelectSingleNode('SequencePoints/SequencePoint').bev) '2' 'Covered exits'
Assert-Equal $method.crapScore '2' 'Fully covered method retains its complexity'

$portable = New-CoverageUnion
Add-CoverageModule $portable (New-ModuleFixture 'MomentumGroves.Mobile.Tests' 'Mobile/tests/Fixture.cs' 1 1)
Add-CoverageModule $portable (New-ModuleFixture 'MomentumGroves.Mobile.Tests' 'Mobile/tests/obj/Generated.cs' 1 1)
Assert-Equal $portable.Modules.Count 0 'Fixture-only attachment supplies no Mobile data'
Add-CoverageModule $portable (New-ModuleFixture 'MomentumGroves.Mobile.Tests' '/build/Mobile/src/Service/Sync.cs' 1 0)
Add-CoverageModule $portable (New-ModuleFixture 'MomentumGroves.Mobile' 'Mobile/src/Service/Sync.cs' 0 1)
Add-CoverageModule $portable (New-ModuleFixture 'MomentumGroves.BatchManager' 'MomentumGroves.Batch/Configuration/Store.cs' 1 0)
Add-CoverageModule $portable (New-ModuleFixture 'MomentumGroves.Batch' 'MomentumGroves.Batch/Configuration/Store.cs' 0 1)
Add-CoverageModule $portable (New-ModuleFixture 'MomentumGroves.Browser' 'MomentumGroves.Browser/NutritionExports.cs' 0 0)
Complete-CoverageUnion $portable
Assert-Equal $portable.Modules.Count 3 'Physical ownership of linked source'
Assert-Equal $portable.Methods.Count 3 'Repeated signatures from different sources remain distinct'
$operations = New-CoverageUnion
Add-CoverageModule $operations (New-ModuleFixture 'MomentumGroves.Operations.Tests' 'tests/MomentumGroves.Operations.Tests/Fixture.cs' 1 1)
Assert-Equal $operations.Modules.Count 0 'Operations tests are not production'
foreach ($owner in 'MomentumGroves.Batch', 'MomentumGroves.BatchManager') {
    Add-CoverageModule $operations (New-ModuleFixture 'MomentumGroves.Operations.Tests' "/build/$owner/Models/Job.cs" 1 0)
    Add-CoverageModule $operations (New-ModuleFixture $owner "$owner/Models/Job.cs" 0 1)
    Assert-Equal ($operations.Modules[$owner].SelectNodes('.//Method').Count) 1 'One physical operations method'
}
Assert-Equal ($portable.Modules['MomentumGroves.Mobile'].SelectSingleNode('.//Method').sequenceCoverage) '100' 'Mobile union'
Assert-Equal ($portable.Modules['MomentumGroves.Batch'].SelectSingleNode('.//Method').branchCoverage) '100' 'Shared Batch file'
Assert-Equal ($portable.Modules['MomentumGroves.Browser'].SelectSingleNode('.//Method').crapScore) '6' 'Unvisited Browser risk'

$incompatible = New-ModuleFixture 'MomentumGroves.Core' 'MomentumGroves.Core/Rules.cs' 1 1
$incompatible.SelectSingleNode('.//BranchPoint').SetAttribute('offsetend', '99')
try {
    Add-CoverageModule $union $incompatible
    throw 'Changed branch layout was accepted.'
}
catch {
    if ($_.Exception.Message -notlike 'Incompatible coverage points*') { throw }
}

$legacy = [xml]@'
<coverage><sources><source>/previous/</source></sources><packages>
  <package name="MomentumGroves.Mobile.Tests"><classes>
    <class filename="repo/Mobile/src/Data/Food.cs"><lines><line number="2" hits="0" /></lines></class>
    <class filename="repo/Mobile/tests/MomentumGroves.Mobile.Tests/Test.cs"><lines><line number="3" hits="1" /></lines></class>
  </classes></package>
</packages></coverage>
'@
Convert-CoberturaSources $legacy
Assert-Equal ($legacy.SelectNodes('//class').Count) 1 'Legacy fixture omission'
Assert-Equal ($legacy.SelectSingleNode('//package').GetAttribute('name')) 'MomentumGroves.Mobile' 'Legacy ownership'
Assert-Equal ($legacy.SelectSingleNode('//class').filename) 'Mobile/src/Data/Food.cs' 'Legacy path normalization'
Assert-Equal ($legacy.SelectSingleNode('//line').hits) '0' 'Uncovered source survives legacy import'
