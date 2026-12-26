# MomentumGroves repository instructions

## Scope and instruction precedence

- Apply these rules throughout the repository. Read applicable AGENTS.md files from root to target directory, including every application selected by a shortcut.
- More specific instructions govern their subtree; explicit owner instructions for the task override general rules. Existing violations do not authorize new ones.
- If instructions or tool output are truncated, retrieve missing consecutive ranges through the end before acting.
- Complete every requested part and only authorized work. Context links do not authorize edits. Ask focused questions before acting on materially unclear requirements.
- Preserve existing functionality, data, public contracts, configuration keys and references unless a change is authorized. Inspect all affected consumers before changing shared code; explain incompatible or destructive changes first.
- Do not assume features are unused, replace working implementations based on preference, or refactor/redesign unrelated code. Report unrelated defects without editing them; obtain permission for out-of-scope blockers.

## Mobile-first development and approval gates

- For shared features and behavioural changes, Mobile defines the intended user experience; Core owns authoritative shared business rules.
- Phase 1: implement Mobile and necessary shared logic, then stop for owner testing/review in Android Studio. Apply requested corrections and repeat until the owner explicitly accepts Mobile.
- Phase 2: only after explicit Mobile approval and authorization to proceed, implement equivalent Web functionality using approved behaviour and shared rules. Stop for owner browser testing/review; repeat corrections until explicitly accepted.
- Phase 3: after acceptance, the owner controls commit, push, PR, CI and release. Approval of functionality is not authorization for Git or deployment operations.
- Do not implement both interfaces simultaneously by default. Web-only, Mobile-only, infrastructure and emergency fixes follow their explicitly authorized scope.
- Share calculations, validation, rounding, conversions, calendar rules, operation contracts and business outcomes wherever practical. Inspect existing Core and Browser exports before duplicating logic. Keep platform UI, navigation, permissions and storage adapters independent.
- Shared changes may affect Web before its implementation phase: inspect consumers and preserve compatibility. If this requires otherwise unauthorized Web changes, report the conflict and ask before editing.
- Equivalent functionality does not require identical UI. Preserve deliberate platform differences and existing standalone/cloud modes.
- Mobile cloud functionality must work independently of the PC and Web runtime; use authenticated Supabase operations. Preserve optional, explicitly initiated standalone PC sync. Web remains locally hosted; do not introduce a public hosting dependency.
- Preserve authorization, RLS, transaction and conflict semantics. Coordinate compatible DTO/RPC/schema changes and deploy required database changes before dependent releases, only with owner authorization.

## Architecture and organization

- Separate presentation, coordination, business logic, persistence and reusable utilities. Use existing dependency injection and constructor injection where appropriate.
- Place files in existing responsibility-specific folders; create new folders only when justified. Use descriptive names. Correct misplaced files within authorized scope and update namespaces/imports/references; do not reorganize unrelated files.
- Models, DTOs and records belong in their own appropriately named files and folders, not inside controllers, pages, services, repositories, stores or helpers.
- Separate request, response, domain and persistence models where responsibilities differ; avoid exposing persistence details through public endpoints or shared contracts. Reuse models and mapping helpers where justified.
- Give methods/classes one clear responsibility. Extract meaningful reusable or independently testable logic, not individual statements or unnecessary wrappers. Avoid speculative interfaces, factories, managers and patterns.
- Prefer simple, maintainable, testable and scalable implementations; avoid excessive nesting, temporary variables, unexplained constants, abbreviations and duplication. Keep related operations together and follow existing naming conventions.

## C# standards (production and tests)

