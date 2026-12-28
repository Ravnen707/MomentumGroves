# Code quality

- Prefer simple, maintainable, testable and scalable implementations; avoid excessive nesting, temporary variables, unexplained constants, abbreviations and duplication. Keep related operations together and follow existing naming conventions.
- Validate external input at boundaries and enforce business rules in domain/services and appropriate persistence boundaries; frontend validation alone is insufficient.
- Handle or propagate expected errors; never silently swallow exceptions or mask root causes with arbitrary fallbacks. Provide meaningful safe diagnostics without sensitive data.
- Consider transactions, concurrency, retries, identity, conflicts and consistency. Avoid unnecessary queries, network requests, large loads, allocations, repeated processing/conversions and inefficient loops.
- Use asynchronous database/network/file operations; no .Result or .Wait() shortcuts. Consider thread safety before parallelism and invalidation/consistency before caching.
- Do not sacrifice correctness, readability or maintainability for optimization; do not claim performance gains without measurements or clear technical basis.

## Complexity during implementation

Keep each class focused on one purpose and each method on a cohesive operation. Minimize cyclomatic complexity. Prefer straightforward branches and early returns for invalid or terminal cases when they clarify the normal path. Simplify complex conditional chains, repeated decisions and deep nesting. Avoid unnecessary temporary variables, magic numbers and repeated calculations.

Decompose long methods that combine responsibilities, layered conditions, deeply nested control flow or distinct processing stages. A 50-line method with multiple layers of conditional logic is unacceptable. A line count alone cannot decide whether a method is cohesive. Give extracted operations descriptive names. Keep private implementation steps with their owner and put genuinely reusable utilities in the appropriate helper class and folder. For example, separate validation of a transfer acknowledgement from persistence when the branching obscures which records can be removed. Keep related statements together. Avoid wrappers, fragmented abstractions and speculative patterns. Judge responsibility and readability directly without fixed method-length or nesting-depth limits.

Target a **Change Risk Anti-Patterns (CRAP) score below 30** per method. Investigate every reported score of 30 or higher during the task. Prioritize a readable, low-complexity design even when strong coverage already lowers the score. Separate structural problems from missing measurement. Improve the design first, then test the resulting behaviour. Do not fragment a clear method solely because it lacks coverage. Preserve observable results and failure semantics. Never game scores through artificial calls, vacuous assertions, arbitrary method splitting, exclusions or altered measurement settings. Use available owner reports or explicitly authorized measurements. Report unresolved risks without guessing scores.

## Failure and resource handling

Fix the underlying cause of failures. Diagnostics should explain the problem safely without unnecessary internal details. Consider shared state and resource use before adding parallelism. Check cache invalidation when data, accounts or providers change. Evaluate database, network, file and memory costs during design and implementation.

## Example of separating processing stages

**Incorrect** — a transfer mixes eligibility, response validation and storage inside nested loops. It can remove some records before noticing an incomplete receipt.

```csharp
/// <summary>Processes the pending batch.</summary>
private void Transfer()
{
    if (connected)
    {
        if (pending.Count > 0)
        {
            var receipt = Send(pending);
            foreach (var item in pending)
            {
                if (receipt.Contains(item.Id))
                {
                    store.Remove(item.Id);
                }
            }
        }
    }
}
```

**Correct** — the coordinator handles eligibility and dispatch, the private predicate checks the complete receipt, and the store owns the atomic write. The example assumes a stable batch with unique IDs.

```csharp
/// <summary>Transfers eligible records and commits only a fully acknowledged batch.</summary>
/// <exception cref="InvalidOperationException">The response does not confirm the entire batch.</exception>
private void Transfer()
{
    if (!connected || pending.Count == 0)
    {
        return;
    }

    var receipt = Send(pending);
    if (!ConfirmsBatch(receipt))
    {
        throw new InvalidOperationException("Incomplete transfer receipt.");
    }

    store.AcknowledgeBatch(pending);
}

/// <summary>Checks that each pending ID was acknowledged exactly once.</summary>
/// <param name="receipt">The identifiers returned by the receiver.</param>
/// <returns>Whether the receipt covers the batch without duplicates or extras.</returns>
private bool ConfirmsBatch(IReadOnlyCollection<Guid> receipt)
{
    return receipt.Count == pending.Count && pending.Select(item => item.Id).ToHashSet().SetEquals(receipt);
}
```

Use the application's asynchronous network and storage contracts for real I/O.
