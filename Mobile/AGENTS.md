# MomentumGroves Mobile instructions

Apply [root AGENTS.md](../AGENTS.md) in full, including the repository-wide command shortcuts for every git text request. These rules apply to all work under Mobile/. Root authorization, coding, security, testing and reporting rules remain mandatory.

## Mobile-first development

- Mobile establishes intended shared functionality. Implement and refine Mobile first; stop for owner Android Studio testing/review and explicit acceptance before Web implementation.
- Inspect Core, Browser and relevant Web consumers before changing shared rules. Reuse shared calculations, validation and contracts rather than duplicating them in MAUI pages or view models.
- Preserve Web compatibility during Mobile development; ask before otherwise unauthorized Web edits. Necessary shared contracts and migration definitions must be explicitly within scope.
- Keep Mobile independently operational when the PC is off; do not route cloud features through local Web endpoints. Preserve optional standalone PC sync.

## Architecture and file organization

Follow existing .NET MAUI Android architecture and constructor injection through MauiProgram.cs.

- Views/: MAUI pages, XAML/code-behind, controls and dialogs; nutrition UI under Views/Nutrition/.
- src/ViewModels/: UI state, bindings and coordination.
- src/Service/: application logic, barcode lookup, PC sync, Supabase nutrition and session workflows.
- src/Data/: store contracts and local/Supabase implementations.
- src/Configuration/ and src/Infrastructure/: provider configuration and platform-backed infrastructure, including session persistence.
- src/Models/ and DTO/: application models and transfer contracts in separate descriptive files.
- Platforms/Android/: Android entry points, APIs, permissions and background jobs.
- Resources/: application assets.
- tests/MomentumGroves.Mobile.Tests/: portable NUnit tests.

Keep pages focused on presentation, navigation, bindings and forwarding user actions. Put reusable state and coordination in view models; application operations and synchronization in services; persistence/provider requests in stores.

Keep JSON serialization, Supabase queries/RPCs and Secure Storage behind existing boundaries. Keep provider-specific persistence details out of shared transfer contracts. Use existing folders and feature conventions; follow root rules for scoped moves and model separation.

## MAUI pages, dialogs and layout

- Follow each feature's existing XAML or C# view approach.
- Use dedicated dialogs following existing examples such as Views/Nutrition/DayFlagsDialog.cs.
- Preserve navigation, bindings, binding paths and automation identifiers; inspect references before changing them.
- Reuse MAUI resources and feature controls; preserve visual conventions and scope styling to the requested feature.
- Account for relevant Android screen sizes, scrolling, keyboard and lifecycle. Device/layout verification requires owner authorization.

## Android integration

- Keep Android-specific APIs, permission declarations and background jobs in Platforms/Android/; prefer existing MAUI abstractions in shared app code.
- Handle camera permission denial and unavailable hardware for scanner features.
- Keep network/file work asynchronous; marshal UI updates onto the UI thread when necessary.
- Preserve existing lifecycle, navigation, permission, scanning and platform storage behaviour when modifying related features.

## Data access and synchronization

- Use existing store/service boundaries. Preserve standalone local JSON and optional Supabase operation.
- Standalone must work without Supabase; cloud failures must never silently write to standalone storage. Preserve local data and pending changes when switching providers.
- Standalone PC sync is explicitly initiated through Sync now over HTTPS. Retain pending food until PC acknowledgement; preserve PC-scoped training data and existing weight conflict handling.
- Supabase nutrition replay uses an encrypted queue scoped to project and signed-in account. Preserve retry identity, conflict checks, foreground replay and Android background replay.
- Coordinate shared DTO, endpoint and RPC changes with Web. Server migration definitions belong under Web and are deployed separately from Mobile, with authorization and compatible ordering.
- Preserve consistency across failures, retries and concurrent operations; no destructive data operations without explicit owner authorization.
- Handle HTTP failures deliberately; distinguish connectivity, authentication and conflicts where UI can act on them.

## Security and dependencies

Use existing local configuration and MAUI Secure Storage as appropriate. Never expose privileged server credentials to Mobile or distributable assets. Preserve authentication, RLS, synchronization keys and certificate validation. Follow root dependency and security requirements, including platform compatibility.

## Build and testing references

All build/test execution and test-file changes require explicit owner permission under root rules. The following are references, not authorization.

- App targets net10.0-android; use .NET 10 SDK, maui-android workload, Android SDK Platform 36 and compatible JDK. See [README.md](README.md) for setup.
- Authorized build from Mobile/: `dotnet build MomentumGroves.Mobile.csproj -c Debug` (must not run tests without separate permission).
- Portable NUnit project links production sources for desktop execution without Android. Authorized test command from Mobile/: `dotnet test .\tests\MomentumGroves.Mobile.Tests -c Debug`.
- Use existing fake Secure Storage and scripted HTTP handler for relevant provider tests.
- With permission, use Android device/emulator for navigation, lifecycle, permissions, scanning and platform storage verification.
- For affected PC sync flows, follow README standalone sync walkthrough and verify both device/server outcomes, including retention of pending changes after failure.
- Use isolated synthetic fixtures and disposable infrastructure or separate Supabase project for real integration; never production data or credentials.

## Completion

Follow root static verification and concise reporting. In particular inspect MAUI responsibilities, bindings/navigation, platform boundaries, provider consistency and shared consumers. Identify affected tests and manual device checks without executing them unless authorized. Stop at the Mobile approval gate; do not begin Web implementation automatically.
