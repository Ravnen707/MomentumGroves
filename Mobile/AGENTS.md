# AI Directions for MomentumGroves Mobile

## Mandatory Project Rules

These instructions are mandatory and apply whenever an AI agent reads, creates, modifies, refactors, moves or removes code or files within the MomentumGroves.Mobile repository.

These are project requirements, not suggestions or optional preferences.

The AI MUST follow these instructions throughout every task, regardless of its size or complexity. Existing code that does not follow these rules is not permission to introduce additional violations.

Explicit instructions provided by the project owner for a specific task take precedence over these general project rules.

---

## 1. Architecture and Separation of Responsibilities

Follow the existing .NET MAUI Android architecture. Keep pages focused on presentation, navigation, and forwarding user actions. Use view models for UI state and coordination, services for application logic and sync workflows, and store implementations for persistence and provider-specific requests.

Keep JSON serialization, Supabase queries and RPC calls, and Secure Storage details behind their existing boundaries. Maintain dependency injection through `MauiProgram.cs` and use constructor injection where appropriate.

### C# accessibility and inheritance

- Declare top-level application types explicitly as `public`. Omitting the modifier makes them `internal`.
- Use `public` for members intended for other classes and `private` for implementation details used only within the declaring type.
- Do not introduce `internal` or `sealed` on application types or members. Use `public class` for ordinary classes.
- Review existing declarations individually before changing them. Changing `internal` to `public` can expand the accessible API, and removing `sealed` can allow inheritance or further overrides. Check callers, exposed types and intended boundaries. Do not bulk-replace modifiers or change unrelated declarations.
- Use `static` independently of accessibility when no instance state is needed. Preserve access modifiers required by framework overrides.

---

## 2. File and Folder Organization

Place files according to their responsibilities.

- `Views/` holds MAUI pages, XAML and code-behind, and presentation controls and dialogs. Nutrition-specific UI lives under `Views/Nutrition/`.
- `src/ViewModels/` holds screen state and coordination.
- `src/Service/` holds application logic, barcode lookup, PC sync, and Supabase nutrition and session workflows.
- `src/Data/` holds store contracts and local and Supabase implementations.
- `src/Configuration/` and `src/Infrastructure/` hold provider configuration and platform-backed infrastructure such as session persistence.
- `src/Models/` holds app models and `DTO/` holds transfer contracts.
- `Platforms/Android/` holds Android entry points, permissions, and background jobs. `Resources/` holds app assets.
- `tests/MomentumGroves.Mobile.Tests/` holds portable NUnit tests.

Use existing folders for matching responsibilities. Give new models, DTOs and records descriptive filenames. Keep moves scoped to the requested work and update affected namespaces, imports and references.

---

## 3. C# Formatting and Curly Braces

Every `if`, `else if`, `else`, `for`, `foreach`, `while` and `do` statement MUST use explicit curly braces, even when the body contains only one statement.

Opening and closing braces MUST appear on their own lines.

Statements inside a block MUST be properly indented.

Correct:

```csharp
if (status.RequiresPairing)
{
    return;
}
```

Incorrect:

```csharp
if (status.RequiresPairing)
    return;
```

Incorrect:

```csharp
if (status.RequiresPairing) return;
```

Methods that return a value MUST use a block body with an explicit `return` statement.

Correct:

```csharp
public bool IsAvailable()
{
    return _service.IsAvailable();
}
```

Incorrect:

```csharp
public bool IsAvailable() => _service.IsAvailable();
```

Do not use expression-bodied methods as a shortcut for normal method implementations.

These formatting requirements also apply to test projects, helper classes, store implementations and newly generated code.

---

## 4. XML Documentation

Every newly created C# method and constructor MUST include XML documentation.

This requirement applies to:

- Public methods.
- Private methods.
- Protected methods.
- Internal methods.
- Constructors.
- Page event handlers.
- Service methods.
- Store methods.
- Helper methods.
- Asynchronous methods.
- Test methods.

Every method MUST include a meaningful `<summary>` describing its purpose.

Every method parameter MUST have a corresponding `<param>` documentation entry.

Every method that returns a value MUST have a meaningful `<returns>` documentation entry.

Generic type parameters MUST be documented using `<typeparam>` where applicable.

Use `<exception>` documentation where relevant to the method's intended behaviour.

Example of a constructor:

