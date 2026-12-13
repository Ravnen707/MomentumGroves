# MomentumGroves solution coverage

## Generate and open a fresh report

From the repository root in PowerShell, run this command when you intend to run both Web test projects.

```powershell
.\docs\Reports\Coverage\GenerateCoverageReport.ps1 -Collect
```

**`-Collect` executes the existing NUnit unit and Playwright projects** in Debug, one at a time. It collects their Cobertura attachments, merges them and opens the HTML report in your default browser. No manual result paths are needed. Add `-NoOpen` for a terminal-only run.

Prerequisites are the .NET 10 SDK, the Playwright browser binaries and access to the configured NuGet sources for the first restore. On Windows the script prefers a .NET 10 SDK installed under `$HOME\.dotnet` when available. Otherwise it uses `dotnet` on PATH. The [tool manifest](.config/dotnet-tools.json) pins ReportGenerator 5.5.12. Both Web test projects already reference Coverlet collector 10.1.1.

If Chromium has not been installed for the current Playwright version, run this one-time setup with .NET 10 on PATH and PowerShell 7 available.

```powershell
dotnet build .\Web\tests\MomentumGroves.PlaywrightTests\MomentumGroves.PlaywrightTests.csproj -c Debug
pwsh .\Web\tests\MomentumGroves.PlaywrightTests\bin\Debug\net10.0\playwright.ps1 install chromium
```

## Read the report

[Open the last successful report](Report/index.html) without running tests or generating anything. The full path from the repository root is `docs/Reports/Coverage/Report/index.html`. Keep the entire folder together for offline access to scripts, styles and source pages.

1. Read the original ReportGenerator summary cards for aggregate line and branch metrics, totals and coverage date. The footer records when the report was generated.
2. Below the cards, **Application projects** lists all six assemblies with covered counts, denominators, percentages and bars when available. This table uses the same merged data as the cards, available in `Report/Summary.xml`.
3. Use **Risk Hotspots** where available and **Coverage** for the native interactive breakdown. Group by assembly or namespace, expand the hierarchy, filter names and sort columns. Open a class and follow the file or method links to inspect highlighted lines and branch indicators.
4. Check the measured project list and denominators before comparing runs. The aggregate describes supplied executable code. A missing runtime or omitted class contributes nothing to the denominator.

The script retains the standard HTML renderer. It inserts the overview outside the summary cards and interactive controls. If updating ReportGenerator, check its HTML headings and XML summary format before changing the pinned version.

## Keeping results separate

- Each collection uses a new `artifacts/coverage/<run-id>/` directory with separate project subdirectories. The script never searches historical `TestResults` trees or previous runs for fresh inputs.
- The collector allows MomentumGroves assemblies and excludes Razor `.cshtml` files, following the original C# snapshot. The reporting step restricts the result to the six exact names below. Test assemblies, framework dependencies and deployment tools are outside this scope.
- Both test commands must succeed and produce usable coverage. The script builds the new report in a fresh directory, checks its summary and replaces the whole output folder only after processing succeeds. This prevents old class pages from remaining in the new report.
- On failure, review the console and the current run directory. The old report may still be present. Check its date before using it. The prior successful report is moved to `previous-report` under the new run directory on replacement.
- Git ignores the report and run directories. They may contain source code. Remove unneeded archived runs locally when you no longer need them.

## Regenerate from selected files without running tests

Use `-CoverageFiles` instead of `-Collect`. Pass a single file or an array of matching Cobertura XML files. For example, to reuse one specific run, replace the placeholder with its exact directory name.

```powershell
$run = './artifacts/coverage/<run-id>'
$files = @(Get-ChildItem -LiteralPath $run -Recurse -File -Filter coverage.cobertura.xml)
if (!$files.Count) { throw 'No Cobertura inputs in this run.' }
.\docs\Reports\Coverage\GenerateCoverageReport.ps1 -CoverageFiles $files.FullName
```

This mode opens the result unless you add `-NoOpen`. It reads temporary copies and leaves supplied XML unchanged. Avoid semicolons in paths. Use matching source revisions, configurations, targets and filters. Import mode trusts your choice of files and cannot determine whether different runs belong together. Never pass an entire historical results tree.

## Project scope and collection limits

The script accepts the following exact Cobertura package names. Test assemblies, framework dependencies and the update server are outside this six-project report. Whether an assembly appears in the measured totals depends on the supplied data.

| Application or library | Assembly | What the existing setup can measure |
|---|---|---|
| Web | `MomentumGroves` | Web unit tests can measure in-process MVC and service code, including controllers, services, repositories, helpers and models with executable lines. |
| Mobile | `MomentumGroves.Mobile` | The portable NUnit project under `Mobile/tests` links selected production files into its **test assembly**. It has no Coverlet collector and does not instrument the Android app. Direct app coverage requires a separate compatible input. |
| Core | `MomentumGroves.Core` | Shared logic can be measured through the Web test hosts when instrumented. Mobile tests also reference Core, but currently produce no Coverlet attachment. |
| Browser | `MomentumGroves.Browser` | Web publishes this WebAssembly project as static assets. Browser execution is outside the .NET test host. The current collector does not provide direct WebAssembly coverage. |
| Infrastructure | `MomentumGroves.Infrastructure` | Shared mapping, serialization and data-access code can contribute through instrumented Web runs. The portable Mobile project also references this library. |
| Infrastructure.Server | `MomentumGroves.Infrastructure.Server` | Web tests and Playwright's in-process SQLite setup can exercise server persistence. Coverage depends on which code the collector actually instruments. |

Playwright's `SqliteWebHost` starts the Web application in a separate process. A passing browser scenario alone establishes neither server-process coverage nor WebAssembly coverage. Do not relabel linked Mobile test code as coverage of the full Android application. Future collection for those runtimes can be included if it produces compatible Cobertura line data with the exact assembly names.

## How to interpret the report

- **Line coverage** is the number of coverable source lines executed at least once divided by all coverable lines represented in the inputs. Total source lines can also include comments and non-executable lines.
- **Branch coverage** measures instrumented decision outcomes. Executing an `if` line can still leave its false outcome untested. **N/A** indicates no reported branch denominator.
- **0%** with a positive denominator means the collector reported executable code with no hits. **Not measured** means no coverable lines were available for the project. Missing projects are excluded from the aggregate. A partial input can also omit individual classes or files.
- **Aggregation** uses one ReportGenerator merge. The script drops byte-identical XML inputs, normalizes recognized checkout and project source paths, and delegates merging of matching assemblies, classes and source lines to ReportGenerator. A shared line hit by two test projects counts once toward covered lines. Percentages use merged counts, never averages of project percentages. Cobertura may preserve only branch counts at a decision, so complementary branch identities cannot always be reconstructed.
- **Comparability** depends on consistent source paths, builds and filters. Avoid combining different revisions, different target builds of a shared library, stale runs or renamed source trees. For best results collect from a single checkout. Review the project list and denominators before comparing runs.
- **Troubleshooting**: a file containing only unrelated packages or no application lines is skipped with a warning. The script stops if no usable application data remains. If a class lacks source annotations, check its Cobertura filename and source root against the checkout.

Use coverage gaps to investigate invalid input, error handling, boundary cases and regressions. Coverage shows what ran. Test quality also depends on the assertions and the scenarios exercised.
