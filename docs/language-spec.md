# TRIAD: implemented frontend subset

CX3 adds complex scalars, imaginary literals and limited local type inference. See [complex scalars](complex-cx3-cx4.md). [CX6E1](complex-cx6e1-source-tir.md) adds explicitly typed homogeneous complex arrays for interpreter and NativeAOT execution; [CX6E2](complex-cx6e2-compiler.md) connects those arrays to the opt-in expanded-v6 VM capability. See [CX6F](complex-cx6f-acceptance.md) for a consolidated feature and verification matrix.

**Implementation status, not the language contract.** The supplied [v0.3 working draft](triad-v0.3-working-draft.txt) defines the intended language. See the [conformance audit](v0.3-conformance.md) for missing features and current semantic differences. Restrictions below describe the current compiler, not decisions to remove features from TRIAD.

This document describes the implemented frontend and its scalar foundation in `src/TRIAD.Compiler`, not the entire proposed TRIAD language. The separate `TRIAD.Float` reference implementation and the floating-point design discussed in “TRIAD Syntax Design” remain intact. The supported source float subset is documented in [source floats](source-floats.md).

## First program

```triad
func main() -> ti<12> {
    var total: ti<12> = 0;
    var i: ti<12> = 1;
    while i <= 10 {
        total = total + i;
        i = i + 1;
    }
    return total;
}
```

This returns `55`. See `examples/triad/sum.triad` and `diamond.triad` for complete runnable sources.

## Syntax and types

One parameterless `func main() -> type { ... }` is required. The entry may also return `void`. Additional named functions with typed parameters and value or void returns are supported through bounded inlining; see [algebra attributes and calls](algebras.md). The frontend accepts scalar types `bool`, numerical `trit`, `ti<N>` for N from 1 through 256, and `tf<P,E>` with P=2..256 and E=2..9. These are distinct types, including `bool` versus `trit` and `trit` versus `ti<1>`. Boolean literals are `false` and `true`; integers cannot initialize bool. `Trit.True`, `Trit.Unknown`, and `Trit.False` are named `trit` constants with values +1, 0, and -1 respectively; they are not Boolean literals. `Trit` is a reserved namespace. Names are case-sensitive ASCII identifiers; `//` starts a line comment; `/* ... */` is a non-nesting block comment. Comments preserve source line boundaries and are not recognized inside literal text. Interpolation expressions may contain single-line block comments but not line comments or raw line breaks. Complete statements end with a newline or semicolon; multiple same-line statements require semicolons. Control-flow bodies require braces. See [statement endings, counted loops, and explicit modules](modules-and-statements.md) for continuation and visibility rules.

Declarations require an explicit type and initializer:

```triad
let limit: ti<12> = 10;
var count: ti<12> = 0;
count = count + 1;
```

`let` is immutable; `var` permits assignment. Variables must be declared before use. Declarations inside an if/else/while body are local to that body. Shadowing a visible name is rejected. Assignment cannot change a variable's type, and there are no implicit conversions between declared types.

Integer literals are decimal, with unary `-` for negative values. A declaration, assignment, or return supplies the expected type. Every literal must fit that type; intermediate arithmetic is also checked. A signed literal may initialize `trit` with −1, 0, or +1. Unary `-` and `!` invert trit polarity; unary `+` preserves it. Binary arithmetic on trit is not implemented.

Arithmetic operators are `+`, `-`, `*`, `/`, `%`, unary `-`/`+`, and parentheses. Unary negation binds most tightly, followed by multiplication/division/remainder, then addition/subtraction. Binary arithmetic associates left to right. Binary arithmetic operands must have the same `ti<N>` type. Division truncates toward zero; remainder has the dividend's sign. Overflow and division by zero trap at execution rather than silently wrapping. These checked rules also apply to compile-time constant evaluation where supported.

## Conditions and control flow

```triad
if count < limit {
    count = count + 1;
} else {
    return count;
}
```

Comparisons `<`, `<=`, `>`, `>=`, `==`, and `!=` now produce first-class `bool` values. `<=>` produces a numerical `trit` (−1, 0, +1). Numeric operands must have matching types; bool supports equality/inequality only. Numeric comparison operands infer their common type from typed operands; literal-only comparisons still use the provisional `ti<12>` default. No implicit bool/trit or mixed-width conversion is permitted in source.

