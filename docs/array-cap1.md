# ARRAY-CAP1 · Explicit array capacity

Hypothesis — name-first local literals can use existing capacity allocation
and adaptive mutation while a separate fixed-length mode preserves the
declared length through copies and checked mutations.

## Source rules

See [arrays](arrays.md#choosing-length-and-capacity) for the syntax.
CAP1 adds name-first local declarations with `=` and array literals.
Use `[T]` for parameters and return types. Runtime sizes are integer
expressions evaluated once before any element expression. Negative
sizes and initializers longer than the requested size trap with
InvalidAllocationSize before the prefix is evaluated. Size zero is legal.

- `T[n]` sets an initial capacity. Push can grow past n.
- `T[n!]` limits the count to n. Pop leaves spare capacity.
- `T[n=]` fixes the count at n. Unspecified elements receive the ordinary
  buffer default, including numeric zero, false, the zero trit, NUL or
  an empty string. An indexed write through a mutable binding is allowed.

Capacity queries use `.capacity` without parentheses. The statement
`a.reserve(n)` ensures at least n cells without changing count. Increasing
either fixed policy beyond its limit traps with IndexOutOfBounds.
Ordinary copies preserve the buffer policy. Slices and concatenations
produce fresh growable buffers. Reassigning a literal with `=` to a
fixed declaration reuses its original evaluated size. CAP1 rejects
other whole-array replacements of fixed declarations. A growable
reservation is an allocation property, so a later assignment can replace it.

## Implementation scope

Sized literals and reserve use the adaptive element set, including
ti<1> through ti<27>, bool, trit, char, string, float, floatp and the
two complex aliases. Unsupported widths or formats receive a diagnostic.
A compilation using the new capacity syntax or members selects
capacity-aware push and pop for supported arrays across its modules.
This keeps fixed policies on values crossing functions and branches.
It can change allocation counts, resource-limit behavior and backend
requirements for other arrays in the same compilation. Existing programs
using only the original array operations retain their prior lowering.

The interpreter and generated C# use the same runtime checks.
[ARRAY-CAP2](array-cap2.md) extends the expanded VM backends to enforce
fixed length and describes the playground rebuild.

## Reproduction

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/array-capacity.triad
dotnet test tests/TIR.Tests -c Release --filter FullyQualifiedName~ArrayCapacitySyntax
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ArrayCapacitySyntax
dotnet test TRIAD.slnx -c Release
```

The example prints 3, 4, 3, 10, 15 and 0 on separate lines. Tests also
exercise TIR text round trips, size expression evaluation, fixed-policy
copies, rejection of invalid declarations and VM target diagnostics.