```csharp
/// <summary>
/// Initializes the PC sync page.
/// </summary>
/// <param name="syncService">The service responsible for PC sync.</param>
public PcSyncPage(SyncService syncService)
{
    _syncService = syncService;
}
```

Example of a method:

```csharp
/// <summary>
/// Finds a downloaded exercise by its unique identifier.
/// </summary>
/// <param name="id">The unique identifier of the exercise.</param>
/// <returns>The matching exercise, or null if it is unavailable.</returns>
public TrainingData.Exercise? FindExercise(string id)
{
    return _exercises.Find(exercise => exercise.Id == id);
}
```

Example of a private method:

```csharp
/// <summary>
/// Determines whether the supplied food name is valid.
/// </summary>
/// <param name="name">The food name to validate.</param>
/// <returns>True when the name contains a valid value; otherwise, false.</returns>
private bool IsValidFoodName(string name)
{
    return !string.IsNullOrWhiteSpace(name);
}
```

XML documentation MUST describe what the method actually does.

Do not generate empty documentation entries, meaningless summaries or placeholder comments.

When modifying an existing method, update its documentation if its behaviour, parameters or return value changes.

If an existing method being modified has no XML documentation, add it.

XML documentation is mandatory even when the method appears self-explanatory.

---

## 5. Code Readability and Formatting

Code MUST be written for readability, maintainability and future development.

Use conventional C# formatting and avoid unnecessary vertical expansion.

Keep short declarations, assignments, method calls and return statements on a single line when they remain readable.

Correct:

```csharp
return new FoodSyncResult(true, acceptedCount);
```

Incorrect when unnecessary:

```csharp
return new FoodSyncResult(
    true,
    acceptedCount
);
```

Correct:

```csharp
const string defaultProvider = "Standalone";
```

Do not introduce unnecessary line breaks simply to make code appear more structured.

Long expressions and method calls MAY be split across multiple lines when doing so genuinely improves readability.

Additional requirements:

- Use meaningful variable, method and class names.
- Avoid unnecessary abbreviations.
- Avoid deeply nested logic when a readable alternative exists.
- Prefer clear control flow.
- Avoid unnecessary temporary variables.
- Avoid unnecessary abstractions.
- Avoid magic numbers and unexplained hardcoded values.
- Keep related operations together.
- Follow existing naming conventions.
- Maintain consistent formatting across the project.

Do not sacrifice readability for shorter code.

Do not sacrifice readability for unnecessary architectural complexity.

---

## 6. Method and Class Responsibilities

Methods MUST have a clearly defined responsibility.

Classes MUST have a clearly defined purpose.

Do not create excessively large methods that combine unrelated operations.

Extract reusable or independently testable logic into appropriately named methods when necessary.

Do not extract every individual statement into a separate method. Method extraction MUST provide a meaningful improvement in readability, reuse or testability.

Avoid creating unnecessary wrapper methods that only introduce additional layers of indirection.

Do not create interfaces, factories, managers or abstraction layers without a clear architectural purpose.

Do not introduce design patterns solely for the sake of using design patterns.

Prefer the simplest implementation that satisfies the requirements while remaining maintainable, testable and scalable.

---

## 7. Models, DTOs and Records

Models, DTOs and records MUST be placed in the appropriate `src/Models/` or `DTO/` folder or an appropriate subfolder.

Do not declare models or records inside:

- Pages.
- Services.
- Store implementations.
- Helper classes.
- Unrelated implementation files.

Use meaningful names that describe the purpose of each model.

Separate request models, response models and domain models when they represent different responsibilities.

Keep provider-specific persistence details out of shared transfer contracts.

Keep conversion and mapping logic in appropriate helper or mapping components when it is reusable.

Do not duplicate existing models without a valid reason.

---

## 8. MAUI Pages and Dialogs

Follow the feature's existing approach to XAML or C# views. Keep code-behind focused on UI events, navigation and binding. Put reusable state and coordination in view models where appropriate. Follow existing feature examples such as `Views/Nutrition/DayFlagsDialog.cs` for dedicated dialogs. Preserve bindings, navigation and automation identifiers that existing code relies on.

---

## 9. Android Platform Integration

Keep Android-specific APIs, permission declarations and background jobs under `Platforms/Android/`. Use existing MAUI abstractions for shared app code. Handle camera permission denial and unavailable camera hardware when working on barcode scanning. Keep network and file work asynchronous and marshal UI updates to the UI thread when necessary.