Ordinary `if` accepts bool or trit: `true` or a nonzero trit activates the body, so both `Trit.True` and `Trit.False` activate it while `Trit.Unknown` does not. This is a condition rule, not an implicit type conversion. `!bool` is Boolean negation, while `!trit` and `-trit` invert polarity. The `while` rule uses the same bool/trit activation and reevaluates its condition on each iteration. Integers have no implicit truthiness. Boolean `&&` and `||` short-circuit left to right and accept only bool operands; they do not operate on trits.

Polarity branches require a trit selector, evaluated once:

```triad
if value <=> threshold {
    -=> result = -1;
    0=> { result = 0; }
    +=> result = 1;
}
```

Each arm is a single statement or a braced block. Missing arms do nothing, unless an `else` block supplies the unmatched fallback. Duplicate labels, mixed labeled/unlabeled bodies, and fallback after all three labels are compile-time errors. Arm-local declarations do not escape their arm.

Three-way selection is a lazy expression:

```triad
let state: trit = 0;
let maximum: ti<2> = 4;
let answer: ti<2> = state : maximum + 1 : 1 : maximum + 1;
```

This yields 1 without overflowing. Only the selected arm executes; all arms are statically type-checked and must have the same type. A compound selector must be parenthesized: `(a <=> b) : negative : zero : positive`. Nest a selection inside parentheses when it is itself an arm or an arithmetic operand. Array push/pop expressions can mutate their named receiver; assignments remain statements.

Precedence, highest first: parentheses; prefix `!`, `-`, `+`; `*`, `/`, `%`; `+`, `-`; `<=>`, `<`, `<=`, `>`, `>=`; `==`, `!=`; trit `&`, `^`, `|`; Boolean `&&`; Boolean `||`; three-way selection. Ordinary binary operators associate left to right. Chained relational comparisons are rejected by type checking. Algebra scopes do not change precedence. Only trit `&` has a standard truth table in the current implementation.