- Explicitly declare top-level application types public; use public members for cross-class access and private for implementation details. Do not introduce internal or sealed on application types/members; ordinary classes use public class.
- Review existing accessibility/inheritance individually before changing it; check callers, exposed types and override boundaries. No bulk modifier replacement. Use static independently of accessibility; preserve framework-required override modifiers.
- All if/else if/else/for/foreach/while/do bodies require explicit braces, opening and closing on separate lines, with proper indentation.
- Use block-bodied methods and explicit return statements for returned values; no expression-bodied methods as shortcuts for normal implementations.
- Document every new method and constructor at every access level, including event handlers, async methods, tests and helpers. Add missing XML documentation to modified methods and update changed behaviour, parameters and returns.
- XML documentation must describe actual behaviour: meaningful summary, param for every parameter, typeparam for each generic parameter, returns for returned values and exception where relevant; no empty placeholders.
- Inspect .editorconfig and Rider right-margin settings; never change formatting configuration without authorization.
- Keep readable declarations, constructors (including primary constructors), signatures, attributes, calls, arguments, assignments, conditions, LINQ and returns on one line when they fit. Wrap only when the margin or mandatory formatting requires it, at syntactic boundaries with consistent indentation. Do not shorten meaningful names or expand every argument onto its own line unnecessarily.

## Data, validation, errors and performance

- Validate external input at boundaries and enforce business rules in domain/services and appropriate persistence boundaries; frontend validation alone is insufficient.
- Handle or propagate expected errors; never silently swallow exceptions or mask root causes with arbitrary fallbacks. Provide meaningful safe diagnostics without sensitive data.
- Preserve provider boundaries, standalone operation without Supabase, and cloud operation without silent local fallback. Preserve existing data; destructive operations, resets, overwrites and migrations of existing data require explicit authorization. Document deliberate migrations.
- Consider transactions, concurrency, retries, identity, conflicts and consistency. Avoid unnecessary queries, network requests, large loads, allocations, repeated processing/conversions and inefficient loops.
- Use asynchronous database/network/file operations; no .Result or .Wait() shortcuts. Consider thread safety before parallelism and invalidation/consistency before caching.
- Do not sacrifice correctness, readability or maintainability for optimization; do not claim performance gains without measurements or clear technical basis.

## Dependencies and security

- Prefer existing dependencies and built-in functionality; new packages require a valid technical reason. Preserve target/runtime compatibility; no unrelated upgrades or breaking dependency changes without authorization.
- Report known vulnerabilities and proposed resolutions; do not claim dependency security without appropriate verification.
- Never hardcode or commit credentials, API keys, passwords, tokens, privileged Supabase keys, credential-bearing connection strings or sync keys. Use existing configuration and secret-storage mechanisms.
- Never expose server credentials to frontend or distributable assets. Preserve authentication, authorization, RLS, database permissions, sync keys and certificate validation; do not weaken controls for convenience.
- Keep the public repository safe to clone and use; private cloud configuration must not be required for standalone operation.

## Testing and execution — explicit owner authorization

- Do not run builds, tests, apps, emulators, scripts, database operations or workflows without explicit authorization for that work. Do not delegate or attempt unauthorized execution.
- All testing requires explicit permission, including creating, modifying, moving, renaming, deleting or refactoring tests, fixtures, helpers, page objects and configuration; debugging failing tests; adding coverage; and manual, smoke, exploratory, integration or automated execution.
- Permission to implement, write tests or build does not authorize running tests. A separately authorized build must not execute tests unless explicitly permitted. These restrictions override verification and platform instructions.
- Design for testability: expected behaviour, invalid/boundary/null/empty inputs, failures, duplicate/repeated operations, state changes, consistency, concurrency, regressions and integration boundaries. Meaningful behavioural coverage matters more than counts; passing tests do not prove absence of defects.
- Use existing NUnit projects and conventions; no new test framework without authorization. Use descriptive scenario/outcome names, parameterized tests where useful, Arrange/Act/Assert and appropriate NUnit setup/teardown and case sources.
- Tests must be independent, repeatable and order-independent. Reuse fixtures/helpers where justified; never mock the behaviour under test or weaken assertions merely to pass. C# and XML rules apply to tests.
- Isolate synthetic test data from real data; clean up only exact test-created records. Never test against production Supabase. Use disposable or separate test infrastructure for real integration.
- The owner develops testing skills: provide limited meaningful examples/skeletons when requested, not comprehensive suites unless authorized. Identify affected tests and coverage gaps without editing or executing them when unauthorized.

## Documentation, verification and reporting

