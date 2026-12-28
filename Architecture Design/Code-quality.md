# Code quality

- Prefer simple, maintainable, testable and scalable implementations; avoid excessive nesting, temporary variables, unexplained constants, abbreviations and duplication. Keep related operations together and follow existing naming conventions.
- Validate external input at boundaries and enforce business rules in domain/services and appropriate persistence boundaries; frontend validation alone is insufficient.
- Handle or propagate expected errors; never silently swallow exceptions or mask root causes with arbitrary fallbacks. Provide meaningful safe diagnostics without sensitive data.
- Consider transactions, concurrency, retries, identity, conflicts and consistency. Avoid unnecessary queries, network requests, large loads, allocations, repeated processing/conversions and inefficient loops.
- Use asynchronous database/network/file operations; no .Result or .Wait() shortcuts. Consider thread safety before parallelism and invalidation/consistency before caching.
- Do not sacrifice correctness, readability or maintainability for optimization; do not claim performance gains without measurements or clear technical basis.

## Complexity during implementation

Keep each class focused on one purpose and each method on a cohesive operation. Minimize cyclomatic complexity. Prefer straightforward branches and early returns for invalid or terminal cases when they clarify the normal path. Simplify complex conditional chains, repeated decisions and deep nesting. Avoid unnecessary temporary variables, magic numbers and repeated calculations.

Split an oversized method when distinct responsibilities or decision points can be named and tested meaningfully. For example, separate validation of a transfer acknowledgement from persistence when the branching obscures which records can be removed. Keep related statements together. Avoid wrappers, fragmented abstractions and speculative patterns. Judge responsibility and readability directly without fixed method-length or nesting-depth limits.

Target a **Change Risk Anti-Patterns (CRAP) score below 30** per method. Investigate every reported score of 30 or higher during the task. Identify uncovered outcomes and costly control flow, add meaningful tests and simplify complexity where appropriate. Preserve observable results and failure semantics. Never game scores through artificial calls, vacuous assertions, arbitrary method splitting, exclusions or altered measurement settings. Use available owner reports or explicitly authorized measurements. Report unresolved risks without guessing scores.

## Failure and resource handling

Fix the underlying cause of failures. Diagnostics should explain the problem safely without unnecessary internal details. Consider shared state and resource use before adding parallelism. Check cache invalidation when data, accounts or providers change. Evaluate database, network, file and memory costs during design and implementation.
