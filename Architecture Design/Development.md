# Development

- Implement authorized cross-platform changes together with their tests in the same task. No intermediate manual approval is required between platforms or functional areas. Respect explicitly limited scopes.

## Implementation sequence

1. Design the behaviour and its architectural placement. Review existing tests, independent expectations and failure paths before changing the implementation.
2. Implement or refactor production code into its intended maintainable structure. Apply [Code quality](Code-quality.md) first and preserve regression tests throughout refactoring.
3. Develop or update comprehensive [automated tests](Testing.md) against the resulting design. Do not spend time building a comprehensive suite specifically around an implementation already scheduled for substantial restructuring.
4. Review production code and tests together statically. Correct confirmed defects, missing scenarios and guideline violations in scope.
5. Perform final static verification of the corrected result.

Work in cohesive areas. Each change includes its automated tests in the same task. Never defer tests to a later feature, release or separate initiative. The sequence grants no execution permissions.

Before renaming a public method, endpoint, model, HTML identifier or configuration key, inspect references and compatibility across all consumers. Explain material conflicts before making incompatible or destructive changes.

Apply the [development strategy](Architecture.md#permanent-development-strategy) when designing features. Mobile-first describes the functional and user-experience reference. It introduces no separate delivery phase or approval gate. During the current initiative, use the [alignment guidance](Architecture.md#current-alignment-initiative) for existing functionality.

## Documentation, verification and reporting

- Keep README/setup documentation accurate when authorized changes affect installation, configuration, dependencies, databases, authentication, behaviour, testing or deployment. Do not document nonexistent functionality as implemented.
- Write documentation and comments in English unless instructed otherwise. Inline comments explain meaningful decisions or constraints, not obvious statements; XML requirements remain mandatory.
- Before completion, statically inspect the changes against all applicable rules: scope, architecture, placement, references, formatting, XML docs, duplication, security, data integrity, preserved behaviour and affected tests. Correct confirmed in-scope defects and perform final static verification in the same task.
- Do not claim successful builds, tests or runtime verification unless actually performed. Report incomplete work, blockers, unresolved warnings/defects, material decisions, limitations, missing verification and necessary owner steps concisely. Avoid redundant progress narration, file inventories and change summaries unless requested.

For final review, trace affected callers, imports, namespaces, bindings and public contracts. Inspect the actual control flow, XML tags, accessibility, formatting, security and error paths alongside assertions and fixture cleanup. Check that the changes stay in scope and retain unrelated functionality. Static inspection cannot establish compilation, passing tests or measured coverage. When execution is authorized and performed, report the relevant commands and actual outcomes, including warnings. Otherwise identify what remains unverified and why.