- Keep README/setup documentation accurate when authorized changes affect installation, configuration, dependencies, databases, authentication, behaviour, testing or deployment. Do not document nonexistent functionality as implemented.
- Write documentation and comments in English unless instructed otherwise. Inline comments explain meaningful decisions or constraints, not obvious statements; XML requirements remain mandatory.
- Before completion, statically inspect the changes against all applicable rules: scope, architecture, placement, references, formatting, XML docs, duplication, security, data integrity, preserved behaviour and affected tests. Correct confirmed in-scope defects and perform final static verification in the same task.
- Do not claim successful builds, tests or runtime verification unless actually performed. Report incomplete work, blockers, unresolved warnings/defects, material decisions, limitations, missing verification and necessary owner steps concisely. Avoid redundant progress narration, file inventories and change summaries unless requested.
- The owner retains control of architecture, functionality, dependencies, data, testing, deployment, Git and rollbacks.
- Do not commit, push, merge, modify history, force-push, reset, discard changes, reserve versions or publish without explicit authorization. Suggested commit messages explain actual purpose and relevant implementation details, claiming only work and verification completed.

## Repository-wide command shortcuts

Before answering any git text request (including recognizable variants/misspellings), read and apply this entire section. This is the sole shortcut authority in every directory. Plain git text (case-insensitive, no target) drafts commit text only; release notes remain unchanged.

### Target and increment

- All targeted `git text` shortcuts (regular, major and patch) are case-insensitive.
- Targeted shortcuts explicitly authorize updating selected notes before returning copyable commit text, regardless of the open application.
- git text web / mobile / shared: update Web/CURRENT_RELEASE.md / Mobile/CURRENT_RELEASE.md / both independently for the next minor release (2.2.2 → 2.3).
- Git Text Web Major / Mobile Major / Shared Major: same selected CURRENT_RELEASE.md files, independently increment major (2.2.2 → 3.0).
- git text mobile patch release: only Mobile/CURRENT_PATCH.md; identify version:mobile-patch.
- git text web patch release: only Web/CURRENT_PATCH.md; identify version:web-patch.
- git text shared patch release: both CURRENT_PATCH.md files independently; identify version:shared-patch and return one shared commit message.
- Recognize patch intent before regular shortcuts; accept any word order, capitalization, optional release word and obvious misspellings (test=text, path=patch, rease/rlease=release). Examples are not exhaustive.
- Patch increments only the numeric patch component, missing patch=0 (2.2 → 2.2.1; 2.2.9 → 2.2.10). Only patch versions have three components.
- Patch commands never modify CURRENT_RELEASE.md; regular/major commands never modify CURRENT_PATCH.md. Patch files are repository-only documentation, never connected to application displays, updaters, GitHub Releases or release automation. These selections override conflicting guidance elsewhere.

### History, content and retention

- Read [rolling release policy](Automation/Releases/README.md#rolling-release-notes) for history, source and formatting, retaining the file selections above.
- Before editing, verify every selected application's published releases, drafts/prereleases, retained tags and reservations; calculate independently from highest applicable numeric version. Use last published production release as change baseline. Never assume shared version/date.
- For Web/shared patches, verify Web 1.8 updater compatibility release has shipped. If any selected history or prerequisite is unverifiable, leave all selected files unchanged and report the gap; never guess.
- Replace selected notes with one upcoming version entry, overview and all meaningful changes since that application's last production release. Merge relevant prepared notes once, without duplicates; never clear without replacement or append unrelated release history.
- Patch heading uses verified M.m.p. Under Release overview identify bug-fix release and impact; under Bug Fixes use one bullet per meaningful correction, including compatibility/stability. Remove template comments and omit feature announcements.
- Retain original current major notes in a separate subsection through minor .5 inclusive; remove at .6 or later. A new major starts its own cycle. Patches do not advance retention: retain through M.0.p–M.5.p, including double-digit patches, following rolling policy and repository-only patch format.
- Verify each selected entry independently, follow existing commit-text format and identify applicable patch label separately. Shortcuts authorize only selected note edits and drafting commit text, never commits, pushes, merges, reservations, publication or release workflow execution.
