# Tests

Use the .NET 10 SDK and run the commands below from the monorepo's `Web` directory. Start by building the Web solution.

```powershell
dotnet build MomentumGroves.sln
dotnet test tests/MomentumGroves.UnitTests
```

Run Playwright from the same directory after installing Chromium for the test project.

```powershell
dotnet build tests/MomentumGroves.PlaywrightTests
pwsh tests/MomentumGroves.PlaywrightTests/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet test tests/MomentumGroves.PlaywrightTests
```

NUnit uses temporary SQLite fixtures. .NET Playwright starts its own loopback web host on an available port with temporary SQLite databases, a seeded ingredient, and copies of the app's static assets. The Testing environment loads the build's WebAssembly assets, rejects PostgreSQL, uses ephemeral data protection, and suppresses automatic browser launch. Both projects are included in the solution for discovery in Rider.

Each .NET Playwright mutation test owns a temporary host. NUnit teardown or a scoped host removes its SQLite files and uploads even after assertion failures. First-run coverage starts without seeded databases. The Frida UI test intercepts the release and installation endpoints and never installs a dataset.

### Regression review for issues #34–#37

The original dashboard and calculator tests covered navigation, manual dismissal and example calculations. They never exercised automatic closure after writes. The recipe test stopped at a generic status message and reused a fixed name. A stale list, a duplicate, a stuck editor or a successful write followed by a reload could escape detection. Editing, deletion, failed writes and dependent summaries were missing.

The mutation tests mark the original document before interacting and check it after rendering. They assert row identity, counts and derived values, including diary nutrition, dashboard balance, training history and weight trends. Saving dialogs must close within five seconds. Validation errors and rejected writes must leave drafts usable. Picture retries cover both upload and programme persistence. Recent meals and nutrition ranges are informational. First-run setup intentionally navigates to its result.

Recipe creation is inline. A separate tab checks persistence without replacing the editor. Each deletion requires the generated name and original timestamp together. The stored instant must be within one minute of the creation interval and the displayed minute must match Europe/Copenhagen.

## Browser and smoke test host

The TypeScript and k6 commands use Node.js 24 and the solution's Debug build. The runner starts the built app on an available loopback port, prepares disposable SQLite databases, and removes that workspace after the run. Set `DOTNET_HOST_PATH` to the .NET 10 executable if the shell resolves a different installation.

### k6 smoke test

With the [k6 CLI installed](https://grafana.com/docs/k6/latest/set-up/install-k6/), run this from the `Web` directory. One virtual user runs one iteration and checks the dashboard HTML and the PNG logo. The smoke script expects exactly two HTTP requests. It uses local response-time limits of 1,000 ms for the dashboard and 500 ms for the logo.

```powershell
node tests/run-isolated-web-tests.mjs k6
```

The `k6` and `k6/http` imports are built into k6. If the k6 binary is outside your `PATH`, set `K6_EXECUTABLE` to its full path. In Rider, run the Node command with the repository root as the working directory.

Keep smoke scenarios in `Smoke` and shared code in `Helper` as it becomes useful.

### Playwright TypeScript

Install the locked npm dependencies and Chromium, then run the dashboard browser spec.

```powershell
Set-Location tests/MomentumGroves.PlaywrightTypescriptTests
npm ci
npx playwright install chromium
npm test
```

Add your own `*.spec.ts` files under `Specs`. Put reusable browser actions in `Helper`. The app database is disposable per run. Tests that add records should use unique data and clean up the records they create before other specs run.

Rider's Solution view shows the files explicitly listed in the solution. Use the File System view to see newly created files automatically, or add them as solution items if you want them in the Solution view. Playwright discovers specs from disk.