`else` is optional. Nest an `if` inside an `else` block for additional alternatives; `else if` shorthand is not implemented. `while` and counted `for (initializer; condition; update)` test before each iteration. Both header semicolons are required; the initializer variable is loop-local. See [loop rules](modules-and-statements.md#counted-for-loops). Integer [range loops](modules-and-statements.md#integer-range-loops) use `for n in start...end` (inclusive) or `for n in start..<end` (exclusive upper bound), with immutable loop variables and bounds evaluated once. `break` exits the innermost loop; `continue` advances its next iteration, including the update for counted loops. See [loop control](loop-control.md). Statement `i++`/`i--` and compound assignment are now supported; see [update semantics](algebras.md#increment-and-compound-assignment). Return may occur inside branches/loops; every potentially falling-through value-returning function path must return a value. Void functions allow implicit completion and bare return; see [void and standalone calls](void-functions.md). Constant conditions do not prove termination or remove paths.

## Compilation and SSA

`TriadCompiler.CompileFile(path)` resolves explicit sibling-file imports; `TriadCompiler.Compile(source, sourceName, moduleResolver)` supports an optional in-memory resolver. Both return the raw TIR program, its validated snapshot, and readable TIR text. A bound expression layer checks result and operand types before expression emission, including every lazy arm. The frontend generates unique SSA values for expression results and assignments. Branch joins receive parameters only for outer variables whose live incoming versions differ. Every visible mutable variable becomes a loop-header parameter, with the preheader and backedge supplying its current version. Branch-local variables never leak into the enclosing scope.

The generated TIR is passed through the existing parser and full validator. Dominance, type consistency, branch arguments, and terminators are checked before an executable validated snapshot is returned. Runtime budgets count the resulting TIR instructions and terminators, not source statements. Lazy expressions lower to branches and a typed merge parameter. Eager TIR `tselect3` is used only to choose already-safe Boolean constants for comparisons and negation, not to evaluate source selection arms.

TIR now has a distinct `bool` scalar, encoded as 0/1. Negative constants are invalid. Bool parameters, returns, and stored values retain their type. The compiler uses explicit checked TIR conversions when bridging bool or numerical trit to primitive operations; source-level implicit conversions remain forbidden. Numeric/tritwise operations do not accept bool. See [TIR syntax](../TIR-SYNTAX.md).

Syntax/type errors include the source name, line, and column. Backend subset errors and runtime traps do not yet carry original source locations. Source size is limited to 100,000 characters; parsing and expression lowering enforce depth limits of 128 to avoid unbounded recursion.

## Command line

From the repository root:

```sh
dotnet build TRIAD.slnx -c Release
dotnet run --project src/TRIAD.Cli -c Release --no-build -- run examples/triad/sum.triad
dotnet run --project src/TRIAD.Cli -c Release --no-build -- check examples/triad/sum.triad
dotnet run --project src/TRIAD.Cli -c Release --no-build -- emit-tir examples/triad/sum.triad
dotnet run --project src/TRIAD.Cli -c Release --no-build -- emit-native examples/triad/sum.triad
dotnet run --project src/TRIAD.Cli -c Release --no-build -- emit-r2r examples/triad/sum.triad
```

Each command accepts an optional final positive `max-steps` argument (default 100,000). The REBEL6 and RV32I research backends additionally restrict this to at most 1,000,000; MacOS_ARM64 accepts any positive 32-bit budget. Emission writes to standard output; redirect it to a file if desired. Shell redirection can truncate an existing file before compilation runs, so choose a fresh destination.

Exit codes: 0 success, 1 runtime trap, 2 invalid source/options or unsupported backend feature. `run` executes compiled TIR in the reference interpreter. It does not execute native machine code. Backend support depends on the selected path. The interpreter supports source integer widths through `ti<256>`. RV32I basic scalar operations support `ti<1..19>`, while its software scalar operations are limited to `ti<1..12>`; direct native REBEL6 and the MacOS C11 route have scalar limits through `ti<12>`. MacOS NativeAOT supports the richer documented source subset, including wider integers and floats. Unsupported emission is rejected rather than approximated. Integer multiplication, division, and remainder lower only on paths and widths listed in the [target capability matrix](targets.md#current-capability-matrix).

`@target(MacOS_ARM64);` selects native Apple Silicon compilation. `build` requires
`-o executable`; it compiles through generated C11 and Apple Clang/LLVM, then links
a macOS ARM64 executable. `emit-c`, `emit-llvm`, and `emit-asm` expose its stages for integer programs. Float-bearing programs instead use NativeAOT with an exact arithmetic runtime; `emit-csharp` exposes their lowering.
See [native build commands and runtime exit codes](targets.md#apple-silicon).

## Floating-point integration status

The existing `TRIAD.Float` library provides `FloatFormat`, exact `Rational` values, validated `TernaryFloat` construction, special values, and rounding. `TieMode.EvenRank` and `TieMode.TowardZero` select the tie rule for nearest rounding; the latter is not a general directed-round-toward-zero mode. `FloatArithmetic` now implements same-format addition, subtraction, multiplication, and division using exact rationals with one rounding step, including explicit NaN/infinity/zero rules. See [floating-point arithmetic](floating-point.md).

The TRIAD frontend now accepts explicit `tf<P,E>` types, exact decimal/scientific literals, arithmetic, Boolean comparisons, lexical `@rounding` scopes, explicit conversions, special values and classification; see [source floats](source-floats.md). TIR now supports `tf<P,E>`, rational/special constants, arithmetic, conversions, and NaN-aware predicates with explicit validation and rounding policies; see [TIR floats](tir-floats.md). The reference format must not be assumed to match Workbench's native floating-point format without a separate compatibility analysis.

## Characters and strings

`char` and immutable `string` are now supported with single- and double-quoted
Unicode literals, escapes, functions, returns, control-flow values, and typed
arrays. A char is exactly one Unicode scalar; strings preserve scalar sequences
and embedded zero characters without normalization. Existing print supports both.
See [text types and literal rules](text.md). [Interpolation and string operations](string-operations.md) now include `+`, `+=`,
comparisons, Unicode-scalar count/indexing, and iteration. C4J-D3A adds
[scalar copy operators and methods](string-operations.md#explicit-scalar-copies-c4j-d3a)
without changing the existing array assignment contract. Explicit text conversions
and advanced string APIs remain future work.

## Verification

Historical snapshot: the December 7, 2026 run passed 799 TIR tests and 52
floating-point tests, with one TIR test skipped. A recorded full Release run,
on the December 10 working tree with `TRIAD_R2R_SIMULATOR` configured, passed
807 TIR tests and 52 floating-point tests with no failures or skips; the Release
solution build had zero warnings or errors. See the [current target matrix](targets.md#current-capability-matrix)
for the audited checkout and backend-specific evidence. These runs validate the
implemented subset, not full v0.3 conformance.

The source-language sum and diamond examples return 55 and −1 respectively. Earlier recorded runs emitted both through R2R and matched them on its RV32I and older REBEL-6 simulators. Their directly emitted native programs assemble with pinned Workbench; execution on the matching newer simulator remains unverified. Local artifacts are in `TestResults/triad`.

The offline `tools/backend/check_frontend.py` check runs 14 source programs through the already-built reference CLI, both R2R simulators, and Workbench assembly/encoding round trips. Run it after the documented backend tools are built; it does not fetch or restore anything. Results are saved in `TestResults/frontend-control/report.json`, with a retained copy at `tools/backend/frontend-control-report.json`; native execution remains untested.

## Algebra scopes and functions

The selected spelling is `@algebra(Name)`, including lexical blocks, function annotations, and a semicolon-terminated file default for subsequent functions. User-defined operators, single inheritance, override validation, and defining-context function calls are implemented within the bounded subset documented in [algebras.md](algebras.md). The working draft is preserved as historical input; its `@Name` shorthand is superseded by this explicit user decision. `@rounding` and file-level `@target` are also implemented; other attributes remain proposals.


## Arrays, iteration, and print

Matching arrays concatenate with `a + b`. A named mutable array accepts
`a += b` as a bulk append. Strings and arrays support `.slice(start, count)`
and the ranges `[i...j]`, `[i..<j]`, `[i...]`, `[...j]` and `[..<j]`.
Closed ranges include the upper endpoint. Half-open ranges exclude it.
See [array operations and bounds](arrays.md).

For local declarations with literal initializers, `T[]` also spells
`[T]`. The suffixes `T[n]`, `T[n!]` and `T[n=]` select initial capacity,
fixed capacity and fixed length respectively. Evaluate the integer n
once before initializing elements. See [array rules](array-cap1.md).

`[T]` declares a homogeneous array of any supported scalar type. Literals,
zero-based indexing and assignment, `.count: ti<40>`, `push(element)`,
`push(array)`, scalar `.pop`, and suffix `.pop(n)` are implemented. Assignments,
arguments, and array-valued function returns copy storage; `let` prevents content
mutation. Explicit primitive-array copies use `:=`, `::=`, `.copy()` or `.deepCopy()`; both copy modes produce independent storage. For `[string]`, `:=` and `.copy()` share immutable children in a new array. The deep forms `::=` and `.deepCopy()` also clone each distinct nonempty child once. See [array copies](arrays.md#managed-string-array-copies-d7d-b2). The experimental [identity source profile](ternary-vm-v5-string-array-identity-compiler.md) is an opt-in exception for named supported primitive/string-array bindings; CX6E1–E2 include complex arrays on host targets and explicitly identity-enabled expanded-v6. `for item in array` visits an immutable snapshot in order. `print(value);`
writes scalars or bracketed array contents (struct formatting is documented separately). `main` returns a supported non-aggregate value or void.
The CLI prints a value result after explicit output; void completion has no final result line. See [arrays and output](arrays.md)
for the full contract, argument evaluation, budget costs, and native support.

## Nominal types, constants and aggregate lowering

This overview is supplemented by the following implemented source contracts; it is not a complete grammar:

- [Exported typed constants](exported-typed-constants.md), including `float` as the `tf<18,9>` alias.
- [Nominal enums](TRIAD-v0.6.1-NOMINAL-ENUMS.md), [explicit conversions](TRIAD-v0.6.2-EXPLICIT-ENUM-CONVERSIONS.md) and [runtime-checked membership](TRIAD-v0.6.3-RUNTIME-ENUM-CHECKS.md). Earlier v0.6 milestones are historical. Enum identity is checked in the frontend; TIR carries the integer representation and explicit membership checks rather than nominal types.
- [Value structs](value-structs.md), including nominal identity, field visibility, value copying, initialization, methods and documented protocol restrictions. Structs flatten to existing TIR values; this is not a separate hardware aggregate layout.
- [Void functions](void-functions.md): bare return and silent void completion are distinct from scalar result printing.

## Execution paths

Source acceptance and target acceptance are distinct. The [TIR contract](tir-spec.md) defines the validated IR boundary; the [target matrix](targets.md) defines the supported lowering subsets. The hybrid ALU runner executes validated TIR with selected operations routed through digit-level algorithms. The separate [TernaryVM compiler](ternary-vm-contract.md) emits 27-trit encoded images and implements a bounded subset including F27 (`tf<21,6>`), text and supported buffers. It is not a general implementation of all frontend widths, formats, aggregates or target annotations. Managed references and packed metadata are VM implementation details, not source-level pointer types. See [research results](research-results.md) for measured evidence, distinct from source conformance.