---

## 10. Styling and Layout

Follow the app's visual conventions and reuse existing MAUI resources or feature controls where appropriate. Verify affected layouts across relevant Android screen sizes and account for scrolling and the on-screen keyboard when applicable. Keep styling changes scoped to the requested feature.

---

## 11. Data Access and Synchronization

Use the existing store and service boundaries. Preserve standalone local JSON and optional Supabase operation. Standalone operation must work without Supabase. Cloud failures must never silently write into standalone storage. Preserve existing local data and pending changes when switching providers.

- Standalone PC sync is initiated by **Sync now** over HTTPS. Keep pending food until the PC acknowledges it. Preserve PC-scoped training data and existing weight conflict handling.
- Supabase nutrition replay uses an encrypted queue scoped to the project and signed-in account. Preserve retry identity, conflict checks, and existing foreground and Android background replay behavior.
- Coordinate shared DTO, endpoint, and RPC changes with the sibling `../MomentumGroves` web repository. Server migrations belong there and are deployed separately from the mobile app.
- Keep writes consistent across failures, retries and concurrent operations. Obtain explicit owner authorization before destructive operations on existing data.

---

## 12. Error Handling and Validation

Expected failure scenarios MUST be handled deliberately.

Validate external input at the appropriate application boundary.

Business rules MUST be enforced within the appropriate service or domain layer.

Do not rely exclusively on frontend validation.

Do not silently swallow exceptions.

Incorrect:

```csharp
try
{
    await _service.SaveAsync();
}
catch
{
}
```

Errors MUST be handled or propagated appropriately.

Provide meaningful error messages without exposing credentials, sensitive information or unnecessary internal implementation details.

Handle HTTP failures and distinguish connectivity, authentication and conflicts where the UI can act on them.

Do not hide underlying defects by introducing arbitrary fallback behaviour.

Fix the underlying cause of a problem rather than suppressing its symptoms.

---

## 13. Performance and Optimization

Performance MUST be considered when implementing or modifying functionality.

Avoid:

- Unnecessary database queries.
- Repeated processing of the same data.
- Unnecessary network requests.
- Loading large amounts of data without a valid reason.
- Blocking asynchronous operations.
- Unnecessary allocations.
- Repeated conversions and calculations.
- Inefficient loops where a clearer and more efficient alternative exists.

Use asynchronous operations appropriately for database, network and file access.

Do not introduce `.Result` or `.Wait()` as shortcuts for asynchronous execution.

Do not introduce parallel processing without considering thread safety, shared state and resource usage.

Do not introduce caching without considering invalidation and data consistency.

Optimization MUST NOT come at the expense of correctness, maintainability or readability.

Do not claim that an implementation is faster without measurements or a clear technical basis.

---

## 14. Testing Philosophy

Testing is a core part of MomentumGroves development, not an optional final step.

New functionality MUST be designed with testability in mind.

Consider the following scenarios when developing or modifying functionality:

- Expected behaviour.
- Invalid input.
- Boundary values.
- Empty collections.
- Null values where applicable.
- Failure scenarios.
- Duplicate operations.
- Repeated operations.
- State changes.
- Data consistency.
- Relevant concurrency scenarios.
- Regression scenarios.
- Integration boundaries.

Do not only test the happy path.

The objective is meaningful behavioural coverage, not simply increasing the number of tests or achieving a particular coverage percentage.

A passing test suite does not guarantee that the application is free of defects.

Tests MUST verify actual behaviour and MUST NOT be written solely to make the test suite pass.

---

## 15. NUnit Testing

NUnit is the primary testing framework for MomentumGroves.

Follow the existing NUnit project at `tests/MomentumGroves.Mobile.Tests/`. It links production sources for desktop execution without Android. With explicit owner permission under Section 25, run `dotnet test .\tests\MomentumGroves.Mobile.Tests -c Debug` from the repository root.

Tests MUST be placed in the appropriate test project and organized according to the functionality being tested.

Test names MUST clearly communicate the scenario and expected behaviour.

Use parameterized tests when multiple input scenarios verify the same behaviour.

Use appropriate NUnit features, including:

- `[Test]`
- `[TestCase]`
- `[TestCaseSource]`
- `[SetUp]`
- `[TearDown]`

