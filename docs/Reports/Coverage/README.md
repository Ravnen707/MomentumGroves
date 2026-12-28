# MomentumGroves solution coverage

## Generate and open a fresh report

From the repository root in PowerShell, run this command when authorized to build and collect the four managed suites.

```powershell
.\docs\Reports\Coverage\GenerateCoverageReport.ps1 -Collect
```

**`-Collect`** runs Web NUnit, .NET Playwright, portable Mobile NUnit and Operations NUnit in Debug. It also builds BatchManager and its Batch dependency to discover instrumentable code, without launching either application. The Web build supplies Browser. The command opens the new HTML unless you add `-NoOpen`. No manual result paths are needed.

Prerequisites are the .NET 10 SDK, the Playwright browser binaries and access to the configured NuGet sources for the first restore. On Windows the script prefers a .NET 10 SDK installed under `$HOME\.dotnet` when available. Otherwise it uses `dotnet` on PATH. The [tool manifest](.config/dotnet-tools.json) pins ReportGenerator 5.5.12. All four projects use Coverlet collector 10.1.1. Building the WPF coverage input requires the Windows desktop targeting pack, which the SDK can restore with Windows targeting enabled. Use a checkout path without commas or semicolons.

If Chromium has not been installed for the current Playwright version, run this one-time setup with .NET 10 on PATH and PowerShell 7 available.

```powershell
dotnet build .\Web\tests\MomentumGroves.PlaywrightTests\MomentumGroves.PlaywrightTests.csproj -c Debug
pwsh .\Web\tests\MomentumGroves.PlaywrightTests\bin\Debug\net10.0\playwright.ps1 install chromium
```

## Read the report

[Open the last successful report](Report/index.html) without running tests or generating anything. The full path from the repository root is `docs/Reports/Coverage/Report/index.html`. Keep the entire folder together for offline access to scripts, styles and source pages.

1. Read the original ReportGenerator summary cards for aggregate line and branch metrics, totals and coverage date. The footer records when the report was generated.
2. Below the cards, **Application projects** lists all eight production projects with covered counts, denominators, percentages and bars when available. This table uses the same merged data as the cards, available in `Report/Summary.xml`.
3. Use **Risk Hotspots** where available and **Coverage** for the native interactive breakdown. Group by assembly or namespace, expand the hierarchy, filter names and sort columns. Open a class and follow the file or method links to inspect highlighted lines and branch indicators.
4. Check the measured project list and denominators before comparing runs. The aggregate describes supplied executable code. A missing runtime or omitted class contributes nothing to the denominator.

The script retains the standard HTML renderer. It inserts the overview outside the summary cards and interactive controls. If updating ReportGenerator, check its HTML headings and XML summary format before changing the pinned version.

## Keeping results separate

- Each collection uses a new `artifacts/coverage/<run-id>/` directory with separate project subdirectories. The script never searches historical `TestResults` trees or previous runs for fresh inputs.
- Coverlet records OpenCover points for MomentumGroves assemblies. No Razor source exclusion is applied. IncludeTestAssembly is enabled for Mobile and Operations so their linked application files are available. The reporter separates production files from fixtures by physical source path.
- All four test commands must succeed and produce attachments. Missing linked Mobile or Operations data stops collection. Check the warnings and the project table for other missing instrumentation. The script builds the new report in a fresh directory, checks its summary and replaces the whole output folder only after processing succeeds. This prevents old class pages from remaining in the new report.
- On failure, review the console and the current run directory. The old report may still be present. Check its date before using it. The prior successful report is moved to `previous-report` under the new run directory on replacement.
- Each collection retains the source attachments. OpenCover processing also stores the combined points in `merged.opencover.xml` for inspection. Do not mix that derived file with the source attachments. Each run stores `Summary.xml` and `scope.json` with the format, time, input hashes and missing assemblies. Compare runs with equivalent source revisions, collector settings, project sets and denominators. Do not mix historical results into a new run to fill a gap. The run folder can include copies of managed binaries and symbols used for instrumentation.
- Git ignores the report and run directories. They may contain source code. Remove unneeded archived runs locally when you no longer need them.

