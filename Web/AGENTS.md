# MomentumGroves Web instructions

Apply [root AGENTS.md](../AGENTS.md) in full, including the repository-wide command shortcuts for every git text request. These rules apply to all work under Web/. Root authorization, coding, security, testing and reporting rules remain mandatory.

## Mobile-first development

- For shared functionality, begin Web implementation only after explicit owner acceptance of Mobile and authorization to proceed.
- Inspect approved Mobile behaviour, Core rules and Browser/WebAssembly exports before implementing equivalent functionality. Reuse shared calculations, validation, rounding and business rules; do not recreate them independently in JavaScript or backend services.
- Match functional outcomes, not necessarily UI layout. Preserve intentional Web-specific features and standalone operation.
- Web remains locally hosted and independent of the Android app. Mobile cloud functionality must not require Web or the PC to run.
- Web-only changes follow their authorized scope; do not automatically modify Mobile.

## ASP.NET Core MVC architecture

Maintain clear separation of responsibilities and existing dependency injection; use constructor injection where appropriate.

- Controllers: HTTP requests, input handling, service calls and responses only; no business logic, database queries or unnecessary processing.
- Services: application-specific operations and business logic not already owned by shared Core.
- Models: domain objects, application data, DTOs and records.
- Repositories: data access and persistence operations.
- Views: presentation only.
- Helpers: reusable utilities, conversions and formatting.

Database implementation details must not leak into controllers/views. Do not place business logic in controllers even for small implementations. Follow root model separation and shared-code rules.

## File and folder organization

Backend application code belongs under src/. Follow existing structure:

- src/Controllers
- src/Service
- src/Models
- src/Repositories
- src/Data
- src/Helper

Repositories must not be placed inside Data. Models, records and DTOs require separate appropriately named files. Reuse existing responsibility-specific folders; create new folders only when justified. Correct misplaced files within authorized scope, updating references and namespaces; do not reorganize unrelated files.

## Views, Razor and modal windows

- Keep .cshtml focused on presentation; no business logic, database access or complex processing.
- Use strongly typed view models where appropriate and reusable presentation components when justified.
- Put modal windows and popup dialogs in dedicated partial views under the feature's Modal/ folder. Main views reference partials; do not embed modal markup directly in main pages.
- Example convention: Views/Training/Modal/_CreateExerciseModal.cshtml.
- Use meaningful stable HTML IDs and preserve existing IDs, classes and selectors relied on by JavaScript and Playwright. Inspect references before renaming.

## JavaScript organization

- Organize scripts by feature responsibility, following existing structure (food diary, recipes, weight tracking, training, admin).
- Do not turn app.js into a collection of unrelated implementations or embed large scripts in Razor views.
- Put genuinely reusable functionality in appropriate shared scripts; use shared Browser exports for shared domain rules.
- Use meaningful names; avoid unnecessary globals, duplicated event handlers and duplicated application logic.
- Handle asynchronous operations and expected errors correctly; separate DOM manipulation from unrelated processing.
- Preserve existing event handling and selectors when modifying features.
- Do not introduce JavaScript frameworks or dependencies unless required and explicitly approved.

## CSS and responsive layout

- Organize CSS by feature, using dedicated stylesheets for independent features and appropriate shared stylesheets for common rules.
- Do not accumulate all feature styling in one global stylesheet. Prefer named CSS classes to inline styles and reuse existing rules where appropriate.
- Preserve visual identity, layout and design conventions; do not redesign unrelated components.
- New UI elements must support existing responsive layouts. Runtime/layout verification requires owner authorization.

## Database and data access

- Use appropriate repositories and persistence components; no database queries directly from controllers or views.
- Use parameterized queries; never concatenate untrusted input into SQL.
- Preserve standalone and optional cloud-backed operation, provider boundaries and provider-specific persistence implementations.
- Standalone must not require Supabase. Cloud failures must not silently fall back to local storage.
- Preserve user data, transaction boundaries, concurrency and consistency; avoid unnecessary queries. Migrations must be deliberate and documented, with explicit authorization for execution or destructive changes.
- Keep server migration definitions and shared DTO/RPC contracts compatible with Mobile. Deploy required compatible database changes before dependent releases, only with owner authorization.
- Validate input at boundaries; enforce business rules in services/domain and appropriate persistence layers, not frontend alone.
- Handle or propagate failures and return appropriate HTTP status codes. Use meaningful safe diagnostics; do not hide defects with arbitrary fallbacks.

## Security and dependencies

- Use existing configuration, environment variables or .NET User Secrets as appropriate.
- Never expose server-side credentials to JavaScript, Razor views or Mobile. Preserve authentication, authorization, RLS, database permissions, synchronization keys and certificate validation.
- Follow root dependency rules for NuGet, NPM and other packages. Preserve supported framework and environments; no unrelated upgrades or unauthorized breaking changes.

## NUnit and Playwright

All build/test execution and test-file changes require explicit owner permission under root rules. Use existing NUnit and Playwright/NUnit integration; no new framework without authorization.

- Follow existing test project structure and root NUnit standards. Relevant build commands may be run only with explicit permission and must not execute unauthorized tests.
- Playwright tests must verify meaningful user-facing outcomes, not merely perform interactions.
- Keep browser tests readable; reuse navigation, interaction and verification helpers or page objects where justified, rather than duplicating selectors and operations in every test.
- Use stable selectors, meaningful HTML IDs and appropriate Playwright locators.
- Prefer built-in waiting and assertions (for example, Expect(locator).ToBeVisibleAsync()); fixed delays must not substitute for expected application state.
- Isolate test data and environment from real users. Tests that create data require exact-record cleanup; never delete unrelated data or modify production Supabase.

## Completion

Follow root static verification and concise reporting. Specifically inspect MVC separation, folder placement, Razor partials, JavaScript/CSS organization, selectors, provider boundaries and parity with approved Mobile functionality. Identify affected tests and manual browser checks without executing them unless authorized. Stop for owner Web acceptance before Git or release progression.