Use the Arrange, Act and Assert pattern where appropriate.

Tests MUST be independent and repeatable.

Do not create tests that depend on another test being executed first.

Do not depend on the execution order of the test suite.

Use test helpers, fixtures and reusable setup components when they provide meaningful improvements in readability and maintainability.

Do not introduce unnecessary duplication across test classes.

Do not mock the functionality that the test is intended to verify.

Do not remove or weaken an existing assertion simply because a test fails.

Do not introduce another testing framework into an existing NUnit test project without explicit authorization.

XML documentation and C# formatting requirements also apply to all test methods and test helper methods.

---

## 16. Android and Integration Testing

With explicit owner permission under Section 25, use an Android device or emulator for changes involving navigation, lifecycle, permissions, scanning, or platform storage. Use the README's standalone sync walkthrough for affected PC sync flows. Check both device and server outcomes when verifying a transfer, including retention of pending changes after failure.

Use isolated test data. Follow the portable NUnit project's existing fake Secure Storage and scripted HTTP handler for relevant provider tests. Use disposable infrastructure or a separate Supabase project with synthetic fixtures when real integration is required. Keep production data and credentials out of test runs.

---

## 17. Test Ownership and Learning

The project owner actively uses MomentumGroves to develop and improve testing skills.

Do not automatically generate a comprehensive test suite for every implementation unless requested.

When asked to provide a test foundation, skeleton or example:

- Create the requested structure.
- Provide a limited number of meaningful example tests.
- Keep the examples understandable and reusable.
- Leave room for the project owner to implement additional tests independently.

Do not turn a request for a small testing example into hundreds of generated tests.

When modifying existing functionality, identify relevant existing tests and update them where necessary.

If a change introduces new behaviour that is not covered by tests, identify the missing coverage in the task summary.

The project owner determines when a comprehensive expansion of the test suite is required.

---

## 18. Dependencies and Packages

Do not introduce new NuGet packages or other external dependencies without a valid technical reason.

Check whether the required functionality can be implemented using existing dependencies or built-in framework functionality.

Do not introduce a package merely to replace a small and understandable implementation.

Preserve compatibility with the project's target framework and supported environments.

Do not perform unrelated package upgrades.

Do not introduce breaking dependency changes without explicit authorization.

If a dependency has a known security vulnerability, report it and explain the proposed resolution.

Do not claim that dependencies are secure without performing an appropriate verification.

---

## 19. Security and Sensitive Information

Never hardcode credentials or secrets into source code.

This includes:

- Database passwords.
- API keys.
- Supabase secret keys.
- Authentication tokens.
- Connection strings containing credentials.
- Mobile synchronization keys.
- Personal access tokens.

Use the project's existing configuration mechanisms, local configuration or MAUI Secure Storage as appropriate.

Never commit sensitive information to Git.

Do not expose server-side credentials to the mobile application or its distributable assets.

Preserve existing authentication and authorization boundaries.

Do not weaken Row Level Security, database permissions or access controls to make an implementation easier.

Do not disable certificate validation or other security mechanisms to resolve connectivity problems.

Do not remove existing authentication mechanisms or synchronization keys without explicit authorization.

The repository MUST remain safe for other developers to clone and use.

Private cloud configuration MUST NOT be required for standalone operation.

---

## 20. Existing Functionality and Scope of Changes

Only implement changes relevant to the requested task.

### Strict Task Scope

- Complete exactly what the project owner requests. Every explicitly requested part is required, and anything beyond that scope requires separate authorization.
- Modify only the files and content explicitly authorized for the task. A file linked for context does not, by itself, authorize edits to that file.
- If you discover an unrelated issue, leave it untouched. If an out-of-scope issue blocks the requested work or its verification, report the specific blocker and obtain explicit authorization before editing outside the requested scope.
- If unrelated issue is seen, report it back to owner.

Existing functionality MUST be preserved unless the project owner explicitly requests a behavioural change.

Do not remove working functionality because it appears unnecessary.

Do not replace an existing implementation with a different approach solely because it is preferred by the AI.

Do not perform unrelated refactoring, redesign or architectural changes.

Do not rename public methods, endpoints, models, binding paths or automation identifiers or configuration keys without considering their existing references.

When changing shared functionality, inspect all relevant consumers before making the change.

If a requested implementation conflicts with existing functionality, explain the conflict before making destructive or incompatible changes.

