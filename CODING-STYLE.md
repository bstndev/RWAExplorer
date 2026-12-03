# Coding style

The C# in this repository favours **explicit code that reads top to bottom** over compact modern syntax.
A reader who knows any C-family language should follow every line without knowing recent C# features.
These rules apply to all hand-written code in `src/` and `tests/`. EF Core migrations (`Persistence/Migrations/`)
are generated code and are left as generated.

`.editorconfig` sets the matching IDE preferences (as suggestions: they never fail the build).

## Rules

### 1. Null checks: `== null` / `!= null`, then `.Value`

```csharp
// Yes
if (liquidityUsd == null || liquidityUsd.Value < 0 || double.IsNaN(liquidityUsd.Value))
{
    return ...;
}
double liquidity = liquidityUsd.Value;

// No
if (liquidityUsd is not { } liquidity || liquidity < 0) ...
if (state is null) ...
```

A `double?` can be `null`, but its value can still be negative, `NaN` or infinite: data from the API is
validated explicitly.

### 2. No property, relational or logical patterns

Use `==`, `<`, `&&`, `||`. No `is > 0`, `is A or B`, `is not`, `and`, `var x` inside an `is`.
A plain type test (`x is SomeType`) is allowed.

```csharp
// Yes
return status == ValueStatus.Ok || status == ValueStatus.Capped;

// No
return status is ValueStatus.Ok or ValueStatus.Capped;
```

### 3. No switch expressions

Use `if / else if / return`, or a classic `switch` statement with `case` and `default`.

```csharp
// Yes
if (ratio == null)
{
    return new LiquidityAssessment(LiquidityClass.Tradable, null, LiquidityReason.TradableRatioUnknown);
}
if (ratio.Value >= t.TradableMinRatio)
{
    return new LiquidityAssessment(LiquidityClass.Tradable, ratio, LiquidityReason.Tradable);
}
return new LiquidityAssessment(LiquidityClass.Thin, ratio, LiquidityReason.LowRatio);

// No
return ratio switch { null => ..., var r when r >= t.TradableMinRatio => ..., _ => ... };
```

### 4. No expression-bodied members (`=>`)

Methods, properties, constructors and operators have a block body. A computed property uses `get { ... }`
and has **no setter**: its value is derived, so a setter could make it inconsistent.
Lambdas (LINQ, minimal API endpoints, DI registration) are fine.

```csharp
// Yes
public double? TrustedValueUsd
{
    get
    {
        if (Status.CountsInTotals())
        {
            return SolanaValueUsd;
        }

        return null;
    }
}

// No
public double? TrustedValueUsd => Status.CountsInTotals() ? SolanaValueUsd : null;
```

Stored data uses auto-properties (`{ get; set; }`, `{ get; init; }`), never a private field plus a
property that only wraps it.

### 5. `new` names its type

`new LiquidityAssessment(...)`, never target-typed `new(...)`.

### 6. Explicit collections

`new List<T>()`, `new[] { a, b }`, `Array.Empty<T>()`, `Enumerable.Empty<T>()`.
No collection expressions (`[]`, `[a, b]`), spreads (`..`), ranges (`x[..n]`) or from-end indexes (`x[^1]`).

### 7. Injected services: explicit constructor and fields

No primary constructor on a class. Each dependency is a `private readonly` field set in the constructor:

```csharp
public sealed class SyncRunner : IDisposable
{
    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _time;

    public SyncRunner(IServiceScopeFactory scopes, TimeProvider time)
    {
        _scopes = scopes;
        _time = time;
    }
}
```

Positional `record` / `record struct` declarations keep their parameter list: that is what defines them.

### 8. `var` only when the type is visible on the right

`var stopwatch = Stopwatch.StartNew();` or `var list = new List<Token>();` is fine.
Otherwise write the type: `double? ratio = null;`, `SyncState? state = await ...`.
Anonymous types (EF Core projections) require `var`.

### 9. Ternary operator only when short

`a ? b : c` is fine on one line, without patterns. Anything longer becomes `if / else`.

### 10. Still allowed

File-scoped namespaces, `record`, `init`, `required`, `with`, named tuples and their deconstruction,
string interpolation, raw string literals (JSON in tests), `async`/`await`, `using` declarations, LINQ,
`??` and `?.`.

## Choosing a type

| Kind | Use | Why |
|---|---|---|
| EF Core entity (`Token`, `TokenSnapshot`…) | `class` with `{ get; set; }` | EF Core tracks changes by setting properties and identifies an entity by its key. A record's value-based equality would make two different rows with the same values "equal". |
| Settings (`LiquidityThresholds`, `ValuationSettings`) | `sealed record` with `init` properties | Immutable after creation, compared by value, a variant is easy to build: `Default with { TradableMinRatio = 0.05 }`. |
| Small computation input / output (`ValuationInput`, `LiquidityAssessment`) | `readonly record struct` | Immutable value type: copied, never null, no heap allocation, equality and `ToString` generated. |
| Service (`SyncRunner`, sync jobs, API client) | `sealed class` with an explicit constructor | Dependencies are visible as fields (rule 7). |
