# Development

- Implement authorized cross-platform changes together with their tests in the same task. No intermediate manual approval is required between platforms or functional areas. Respect explicitly limited scopes.

Design tests and review the existing relevant suites while planning each change. Apply [Testing](Testing.md) and [Code quality](Code-quality.md) throughout implementation. Resolve defects as they are found within scope. Do not defer tests or complexity improvements to a later cleanup or release.

Before renaming a public method, endpoint, model, HTML identifier or configuration key, inspect references and compatibility across all consumers. Explain material conflicts before making incompatible or destructive changes.

Apply the [development strategy](Architecture.md#permanent-development-strategy) when designing features. Mobile-first describes the functional and user-experience reference. It introduces no separate delivery phase or approval gate. During the current initiative, use the [alignment guidance](Architecture.md#current-alignment-initiative) for existing functionality.

## Documentation, verification and reporting

- Keep README/setup documentation accurate when authorized changes affect installation, configuration, dependencies, databases, authentication, behaviour, testing or deployment. Do not document nonexistent functionality as implemented.
- Write documentation and comments in English unless instructed otherwise. Inline comments explain meaningful decisions or constraints, not obvious statements; XML requirements remain mandatory.
- Before completion, statically inspect the changes against all applicable rules: scope, architecture, placement, references, formatting, XML docs, duplication, security, data integrity, preserved behaviour and affected tests. Correct confirmed in-scope defects and perform final static verification in the same task.
- Do not claim successful builds, tests or runtime verification unless actually performed. Report incomplete work, blockers, unresolved warnings/defects, material decisions, limitations, missing verification and necessary owner steps concisely. Avoid redundant progress narration, file inventories and change summaries unless requested.

For final review, trace affected callers, imports, namespaces, bindings and public contracts. Inspect the actual control flow, XML tags, accessibility, formatting, security and error paths alongside assertions and fixture cleanup. Check that the changes stay in scope and retain unrelated functionality. Static inspection cannot establish compilation, passing tests or measured coverage. When execution is authorized and performed, report the relevant commands and actual outcomes, including warnings. Otherwise identify what remains unverified and why.
