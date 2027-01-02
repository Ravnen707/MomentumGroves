# MomentumGroves Mobile instructions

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

Keep JSON serialization, Supabase queries/RPCs and Secure Storage behind existing boundaries. Keep provider-specific persistence details out of shared transfer contracts. Use existing folders and feature conventions. Apply [Architecture](Architecture.md) to scoped moves and model separation.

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
- Preserve local data and pending changes when switching providers. A failed cloud operation must never silently write to standalone storage. Keep standalone usable without Supabase.
- Standalone PC sync is explicitly initiated through Sync now over HTTPS. Retain pending food until PC acknowledgement; preserve PC-scoped training data and existing weight conflict handling.
- Supabase nutrition replay uses an encrypted queue scoped to project and signed-in account. Preserve retry identity, conflict checks, foreground replay and Android background replay.
- Preserve consistency across failures, retries and concurrent operations.
- Coordinate changes to shared DTOs, endpoints and RPCs with [Web](Web.md). Keep Mobile-specific SQL migrations in `Mobile/docs/sql/`. Deploy them separately from the app with authorization and compatible ordering.
- Handle HTTP failures deliberately; distinguish connectivity, authentication and conflicts where UI can act on them.

## Security and dependencies

- Use existing local configuration and MAUI Secure Storage as appropriate. Apply [Security](Security.md) to session handling, sync keys, certificate validation, RLS and package compatibility. Keep privileged keys out of the application and its distributable assets.

## Build and testing references

- App targets net10.0-android; use .NET 10 SDK, maui-android workload, Android SDK Platform 36 and compatible JDK. See [README.md](../Mobile/README.md) for setup.
- Build from Mobile/ with owner authorization: `dotnet build MomentumGroves.Mobile.csproj -c Debug` (must not run tests without separate permission).
- Portable NUnit project links production sources for desktop execution without Android. Test command from Mobile/ with test authorization: `dotnet test .\tests\MomentumGroves.Mobile.Tests -c Debug`.
- Exercise page state, navigation decisions and error recovery in portable tests where possible. For example, verify that a failed save retains a draft and that switching accounts cannot display the prior account's cached diary. Verify actual page rendering, keyboard overlap, permission prompts and camera capture separately when platform access is authorized.
- Use isolated synthetic fixtures. For real integration, use disposable infrastructure or a separate Supabase project.
- Use existing fake Secure Storage and scripted HTTP handler for relevant provider tests. Never use production data or credentials.
- With permission, use Android device/emulator for navigation, lifecycle, permissions, scanning and platform storage verification.
- For affected PC sync flows, follow README standalone sync walkthrough and verify both device/server outcomes, including retention of pending changes after failure.

## Completion

Include UI event forwarding, ViewModel state, MAUI responsibilities, bindings and navigation, platform boundaries, provider consistency and shared consumers in static review.