Do not assume that an existing feature is unused simply because its usage is not immediately obvious.

---

## 21. Git and Commit Messages

Do not create Git commits or push changes unless explicitly requested.

When asked to create a commit message, provide a meaningful and explanatory commit message.

Commit messages MUST explain the purpose of the change and its relevant implementation details.

Do not provide short, generic or non-explanatory commit messages.

Incorrect:

```text
Fix stuff
```

Incorrect:

```text
Update tests
```

Correct:

```text
Improve mobile food validation and automated test coverage

- Move food validation into the appropriate service.
- Add parameterized NUnit tests for invalid and boundary inputs.
- Preserve existing food creation and editing behaviour.
- Update XML documentation for affected service methods.
```

Commit messages MUST accurately reflect the changes that were actually implemented.

Do not claim that functionality was implemented, tested or verified when it was not.

Do not modify Git history, force-push, reset branches or discard existing changes without explicit authorization.

---

### Release notes for Git text requests

Treat the following requests as explicit instructions to update the selected release notes before returning a suggested commit message, regardless of which application is currently open.

Match these commands case-insensitively. Without `Major`, use a minor increment (for example, 1.4 to 1.5). With `Major`, increase the major number by one and reset the minor number to zero (for example, 1.4 to 2.0).

- `git text web` updates only `Web/CURRENT_RELEASE.md`.
- `git text mobile` updates only `Mobile/CURRENT_RELEASE.md`.
- `git text shared` updates both files independently.
- `Git Text Web Major` updates only `Web/CURRENT_RELEASE.md` for the next major Web release.
- `Git Text Mobile Major` updates only `Mobile/CURRENT_RELEASE.md` for the next major Mobile release.
- `Git Text Shared Major` updates both files for their respective next major releases, calculated independently.

On every request, verify each selected application's upcoming version against its release and reservation history and the intended major or minor increment. Replace the file with a single entry for that upcoming version, including an overview and all meaningful changes since its last published production release. Include changes already prepared for the same release and refresh them to match what will ship. Never assume Web and Mobile share a version or release date.

These shortcuts authorize editing the selected notes and drafting the commit message. They do not authorize committing, pushing or publishing a release.

## 22. Documentation and Comments

