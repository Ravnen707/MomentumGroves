# Automated coverage and testing

- For every new or modified production method or feature, review relevant tests and develop or update corresponding automated coverage in the same implementation task. Identify expected outcomes during design. Preserve existing tests, then implement comprehensive coverage after production restructuring following the [implementation sequence](Development.md#implementation-sequence). Creating and modifying in-scope tests and supporting fixtures is authorized as part of functional development. Execution and coverage collection remain owner-controlled under [repository routing](README.md).
- Derive expectations independently from approved requirements, business rules and known results. Never infer expected results solely from implementation output. Correct production defects exposed by valid tests. Preserve valid expectations unless an explicitly approved requirement changes them.
- Never weaken assertions, remove meaningful coverage, suppress failures or encode implementation-specific results to obtain passing tests. Include production code and affected tests in final static review.
- Reserve manual checks for functionality that automation cannot adequately verify.

## Test design and isolation

- Design for testability: expected behaviour, invalid/boundary/null/empty inputs, failures, duplicate/repeated operations, state changes, consistency, concurrency, regressions and integration boundaries. Meaningful behavioural coverage matters more than counts; passing tests do not prove absence of defects.
- Use existing NUnit projects and conventions; no new test framework without authorization. Use descriptive scenario/outcome names, parameterized tests where useful, Arrange/Act/Assert and appropriate NUnit setup/teardown and case sources.
- Tests must be independent, repeatable and order-independent. Reuse fixtures/helpers where justified; never mock the behaviour under test or weaken assertions merely to pass. C# and XML rules apply to tests.
- Isolate synthetic test data from real data and never delete unrelated data; clean up only exact test-created records. Never test against production Supabase. Use disposable or separate test infrastructure for real integration.
- Report remaining coverage gaps and unverified behaviour.

## Coverage and correctness

Target **100% meaningful line and branch coverage** of applicable, testable production code, including backend, shared and portable Mobile code. Inspect each changed method and reachable path. A single successful call cannot establish rejection or recovery behaviour. Exercise private paths through observable public outcomes. Never expose implementation details solely to raise coverage.

- Derive expected results from approved requirements, mathematical results, business rules and functional contracts. For rejected operations assert the specific exception, error or status and verify relevant state, data and pending work remain intact.
- Exercise success, expected failure, invalid, missing, null and empty values, boundaries, precision, rounding, overflow and underflow where applicable. Cover condition combinations, exceptions, invalid state transitions and regressions.
- For integrations cover persisted state after reopening, partial failures, recovery, cancellation, retries, duplicate acknowledgements, synchronization conflicts, authorization and account isolation as applicable. Include preservation of historical data.
- Never ignore failing tests, exclude code, add meaningless execution or manipulate metrics. Explain each genuine gap by naming the path, the technical limitation and the remaining verification. When analyzing supplied or authorized reports, account for shared and linked sources once using compatible reports. Never average suite percentages. Apply the [complexity guidance](Code-quality.md) alongside coverage.

## Choose the existing test environment

- **Backend and shared** — use the existing NUnit projects organized by feature. Use `[TestCase]` or `[TestCaseSource]` for related inputs, `[SetUp]` and `[TearDown]` for appropriate fixture lifecycle. Test a shared rule once at its owner, then verify platform-specific mapping, persistence and presentation where they affect the outcome.
- **Web UI** — use the existing Playwright suites for changed interactions and complete workflows. Cover navigation, input validation, successful and rejected actions, errors, preserved drafts, recovery and persisted results. Backend tests alone cannot establish browser behaviour. Follow [Web](Web.md) for selectors, fixtures and waiting.
- **Mobile and MAUI** — use the existing portable Mobile environment for changed ViewModels, services, validation, calculations, state management, persistence, synchronization, navigation decisions and platform-independent interactions. Follow [Mobile](Mobile.md) for provider fixtures and owner-controlled device checks. Separate portable scanner parsing from camera capture, actual permissions and hardware behaviour.

## Examples

**Incorrect** — deriving the expected value by calling the same method again allows an incorrect result to pass.

```csharp
var expected = calculator.CalculateTotal(amount);
Assert.That(calculator.CalculateTotal(amount), Is.EqualTo(expected));
```

**Correct** — for the illustrative doubling contract in [Coding standards](Coding-standards.md), the cases independently specify the expected arithmetic.

```csharp
/// <summary>Checks doubling at zero and with a fractional input.</summary>
/// <param name="amount">The original quantity.</param>
/// <param name="expected">The independently calculated double quantity.</param>
[TestCase(0, 0)]
[TestCase(1.25, 2.5)]
public void CalculateTotalDoublesTheAmount(double amount, double expected)
{
    var total = calculator.CalculateTotal(amount);
    Assert.That(total, Is.EqualTo(expected));
}
```

**Failure example** — checking only that a transfer returned or that a button exists misses data loss. For a wrong serving acknowledgement, assert the specific rejection, reopen the store and verify the original pending IDs and measurements. Retry with the correct acknowledgement and verify only confirmed records were removed. In Playwright, submit invalid input, assert the visible validation message and retained draft, correct it and verify the saved result after reload.
