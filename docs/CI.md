# Pull request validation

[CI](../.github/workflows/ci.yml) builds PRs into `dev-master` and `main` when opened, reopened, synchronized or retargeted. New full builds supersede older builds for that PR. Manual dispatch validates the selected ref independently. Open a draft PR for early feature feedback.

Title and description edits and label additions or removals run only **CI / Required** in a separate concurrency group. They leave active builds running. The check waits for the latest full CI run for the same PR number, target branch and head SHA. Missing, cancelled or incomplete validation blocks the check. If there is no matching build, reopen the PR to start one.

Every PR check reads the current [release labels](../Automation/Releases/README.md) and compares the selected files against the PR merge base. Regular and major releases require changes to each selected application's `CURRENT_RELEASE.md`. Patches require `CURRENT_PATCH.md`. Conflicting increments for one application fail. A corrected label selection can resolve a documentation-only failure after successful Web and Android validation. Other required failures need a successful full validation.

Full builds run two required build jobs and an advisory Windows batch job in parallel on GitHub-hosted runners with read-only repository access, no persisted checkout credentials, environments or secret inputs. Review workflow changes before approving fork runs. Never use a personal runner or supply production configuration.

- **Web and tests** uses Ubuntu 24.04, .NET 10, Node 24 and PowerShell 7. Debug and Release builds include Core, Browser, Infrastructure and Infrastructure.Server. Debug tests run once each in order, portable Mobile NUnit, Web NUnit, .NET Playwright and TypeScript Playwright. Both Playwright installers use the shared Chromium cache. The existing Testing hosts use ephemeral loopback ports, temporary SQLite data and empty Supabase settings. TypeScript requires the Debug Web binary. No k6 or device tests run.
- **Android Debug** uses Windows Server 2025, .NET 10, MAUI Android, Temurin 21, Android platform 36 and build tools 36.0.0. Debug requires no production key. Release signing stays exclusively in the existing release process.

Both runners select the latest installed .NET 10 feature band. Builds restore NuGet dependencies automatically. An additional Web Release build compiles standalone production code. CI never publishes, reserves versions or invokes CD. The existing label-controlled release workflow remains independent after a production merge.

## Reading a run

Open the failing step for build, installation or test diagnostics. Reporting and upload start only after successful preparation. After a test failure, later suites can still run and reporting summarizes available results, marking missing coverage unavailable. The original failure remains blocking. Missing results, missing coverage attachments or reporting errors also fail an otherwise successful run.

The job summary and seven-day `ci-summary` artifact contain suite totals and merged line and branch counts. Missing results identify suites that could not report. Only fixed labels and numeric metrics are exported. Raw TRX, JUnit, OpenCover, source HTML, configuration, databases, screenshots and traces stay off the artifact. Early failures or cancellation can leave partial or absent reports.

Coverlet collects OpenCover from both Web .NET suites and portable Mobile NUnit. ReportGenerator consumes their combined points. The report lists linked Mobile production sources separately from test fixtures. Browser managed probes cannot trace WebAssembly execution. Android, TypeScript and the separate Batch job supply no runtime coverage to this report. Empty instrumented paths are uncovered. Missing instrumentation is unmeasured. There is no percentage threshold.

## Ruleset rollout

1. Before enabling enforcement, verify actual PR runs on both targets, including the hosted SDK installs, Linux paths, isolated Chromium hosts, all four suite totals and sanitized artifact. Verify build/test failures, skipped dependencies and cancellation cannot produce a green gate. Confirm a superseding run replaces the cancelled result.
2. In Settings → Rules → Rulesets, target each permanent branch by exact name. Require a pull request and require status checks to pass. Select the observed **CI / Required** job from GitHub Actions on both branches. The workflow name is also CI. Verify the exact check context in the picker before activation. Only this aggregate is required. It always evaluates both job results and accepts only two successes.
3. Keep squash merges into `dev-master` and regular merge commits from `dev-master` into `main`. Retain existing release protections and labels. CI does not enforce source branch or choose a release. No merge queue trigger is configured.

## Local equivalents

Use a clean disposable checkout without credentials, personal data or environment files. From the repository root with .NET 10 selected, run these PowerShell commands for compilation only.

```powershell
dotnet build Web/MomentumGroves.csproj -c Debug
dotnet build Web/MomentumGroves.csproj -c Release
dotnet build Web/MomentumGroves.csproj -c Release -p:StandaloneWeb=true
dotnet build Web/tests/MomentumGroves.UnitTests -c Debug
dotnet build Web/tests/MomentumGroves.PlaywrightTests -c Debug
dotnet build Mobile/tests/MomentumGroves.Mobile.Tests -c Debug
dotnet workload install maui-android
& "$env:ANDROID_HOME/cmdline-tools/latest/bin/sdkmanager.bat" platform-tools 'platforms;android-36' 'build-tools;36.0.0'
dotnet build Mobile/MomentumGroves.Mobile.csproj -c Debug "-p:JavaSdkDirectory=$env:JAVA_HOME" "-p:AndroidSdkDirectory=$env:ANDROID_HOME"
```

Only with explicit local test permission, use the following after compilation. The coverage command runs both Web .NET suites and portable Mobile NUnit, and builds BatchManager and Batch for managed probes. Do not run those suites separately. CI uses import mode instead to retain test counts.

```powershell
$ts = 'Web/tests/MomentumGroves.PlaywrightTypescriptTests'
npm ci --prefix $ts
pwsh -File Web/tests/MomentumGroves.PlaywrightTests/bin/Debug/net10.0/playwright.ps1 install --with-deps chromium
npm exec --prefix $ts -- playwright install chromium
./docs/Reports/Coverage/GenerateCoverageReport.ps1 -Collect -NoOpen
npm test --prefix $ts -- --forbid-only
```