Follow the [rolling release policy](../Automation/Releases/README.md#rolling-release-notes) for every major and minor production release. Replace each selected application's `CURRENT_RELEASE.md` with all relevant changes since its own previous production release. Update both files for shared releases and leave unselected applications' notes untouched. Never clear a file without replacement or append release history.

Keep project documentation consistent with the actual implementation.

Update relevant README files and setup documentation when changes affect:

- Installation.
- Configuration.
- Dependencies.
- Database setup.
- Authentication.
- Application behaviour.
- Testing.
- Deployment.

Do not add documentation for functionality that does not exist.

Use inline comments when they explain a meaningful decision, complex behaviour or important constraint.

Do not add unnecessary comments that merely repeat what an individual line of code does.

This does not override the mandatory XML documentation requirements.

All new methods and constructors MUST still have XML documentation.

Write documentation and code comments in English unless explicitly instructed otherwise.

---

## 23. Verification Before Completing a Task

Before considering a task complete, the AI MUST inspect its changes against these project rules.

Verify the following where applicable:

- Files are located in the correct folders.
- Architectural responsibilities are correctly separated.
- Pages remain focused on presentation and navigation.
- New methods and constructors have XML documentation.
- All required control-flow blocks use explicit curly braces.
- Methods use appropriate block bodies and return statements.
- Code formatting is consistent and readable.
- No unnecessary duplication has been introduced.
- Existing functionality has been preserved.
- Relevant references and namespaces have been updated.
- Relevant tests have been reviewed.
- The project builds successfully.
- Relevant automated tests pass.
- No credentials or sensitive information have been introduced.
- No unrelated files have been modified.

For app changes, run `dotnet build MomentumGroves.Mobile.csproj -c Debug` when the environment permits. The app targets `net10.0-android` and uses the .NET 10 SDK, the `maui-android` workload, Android SDK Platform 36 and a compatible JDK. See [README.md](README.md) for setup. Obtain explicit owner permission before performing any testing under Section 25.

If verification cannot be performed, explicitly state what could not be verified and why.

Do not report a successful build or test run unless it was actually performed successfully.

Do not hide warnings, errors or unresolved problems.

---

## 24. Task Completion and Reporting

After implementing a task, provide a clear summary containing:

1. What was implemented.
2. Which relevant files were created, modified, moved or removed.
3. Important architectural or implementation decisions.
4. Which tests and build commands were executed.
5. The actual results of those checks.
6. Any remaining warnings, limitations or unresolved problems.
7. Any additional manual steps required from the project owner.

Do not describe incomplete work as complete.

Do not make assumptions about requirements that materially change the intended functionality.

When an important requirement is unclear, request clarification before implementing an incompatible solution.

The project owner retains control over architectural decisions, functionality, dependencies, data, deployment and Git operations.

---

## 25. All Testing Requires Explicit Owner Permission

This rule applies to every form of testing, including NUnit, Android device and emulator, unit, service, integration, end-to-end, manual, smoke and exploratory testing.

Without explicit permission from the project owner for the specific testing work, coding agents MUST NOT:

- Create, modify, refactor, delete, rename or move tests and their supporting files, including helpers, fixtures, page objects and configuration.
- Execute or attempt to execute tests, manually exercise application flows for testing, or delegate testing.
- Run commands or workflows that execute tests, including combined build and test commands.
- Debug failing tests or add test coverage.

Authorization to implement a change, write tests or build the project does not itself authorize running tests. A build command may be run only if it does not execute tests, unless the owner explicitly authorizes that execution.

If a change potentially affects existing tests, report the affected functionality and any relevant coverage gaps. When testing has not been authorized, state that it was not performed. Educational guidance is permitted when explicitly requested.

This restriction takes precedence over all testing, refactoring, verification and task completion requirements in this document, including Sections 14 through 17 and Section 23.


---

## 26. Line Length and Unnecessary Line Wrapping

The coding agent MUST respect the project's configured right margin (hard wrap guide).

Code MUST remain on a single line when the entire statement or declaration fits within the configured right margin and remains readable.

The coding agent MUST NOT introduce unnecessary line breaks or vertically expand code simply because a statement contains multiple parameters, arguments or expressions.

This requirement applies to:

- Class declarations.
- Primary constructors.
- Constructor declarations.
- Method signatures.
- Method calls.
- Parameter and argument lists.
- Variable and constant declarations.
- Return statements.
- Attributes.
- Conditional expressions.
- LINQ expressions.

### Correct — when within the right margin

```csharp
public class TrainingPage(ITrainingStore trainingStore, TrainingSyncService syncService) : ContentPage
{
}
```

### Incorrect — when the declaration fits on a single line

```csharp
public class TrainingPage(
    ITrainingStore trainingStore,
    TrainingSyncService syncService) : ContentPage
{
}
```

### Correct

```csharp
return new FoodSyncResult(true, acceptedCount);
```

### Incorrect

```csharp
return new FoodSyncResult(
    true,
    acceptedCount
);
```

### Mandatory Formatting Requirements

- ALWAYS use the available horizontal space before introducing line breaks.
- ONLY wrap a statement or declaration when it exceeds the configured right margin or when required by another mandatory formatting rule.
- NEVER place each parameter or argument on a separate line when the complete declaration or call fits within the right margin.
- NEVER shorten meaningful variable, method or class names merely to avoid exceeding the right margin.
- NEVER vertically expand existing code without a valid formatting requirement.
- NEVER change the project's right margin or formatting configuration without explicit authorization.
- Inspect existing `.editorconfig` and Rider formatting settings to determine the configured line length.

When a line exceeds the configured right margin, split it at appropriate syntactical boundaries and maintain consistent indentation.

The objective is to maximize readable horizontal space while avoiding unnecessary vertical expansion.

This requirement reinforces Section 5 and MUST be followed throughout the entire project, including production code and test code.

The mandatory curly brace, explicit return and XML documentation requirements remain unchanged. This rule does not authorize single-line control-flow blocks or expression-bodied methods.

This is a mandatory formatting requirement, not a stylistic suggestion.



## Final Requirement

Every change MUST contribute to maintaining or improving the following qualities:

- Readability.
- Maintainability.
- Reliability.
- Testability.
- Performance.
- Scalability.
- Security.
- Consistency.

These qualities apply equally to production code, test code, configuration, documentation and project structure.

The AI MUST follow these project rules throughout every task.

Do not treat these instructions as optional recommendations.
