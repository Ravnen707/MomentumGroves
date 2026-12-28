# C# standards (production and tests)

Apply these rules to production, tests, helpers, fixtures, repositories and newly generated C#.

## Rider formatting and line length

Follow Rider's **Reformat Code (Ctrl+Alt+L)** conventions for the affected file. Inspect applicable `.editorconfig` settings and Rider solution/project settings for indentation, tabs or spaces, spacing, continuation alignment, wrapping and the configured right margin. Respect file-specific settings. Never change formatting configuration or the margin without explicit owner authorization. If no margin is discoverable, preserve the surrounding conventions and flag any material uncertainty. Do not invent a numeric limit or reformat unrelated code.

- Keep readable declarations, constructors (including primary constructors), signatures, attributes, calls, arguments, assignments, conditions, LINQ and returns on one line when they fit. Wrap only when the margin or mandatory formatting requires it, at syntactic boundaries with consistent indentation. Do not shorten meaningful names or expand every argument onto its own line unnecessarily.
- Include class declarations, parameters, variables and constants. Use available horizontal space. Break statements exceeding the margin at logical syntax boundaries with aligned continuations.
- Indent each block consistently. Preserve conventional spacing after control keywords, after commas and around binary operators. Keep member access and argument lists free of stray spaces. Formatting never overrides required braces, method bodies, return statements or XML documentation.

**Incorrect when the call fits**

```csharp
var total = CalculateTotal(
    portionAmount);
```

**Correct**

```csharp
var total = CalculateTotal(portionAmount);
```

## Names and accessibility

- Explicitly declare top-level application types public; use public members for cross-class access and private for implementation details. Do not introduce internal or sealed on application types/members; ordinary classes use public class.
- Review existing accessibility/inheritance individually before changing it; check callers, exposed types and override boundaries. No bulk modifier replacement. Use static independently of accessibility; preserve framework-required override modifiers.
- Omitting a top-level access modifier makes the type `internal`. Making a type public expands its API and removing `sealed` may allow inheritance or further overrides. Use `static` when instance state is unnecessary.
- Follow project naming conventions. Choose descriptive names for classes, methods, parameters, generic type parameters, local variables and lambda parameters. Prefer `searchQuery`, `TEntry` and `entry => entry.Name` over unexplained initials. Preserve existing wire names and public contracts when improving local names.

## Control flow and methods

- All if/else if/else/for/foreach/while/do bodies require explicit braces, opening and closing on separate lines, with proper indentation. This includes single statements and each branch in a chain.
- Use block-bodied methods and explicit return statements for returned values; no expression-bodied methods as shortcuts for normal implementations.

**Incorrect**

```csharp
if (isValid)
    Save();
```

**Correct**

```csharp
if (isValid)
{
    Save();
}
```

**Incorrect**

```csharp
public double CalculateTotal(double amount) => amount * 2;
```

**Correct**

```csharp
/// <summary>Calculates twice the supplied amount.</summary>
/// <param name="amount">The original amount.</param>
/// <returns>Twice the supplied amount.</returns>
public double CalculateTotal(double amount)
{
    return amount * 2;
}
```

## XML documentation

- Document every new method and constructor at every access level, including event handlers, async methods, tests and helpers. Add missing XML documentation to modified methods and update changed behaviour, parameters and returns. Include private methods, controller actions, services, repositories, setup and teardown methods and test cases, even when their purpose seems obvious. Apply the same update rule to modified constructors.
- Use `///` XML immediately above the declaration and any attributes. Ordinary comments cannot replace XML documentation. Explain the contract, including meaningful side effects or rejection behaviour. Never leave empty tags or placeholders.
- Provide a meaningful `<summary>`, a `<param>` matching every parameter name, and a `<typeparam>` matching each generic parameter. Document returned values with `<returns>`, including what an asynchronous task completes with. Omit returns for constructors and void methods. Use `<exception cref="...">` for relevant exceptions with the triggering condition.

**Private generic method**

```csharp
/// <summary>Reads the first entry in display order.</summary>
/// <typeparam name="TEntry">The type of a displayed entry.</typeparam>
/// <param name="entries">Entries in display order.</param>
/// <returns>The first displayed entry.</returns>
/// <exception cref="ArgumentNullException">The list is null.</exception>
/// <exception cref="InvalidOperationException">The list is empty.</exception>
private static TEntry FirstEntry<TEntry>(IReadOnlyList<TEntry> entries)
{
    ArgumentNullException.ThrowIfNull(entries);
    if (entries.Count == 0)
    {
        throw new InvalidOperationException("The list is empty.");
    }

    return entries[0];
}
```

**Constructor**

```csharp
/// <summary>Creates a catalogue client using the supplied transport.</summary>
/// <param name="http">The anonymous client for public catalogue requests.</param>
public CatalogueClient(HttpClient http)
{
    _http = http;
}
```

See [Testing](Testing.md) for a documented NUnit example.