## Regenerate from selected files without running tests

Use `-CoverageFiles` instead of `-Collect`. Pass a single file or an array of matching Coverlet OpenCover XML files. For example, to reuse one specific run, replace the placeholder with its exact directory name.

```powershell
$run = './artifacts/coverage/<run-id>'
$files = @(Get-ChildItem -LiteralPath $run -Recurse -File -Filter coverage.opencover.xml)
if (!$files.Count) { throw 'No OpenCover inputs in this run.' }
.\docs\Reports\Coverage\GenerateCoverageReport.ps1 -CoverageFiles $files.FullName
```

This mode opens the result unless you add `-NoOpen`. It reads temporary copies and leaves supplied XML unchanged. Avoid semicolons in paths. Use matching source revisions, configurations, targets and filters. Import mode trusts your choice of files and cannot determine whether different runs belong together. Never pass an entire historical results tree.

## Project scope and collection limits

The report covers the solution's eight application projects. It does not count test fixtures, SDK dependencies or deployment utilities as application code.

| Project | Evidence and limits |
| --- | --- |
| Web | Managed points from the Web test hosts. Playwright starts an isolated server process. Only visits actually emitted to Coverlet count. |
| Core | Shared points from all four suites. A hit from any compatible host covers the point once. |
| Infrastructure | Authenticated repository and provider code used across Web and Mobile. |
| Infrastructure.Server | Server-side data access present in the Web hosts. |
| Mobile | Physical production files compiled into the portable test assembly. This is partial Mobile coverage. Unlinked MAUI pages, native lifecycle and Android hardware are outside that host. |
| Browser | The Web build's untrimmed managed Browser DLL and symbols are probed by the Playwright collector. The project reference supplies static assets to Web. Calls in Chromium execute in a different runtime. |
| Batch | Portable Operations tests plus managed Debug probe. No Batch job is run by the coverage script. |
| BatchManager | Portable Operations tests plus managed Debug probe. No WPF process is run. The linked Batch configuration source belongs to Batch once. |

A probe makes an assembly available to the collector without executing it. Zero hits on collected points mean zero observed managed visits. If a probe produces no points the assembly is **Not measured**. Never infer Browser hits from Playwright results, JavaScript execution or Core calls. The TypeScript suite has no .NET collector. CI uses the same merge for the four managed suites and probes Browser. Browser builds emit generated JS export sources for line display. Missing generated files prevent source display without removing recorded points. The separate Windows Batch job supplies no attachments to that Ubuntu report.

### Historic imports

Use the same `-CoverageFiles` parameter with matching `coverage.cobertura.xml` files for a legacy run. Keep formats separate. Cobertura stores aggregate branch counts and can lose the identity of complementary exits. Its native merged branches and method risk are indicative only. Use fresh OpenCover data for comparisons requiring exact paths.

## How to interpret the report

- A line or branch is covered if visited at least once. Percentages use merged counts. Missing data adds no denominator. A positive denominator with no visits is zero coverage.
- Identical input files are read once. The OpenCover merge canonicalizes source paths and file IDs, groups by source, type and method signature, and combines matching sequence points and branch paths before rendering. Mismatched layouts for a matching method stop the merge. Supply only reports from the same source revision, target and build configuration. The merger cannot prove revision identity.
- Cyclomatic complexity is Coverlet's per-method estimate from instrumented branches. It is retained once, never summed across suites. It can differ from a source analyzer. For each method the report uses `CRAP = C² × (1 − covered sequence points / total sequence points)³ + C` with that complexity C. The fraction is calculated before display rounding. Review scores of 30 or more alongside the source and the actual measured paths.
- An absent project, an unlinked file or an uninstrumented runtime has no trustworthy method risk. A consolidated percentage is not proof of full solution execution.
- The standalone PowerShell checks in `CoverageMerge.tests.ps1` use synthetic XML and the existing repository assertion style. They can be run separately by the owner without building applications or collecting coverage.
