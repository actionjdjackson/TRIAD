# Algebra attributes and update statements

TRIAD uses **`@algebra(Name)`**, selected by the user on December 3, 2026. This replaces the working draft's `@Name` shorthand. `std` is an algebra name; `algebra` is the attribute name. Unknown attributes and unknown algebras are errors, not ignored metadata.

## Three places to select an algebra

A lexical block:

```triad
@algebra(Consensus) {
    result = a & b;
}
```

A function definition:

```triad
@algebra(std)
func ordered(a: trit, b: trit) -> trit {
    return a & b;
}
```

An explicit file default for subsequent function definitions:

```triad
@algebra(Consensus);
```

The semicolon distinguishes a file default from a function annotation. A function annotation overrides its file default. Without either, the default is `std`. File defaults affect subsequent definitions, not earlier ones. Each imported file keeps its own defaults and function context; see [modules and statements](modules-and-statements.md).

Block scopes restore the enclosing algebra on exit. Their local declarations stay local; assignments to visible outer `var` bindings persist. An inner algebra searches only its own definitions and declared parent chain. It never borrows unrelated operators from the previously enclosing algebra. Algebra selection does not change a value's type or representation.

Functions retain their defining algebra regardless of caller context. Arguments are evaluated left to right in the caller's context, then the callee's body uses its own defining context. An inherited operator body likewise retains the algebra in which that body was defined. Operator signatures are resolved statically before their expressions are lowered to TIR; no runtime algebra variable or switching instruction exists.

## Define and inherit an algebra

```triad
algebra Consensus extends std for trit {
    override infix & (a: trit, b: trit) -> trit {
        if a == b { return a; }
        return 0;
    }
}

func main() -> trit {
    @algebra(Consensus) {
        return -1 & +1; // 0; std would produce -1
    }
}
```

Current rules:

- One parent per algebra; unknown parents and cycles are rejected. A parent other than `std` must have the same target type as its child.
- Parentless algebras have no implicit parent. Write `extends std` when standard fallback is intended.
- `override` is mandatory for an inherited signature and forbidden when there is no inherited signature.
- Duplicate algebra names and duplicate operator signatures are errors; `std` cannot be redeclared.
- Operator parameters must have the algebra's target type, with one operand for prefix and two for infix. This initial implementation requires the result to have that same target type. Arbitrary mixed-type signatures and overload sets are not implemented.
- Numerical `trit` and concrete `ti<N>` types may be algebra targets; bool operators remain fixed.
- Eligible infix symbols are `+`, `-`, `*`, `/`, `%`; trit targets may also define `&`, `|`, and `^`. Eligible prefix customization is trit `!` only.
- Numeric unary `+`/`-`, Boolean negation, built-in comparisons (including `<=>`), assignment mechanics, and branching remain fixed.
- Operator bodies may use declarations, assignments, loops, conditionals, calls, and nested algebra scopes. Type errors in unused definitions are still rejected.

The named constants `Trit.True`, `Trit.Unknown`, and `Trit.False` represent +1, 0, and -1 as `trit` values. They do not change the meaning of conditions: ordinary `if` still treats any nonzero trit as active. Boolean `&&` and `||` are fixed, bool-only, short-circuit operators and are not algebra-customizable. For trit operators, standard `& = min(a,b)` follows the draft's provisional ordered conjunction; standard trit `|` and `^` truth tables remain unspecified and are not silently borrowed from TIR's similarly named digit operators. A custom algebra may define those signatures explicitly without `override` when there is no inherited definition.

Operator precedence is fixed across algebras. Highest to lowest: calls/parentheses; prefix; multiplication/division/remainder; addition/subtraction; relational/spaceship; equality; `&`; `^`; `|`; three-way selection. There is no reassociation, commutative reordering, or inference of algebraic laws from inheritance.

## Functions and implementation limits

The frontend accepts named functions with typed, immutable parameters and supported value or `void` return types, in any declaration order. `main` remains parameterless. Calls support bounded inlining; standalone call statements and explicit sibling-file imports are implemented. Overloading, mutable global variables, package discovery, and separate object-file compilation are not implemented. Typed exported constants are supported; see [exported typed constants](exported-typed-constants.md). Constrained generic functions are available through statically resolved protocols; see [value structs](value-structs.md#statically-resolved-protocols).

Calls and custom operator bodies expand into ordinary typed SSA blocks with return-merge parameters. Recursive calls/operators, expansion deeper than 32, and compilation work exceeding 100,000 generated instructions/blocks (including definition checking) are rejected. This is bounded inlining, not a general runtime call stack. It preserves defining-algebra behavior without requiring a new TIR call instruction. The existing assembly backends' register and image-size limits still apply; larger expanded programs can run in the interpreter yet be rejected for assembly emission.

## Increment and compound assignment

These statement forms are implemented:

```triad
var i: ti<12> = 1;
var total: ti<12> = 0;
while i <= 10 {
    total += i;
    i++;
}
```

The result is 55. `i--;` is also supported. Increment/decrement requires a mutable `ti<N>` local. Both forms are **statements only**: `return i++;`, `var old: ti<12> = i++;`, and prefix `++i` are rejected. Thus there is no implicit decision here about old/new values inside larger expressions.

Compound forms are `+=`, `-=`, `*=`, `/=`, `%=`, `&=`, `|=`, and `^=` when the underlying operator signature exists. The destination is currently a simple mutable local name; there are no indexing/property lvalues. Its previous value is captured, the right-hand expression is evaluated once, the active algebra's underlying operator is applied, and assignment occurs once. Types cannot change.

`i++` lowers as `i += 1`; `i--` as `i -= 1`. Consequently a custom `+`/`-` can change their mathematical behavior. Under std they perform checked integer updates; overflow and division-by-zero traps remain intact. For example, a custom `+` that subtracts its right operand makes `i++` decrease i. Assignment itself is never overridable.

`+=>` remains a dedicated polarity token and is recognized before `+=` or `+`. The new update tokens do not change polarity syntax.

## What else could use @?

`@target(REBEL6);`, `@target(RV32I);`, and `@target(MacOS_ARM64);` are now implemented as file-level selections; see [targets](targets.md).

The remaining attributes below are **future design candidates**, not implemented:

| Candidate | Possible purpose | Important constraint |
|---|---|---|
| `@deprecated(...)` | Migration diagnostics | A diagnostic, not a semantic replacement |
| `@test` | Discover source-language tests | Requires an actual TRIAD test runner |
| `@inline` | Suggest call expansion | Must preserve results and evaluation order |
| `@pure` | Request purity checking | Requires checking; the annotation is not proof |
| `@laws(...)` | Request algebra-law verification | Must not enable rewrites without verification |

Use attributes for explicit declaration/execution context or tool metadata. Keep ordinary operations, mutability (`let`/`var`), and mathematical operators in the language itself. This is why `@algebra(std)` scales better than assigning each algebra its own attribute name. No Swift compatibility or identical Swift attribute behavior is implied.

## Run and verify

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/algebra.triad
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/updates.triad
```

Expected results: `-1 : trit` and `55 : ti<12>`. `TriadAlgebraTests` covers truth tables, inheritance, defining-context calls, nested restoration, static errors, lazy calls, checked updates, and evaluation order. The offline `tools/backend/check_frontend.py` corpus now includes these examples. Native output is assembled and round-tripped; native execution remains unverified until the matching simulator is available.
