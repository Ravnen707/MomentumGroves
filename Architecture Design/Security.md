# Dependencies and security

- Prefer existing dependencies and built-in functionality; new packages require a valid technical reason. Preserve target/runtime compatibility; no unrelated upgrades or breaking dependency changes without authorization.
- Report known vulnerabilities and proposed resolutions; do not claim dependency security without appropriate verification.
- Never hardcode or commit credentials, API keys, passwords, tokens, privileged Supabase keys, credential-bearing connection strings or sync keys. Use existing configuration and secret-storage mechanisms.
- Never expose server credentials to frontend (including JavaScript and Razor views), Mobile or distributable assets. Preserve authentication, authorization, RLS, database permissions, sync keys and certificate validation; do not weaken controls for convenience.
- Keep the public repository safe to clone and use; private cloud configuration must not be required for standalone operation.

Check built-in and existing package capabilities first. Do not add a dependency merely to replace a small, understandable implementation. Evaluate NuGet, NPM and platform compatibility. Keep upgrades in scope and obtain explicit authorization for breaking changes.

Use existing configuration, environment variables, .NET User Secrets or MAUI Secure Storage as appropriate to the host. Keep secrets out of logs, diagnostics, fixtures and public artifacts. Never disable certificate validation to work around connectivity problems or remove authentication mechanisms or synchronization keys without explicit authorization. Preserve account isolation on every server-side operation.
