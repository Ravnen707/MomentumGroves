# MomentumGroves Web instructions

## ASP.NET Core MVC architecture

Maintain clear separation of responsibilities and existing dependency injection; use constructor injection where appropriate.

- Controllers: HTTP requests, input handling, service calls and responses only; no business logic, database queries or unnecessary processing.
- Services: application-specific operations and business logic not already owned by shared Core.
- Models: domain objects, application data, DTOs and records.
- Repositories: data access and persistence operations.
- Views: presentation only.
- Helpers: reusable utilities, conversions and formatting.

Database implementation details must not leak into controllers/views. Do not place business logic in controllers even for small implementations.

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
- For example, reference `Views/Training/Modal/_TrainingImageModal.cshtml` from the owning feature. Follow the same convention for a new dialog such as `Views/Training/Modal/_CreateExerciseModal.cshtml`.
- Use meaningful stable HTML IDs and preserve existing IDs, classes and selectors relied on by JavaScript and Playwright. Inspect references before renaming.

## JavaScript organization

- Organize scripts by feature responsibility, following existing structure (food diary, recipes, weight tracking, training, admin).
- Follow the existing feature layout under `wwwroot/js`, for example `food/food-diary.js`, `tracking/weight-tracking.js` and `admin/admin.js`. Inspect the feature's current modules before adding another file.
- Do not turn app.js into a collection of unrelated implementations or embed large scripts in Razor views.
- Put genuinely reusable functionality in appropriate shared scripts; use shared Browser exports for shared domain rules.
- Use meaningful names; avoid unnecessary globals, duplicated event handlers and duplicated application logic.
- Handle asynchronous operations and expected errors correctly; separate DOM manipulation from unrelated processing.
- Preserve existing event handling and selectors when modifying features.
- Do not introduce JavaScript frameworks or dependencies unless required and explicitly approved.

## CSS and responsive layout

- Organize CSS by feature, using dedicated stylesheets for independent features and appropriate shared stylesheets for common rules.
- For example, place training styles with `wwwroot/css/training.css` and weight-specific styles with `wwwroot/css/weight-tracking.css`. Check shared styles before introducing another selector or duplicating a rule.
- Do not accumulate all feature styling in one global stylesheet. Prefer named CSS classes to inline styles and reuse existing rules where appropriate.
- Preserve visual identity, layout and design conventions; do not redesign unrelated components.
- New UI elements must support existing responsive layouts. Runtime/layout verification requires owner authorization.

## Database and data access

- Use appropriate repositories and persistence components; no database queries directly from controllers or views.
- Use parameterized queries; never concatenate untrusted input into SQL.
- Preserve transaction boundaries, concurrency and consistency. Keep Web-specific SQL migrations in `Web/docs/sql/` and Mobile-specific migrations in `Mobile/docs/sql/`. Keep server migration definitions and shared DTO/RPC contracts compatible with Mobile.
- Preserve standalone SQLite and optional Supabase operation. Follow [Synchronization](Synchronization.md) for provider isolation, data preservation and migration ordering.
- Validate external requests at the boundary and enforce domain rules in services and appropriate persistence layers even when JavaScript already checks input. Return appropriate HTTP status codes for failures. Handle or propagate errors with safe diagnostics.

## Security and dependencies

- Use existing configuration, environment variables or .NET User Secrets as appropriate.
- Apply [Security](Security.md) to NuGet, NPM and other packages. Preserve supported frameworks and environments.

## NUnit and Playwright

- Follow [Web setup](../Web/README.md) and the [existing Web test instructions](../Web/tests/README.md) under the owner execution rules. Preserve the existing NUnit and Playwright integration and TypeScript suite conventions.
- Playwright tests must verify meaningful user-facing outcomes, not merely perform interactions.
- Keep browser tests readable; reuse navigation, interaction and verification helpers or page objects where justified, rather than duplicating selectors and operations in every test.
- Use stable selectors, meaningful HTML IDs and appropriate Playwright locators.
- Prefer built-in waiting and assertions (for example, Expect(locator).ToBeVisibleAsync()); fixed delays must not substitute for expected application state.
- Isolate browser and integration tests from real users and production Supabase. Plan cleanup of exact test-created records.
- Example: after a rejected recipe save, verify the displayed reason, retained ingredients and unchanged library. After correction, reload and verify the saved recipe. A click followed by a fixed delay or a check for the editor alone does not establish either outcome.

## Completion

Include MVC responsibilities, folder placement, Razor and JavaScript contracts, selectors, provider boundaries and equivalent shared outcomes under the [development strategy](Architecture.md#permanent-development-strategy) in static review.
