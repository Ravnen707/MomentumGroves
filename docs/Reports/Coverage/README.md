# MomentumGroves code coverage

Generate the report locally, then [open the HTML report](Report/index.html). Keep the entire `Report` directory together so the class pages, styles and scripts load from disk. The report needs no server or hosted service. Git ignores the generated report and raw coverage results.

## What the report measures

- **Line coverage** is the share of coverable source lines that ran at least once. The report lists covered, uncovered and coverable lines. Total source lines can also include comments and other lines that cannot be executed.
- **Branch coverage** is the share of instrumented decision outcomes that ran. For example, a test can cover the line containing an `if` while leaving its false outcome untested.

Start with the summary, group the coverage table by namespace, then open a class to inspect its covered and uncovered source lines and branch indicators. The footer shows when ReportGenerator built the HTML. The summary shows the coverage date from the input results.

Use gaps to identify scenarios worth checking, such as invalid input, error handling and boundary cases. High coverage only shows that code ran. Software quality also depends on what tests assert, which inputs they exercise and how well they represent production behavior.

## Generate a fresh report

Use PowerShell from the repository root with the .NET 10 SDK on your PATH. The application and test projects target .NET 10. The script restores the pinned ReportGenerator 5.5.12 local tool using the configured NuGet sources. The initial restore requires access to the tool package.

To collect results with the existing Coverlet collector 10.1.1, run the NUnit unit-test project directly. Use a fresh results directory for each run so older inputs are excluded. The collector settings limit the run to the application assembly and exclude Razor views from this C# coverage snapshot.

```powershell
$resultsDirectory = Join-Path 'artifacts/coverage' ([guid]::NewGuid().ToString())
dotnet test ./tests/MomentumGroves.UnitTests/MomentumGroves.UnitTests.csproj `
    --collect 'XPlat Code Coverage' --results-directory $resultsDirectory -- `
    'DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Include=[MomentumGroves]*' `
    'DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.ExcludeByFile=**/*.cshtml'
```

After the test command succeeds, pass its Cobertura XML to the script.

```powershell
$coverageFiles = @(Get-ChildItem -LiteralPath $resultsDirectory -Recurse -Filter coverage.cobertura.xml -File)
./docs/Reports/Coverage/GenerateCoverageReport.ps1 -CoverageFiles $coverageFiles.FullName
Start-Process ./docs/Reports/Coverage/Report/index.html
```

## Supply existing results

Copy a real Coverlet Cobertura XML file to a local directory such as `artifacts/coverage`, or pass its existing path directly. Use an array of file paths to combine complementary results from the same source revision. Keep the matching source checkout available for source-level annotations.

```powershell
./docs/Reports/Coverage/GenerateCoverageReport.ps1 -CoverageFiles 'artifacts/coverage/coverage.cobertura.xml'
```

The script reads the supplied files, filters the output to the `MomentumGroves` assembly and writes the refreshed HTML to `Report/index.html` and its companion files. It does not execute tests. Double-click `index.html` or use the command above to open the report locally.

## Coverage scope

The NUnit collection command reports instrumented classes from Controllers, Services (`MomentumGroves.Service`), Repositories, Helpers (`MomentumGroves.Helper`) and Models. It runs the unit-test project. Classes without instrumented executable lines may be absent.
