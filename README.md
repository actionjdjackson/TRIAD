# TRIAD

**A ternary-first programming language, virtual processor, and hardware–software co-design research platform.**

TRIAD explores computation in which balanced ternary is a foundational architectural principle rather than simply a numerical representation layered over conventional binary computing.

The project brings together a statically typed programming language, a validated SSA intermediate representation, multiple compiler backends, digit-level ternary arithmetic simulation, and a 27-trit virtual processor architecture.

Its research architecture includes ternary integer and floating-point arithmetic, trit-level field routing, ternary word-addressable memory, UTF-9T text encoding, compact reference representations, managed memory, and packed ternary allocation metadata.

Through reproducible experiments and detailed architectural instrumentation, TRIAD investigates the relationship between programming language design, compiler optimization, instruction-set architecture, memory management, and potential future native ternary hardware.

The long-term objective is to develop and evaluate a cohesive computing ecosystem capable of executing on physical three-state logic hardware, while maintaining compatibility with conventional computing platforms and exploring heterogeneous multi-radix architectures.

TRIAD currently implements these architectural models in software. Physical ternary processor implementation remains a research objective.

Start with the [project vision](VISION.md), [shared roadmap](docs/roadmap.md), and [contribution guide](CONTRIBUTING.md). Codex, Astra, and Copilot share the instructions in [AGENTS.md](AGENTS.md). Early prototype milestones and their limitations are labeled as historical; current target limits are documented in [target contracts](docs/targets.md).

TRIAD is a statically typed balanced-ternary language. Source is bound and lowered
to validated typed SSA TIR, which can run in the reference interpreter or be
lowered to a target-specific backend. Target support is not universal; see the
[architecture overview](docs/architecture.md) and [feature-by-target matrix](docs/targets.md#current-capability-matrix).

## Historical TIR prototype background

The original .NET 10 reference interpreter was based on a single-file C# prototype
and separated the IR, validator, interpreter, examples, and tests. Its early
milestones retained `const`, `tadd.checked`, `tcmp3`, `switch3`, and `ret`, then
added branches, block parameters, checked arithmetic, conversions, and a textual
parser. The prototype roadmap and limitations below are historical, not current
product scope.

## Build and run

Requires a .NET 10 SDK. From this directory:

```sh
dotnet build TRIAD.slnx -c Release
dotnet test TRIAD.slnx -c Release --logger "trx;LogFileName=triad-tests.trx" --logger "html;LogFileName=triad-tests.html"
dotnet run --project src/TIR.Interpreter -c Release
```

The core, parser, and demo have no external package dependencies. The test project uses MSTest 4.0.2 and Microsoft.NET.Test.Sdk 18.0.1; restore requires NuGet access or cached packages.

Expected demo output:

```text
a=2, result=-1
a=5, result=0
a=9, result=1
sum(1..10)=55
factorial(10)=3628800
```

You can now run `.tir` files directly:

```sh
dotnet run --project src/TIR.Interpreter -c Release -- examples/factorial.tir
dotnet run --project src/TIR.Interpreter -c Release -- examples/sum.tir --check
```

See [TIR-SYNTAX.md](TIR-SYNTAX.md) for the grammar, examples, diagnostics, CLI options, and exit codes. HTML test reports are written to `tests/TIR.Tests/TestResults/triad-tests.html`.

## Source map

- `src/TIR.Core/Ir.cs`: typed IR records, numeric values, exceptions, validated-program handle.
- `src/TIR.Core/Validator.cs`: structural/type/CFG/SSA validation and defensive snapshot.
- `src/TIR.Core/Interpreter.cs`: execution of validated programs, checked addition, execution budget.
- `src/TIR.Core/Examples.cs`: three-way diamond merge, summation loop, and factorial loop.
- `src/TIR.Text/TirParser.cs`: lexer, parser, and source-located syntax errors.
- `src/TIR.Interpreter/Program.cs`: file runner, validation-only mode, and console demonstration.
- `examples/*.tir`: runnable text programs.
- `tests/TIR.Tests/`: MSTest validation and runtime unit tests.

## Type and operation semantics

| Construct | Signature / behavior |
| --- | --- |
| `trit` | Numerical digit in {-1, 0, +1}; distinct from `ti<1>`. Not a logical type. |
| `ti<N>` | Balanced-ternary integer with 1 ≤ N ≤ 256; range −(3^N−1)/2 through +(3^N−1)/2. |
| `const` | One typed, in-range `BigInteger` value. Raw constructors are rechecked by validation. |
| `tadd.checked` | Two operands of exactly the declared `ti<N>` result type. Exact addition, then range check. Overflow throws `OverflowException`; no wrapping, saturation, or implicit widening. |
| `tsub.checked` / `SubOp` | Matching `ti<N>` operands and result; exact subtraction followed by a range check. |
| `tmul.checked` / `MulOp` | Matching `ti<N>` operands and result; exact multiplication followed by a range check. |
| `tneg.checked` / `NegOp` | Operand and result have the same `ti<N>` type. Exact negation. The symmetric range means negating the minimum is representable. |
| `tdiv.checked` / `DivOp` | Matching `ti<N>` operands and result. Integer quotient truncates toward zero. Zero divisor throws `DivideByZeroException`. Minimum divided by −1 is representable. |
| `trem` / `RemOp` | Matching `ti<N>` operands and result. Remainder satisfies `a = (a / b) * b + r`, has the dividend's sign unless zero, and has magnitude less than the divisor. Zero divisor throws `DivideByZeroException`. This is remainder, not nonnegative modulo. |
| `tconvert.checked` / `ConvertOp` | Explicit value-preserving conversion among `ti<N>` widths and numerical `trit`, including identity conversions. Checks destination bounds; no rounding or wrapping. |
| `tcmp.band` / `CmpBandOp` | Three matching `ti<N>` operands: left, right, tolerance. Produces numerical `trit`; inclusive band and exact difference. Negative tolerance throws `InvalidToleranceException` when executed. |
| `tselect3` / `Select3Op` | Numerical `trit` condition; select the negative/zero/positive alternative. All alternatives exactly match the declared result type (`trit`, `ti<N>`, or `buf<T>`). Values are already computed; no lazy evaluation. |
| `tcmp3` | Two matching `ti<N>` operands; produces numerical `trit` −1, 0, or +1 for less, equal, greater. |
| `br` | One target block and positional SSA arguments. |
| `switch3` | Numerical `trit` condition and three target/argument pairs. All three edges are validated. |
| `ret` | One SSA operand of exactly the declared program return type. |

All numbers use `System.Numerics.BigInteger`. C# checked arithmetic is enabled project-wide; explicit ternary range checks define numerical overflow. Type equality includes kind and width, so neither `trit` ↔ `ti<1>` nor width changes are implicit conversions. `ConvertOp` is required for either. Arithmetic and comparison require `ti<N>`; convert a numerical `trit` explicitly before using it in arithmetic. Logical `tlogic` remains a separate future type and is rejected, including by conversions.

For example, after defining `%a` and `%b` as `ti<12>` values:

```csharp
new SubOp("%difference", TirType.Ti(12), "%a", "%b");
new MulOp("%product", TirType.Ti(12), "%a", "%b");
new NegOp("%negative", TirType.Ti(12), "%a");
new DivOp("%quotient", TirType.Ti(12), "%a", "%b");
new RemOp("%remainder", TirType.Ti(12), "%a", "%b");
new ConvertOp("%wide", TirType.Ti(64), "%a");
new ConvertOp("%digit", TirType.Trit, "%a"); // traps unless a is -1, 0, or +1
```

Instruction names in this table are accepted by the textual parser. Overflow, narrowing failures, and zero divisors are runtime traps on executed paths, not static type errors. All paths still receive full static type/SSA validation before execution.

## Static validation

`TirValidator.Validate(program)` returns an opaque `ValidatedProgram` or throws `TirValidationException`, with a diagnostic `Code` and context-bearing message. Validation fails on the first detected error. `TirInterpreter.Run(TirProgram)` always validates before executing any instruction. `Run(ValidatedProgram)` permits repeated execution without revalidation.

Validation checks:

1. Non-null program/blocks/lists/nodes, recognized instruction and terminator kinds, valid type widths/kinds, and in-range constants. Names must be nonempty and contain no whitespace; `%` is conventional, not required. Names and labels are case-sensitive, ordinal strings in separate namespaces.
2. A present, parameterless entry block with no incoming edges. All blocks must be reachable from entry. Each block has exactly one terminator, represented separately from its instruction list. Invalid or missing terminators are rejected.
3. One global static definition for each SSA name, including block parameters. The prototype’s repeated `%result` names in separate arms must therefore be renamed and passed into a merge parameter.
4. Existing CFG targets; exact argument counts and types for every branch edge, including untaken switch arms and backedges.
5. Known operand names; definition before use inside a block; dominance across blocks. Parameters are available from the start of their block. Branch arguments are uses at the predecessor’s terminator, not uses inside the destination. Dominators are computed by fixed point over all reachable edges, including cycles.
6. Exact instruction signatures, `trit` switch conditions, and return types at every return.

The validator does not constant-fold branch conditions: both possible and statically untaken paths must be valid. It does not prove termination or require a reachable return, so a well-typed infinite loop is valid IR and traps at the runtime budget.

Input records deliberately permit malformed IR to be constructed for validation and future parsers. `TirValue.Create` is a convenient checked constructor, but validation also checks raw `TirValue` records. The validator snapshots all caller-owned collections. Mutations after validation cannot change the validated program. Callers must not mutate input collections concurrently with validation; arbitrary hostile implementations of .NET collection interfaces are outside this trust model.

## Block parameters and loops

`TirBlock` has parameters, instructions, and a terminator. Each `BranchTarget` has a block label and positional SSA argument names. For example:

```csharp
var ti = TirType.Ti(12);
var merge = new TirBlock(
    [new BlockParameter("%merged", ti)],
    [],
    new Return("%merged"));
var edge = new Branch(new BranchTarget("merge", "%armResult"));
```

See `Examples.Diamond` for a complete buildable merge program and `Examples.Sum` for a loop with an index and accumulator.

SSA means one *static definition site*, not one execution. Every block visit rebinds its parameters and recomputes its instructions. The runtime captures all outgoing arguments before rebinding any incoming parameters, so self-loop swaps such as `loop(%y, %x)` behave as simultaneous assignment. It discards the revisited block’s old instruction values. Other registers retain their latest dynamic values; dominance and use-order validation ensure only the correct dominating definitions can be observed. Loop-carried values must cross edges explicitly through parameters when needed.

Each run uses fresh execution state. A validated program can be reused, including after an overflow or budget trap. Stored register state is bounded by the number of static SSA names. Buffer allocations are retained until the run ends and are independently bounded by memory budgets.

## Execution bounds and errors

`maxInstructions` is a positive `long`, defaulting to 100,000. Every instruction and every terminator consumes one unit. Parameter binding consumes no additional units. A return can finish using the last unit; attempting the next operation throws `ExecutionLimitExceededException`. Empty-block loops therefore cannot evade the limit. A remaining-budget counter avoids counter overflow even for `long.MaxValue`.

Validation errors are `TirValidationException`; arithmetic or conversion overflow is `OverflowException`; division/remainder by zero is `DivideByZeroException`; nonpositive budgets are `ArgumentOutOfRangeException`. The execution limit bounds dynamic operations, not validation time, wall-clock duration, input graph size, or total allocation. The simple set-based dominator solver favors clarity over large-graph performance.

## Historical TIR prototype verification

Built and executed with SDK 10.0.404 / runtime 10.0.15 on macOS arm64:

- Release solution build: zero warnings and errors.
- MSTest: 222 passing cases, zero failed or skipped.
- Demo output matched all five lines above.
- Coverage includes three merge outcomes, several loop lengths, self-loop parameter swapping, missing names, duplicate definitions (including parameters), use-before-definition, merge and backedge dominance violations, branch types/counts/targets, malformed nodes/types/constants, entry rules, exact budget boundaries, empty infinite loops, defensive copies, reusable validated programs, and overflow at both bounds up to 256 trits.
- Two-trit checked addition is exhaustively compared with integer arithmetic for all 81 operand pairs; loop sums are checked against an independent closed-form formula.

In the restricted build environment, validation used a writable temporary `DOTNET_CLI_HOME`, the existing NuGet cache, `-m:1 -p:UseSharedCompilation=false`, and cached restore with NuGet audit disabled. The test runner required permission for its local communication port. Normal desktop execution uses the commands above.

Step 2 tests additionally enumerate all 729 pairs of three-trit operands for each new binary operation, check quotient/remainder identities, test bounds through 256 trits, exercise all supported conversion directions, reject invalid signatures and SSA uses, check execution budgets, and compare factorial loops with an independent reference.

Step 3 adds parser tests covering every operation, examples, self-loop argument binding, signed/large constants, comments and line endings, exact diagnostic locations, malformed syntax, and validation/runtime failures after parsing.

## Historical prototype roadmap (superseded)

Use the [shared roadmap](docs/roadmap.md) for current work and the
[target matrix](docs/targets.md#current-capability-matrix) for current support.

1. **Static validator and block parameters — complete.** Typed SSA, CFG validation, merges, loops, and bounded execution.
2. **More ternary operations — complete.** Checked subtraction, multiplication, negation, division, remainder, and explicit numeric conversions; numerical `trit` stays separate from future logical `tlogic`.
3. **Textual TIR parser — complete.** `.tir` files, line/column syntax diagnostics, CLI execution and validation-only mode, and shared SSA/type validation. Precise source spans for semantic/runtime errors remain a future improvement.
4. **Automated correctness tests — initial milestone complete.** Deterministic property tests across all 256 widths, mathematical and digit-wise references, generated loops, and an optional `stdTernary.IntT` comparison (8 passing cases). See [CORRECTNESS.md](CORRECTNESS.md) for scope, pinned baseline provenance, and commands.
5. **REBEL-6 backend experiments — pending.** Translate a restricted subset to direct REBEL-6 assembly or R6CC-supported C/C++; compare results and execution measurements with the interpreter and conventional RISC-V where available.

## Historical prototype limitations (superseded)

One program/function, no external function arguments or calls, program I/O, logical `tlogic`, binary/floating-point conversions, optimizer, or native backend. Only entry must be parameterless; all other blocks may have typed parameters. Unreachable blocks are rejected rather than assigned special dominance semantics. This is a small mathematical reference implementation, not a performance benchmark or a proof of equivalence. The bounded `stdTernary.IntT` comparisons are described in [CORRECTNESS.md](CORRECTNESS.md); no REBEL-6 comparison has been implemented.

## Reaction-direction example

Run `dotnet run --project src/TIR.Interpreter -c Release -- examples/reaction-direction.tir`.
The default inputs (forward 103, reverse 100, tolerance 2) produce `1 : trit`.

This expresses the decision rule from `stdTernary.TernaryAlgorithms.ClassifyReactionDirection`
with the general-purpose instruction:

```text
%direction: trit = tcmp.band %forward, %reverse, %tolerance
```

For mathematical `d = left - right` and nonnegative `e = tolerance`:

- Return -1 when `d < -e`.
- Return 0 when `-e <= d <= e` (both endpoints included).
- Return +1 when `d > e`.

All three operands must have exactly the same `ti<N>` type. The result is numerical
`trit`, never logical `tlogic`. Negative tolerance is a runtime `InvalidToleranceException`,
including when it is a constant: validation checks types and SSA, not value-dependent
preconditions. Untaken operations do not trap. With zero tolerance this agrees with `tcmp3`.
The instruction consumes one execution-budget unit.

The internal difference is exact `BigInteger` arithmetic, not a stored `ti<N>` result,
so comparing opposite extremes cannot overflow. A future lowering must use sufficiently
wide intermediates or an overflow-safe algorithm; lowering to same-width checked
subtraction would change semantics. At width 256 an exact widened subtraction needs
257 trits, outside the current public type limit, so that lowering cannot be expressed
as ordinary current TIR operations at every width.

The original two-comparison implementation is preserved in
`examples/reaction-direction-expanded.tir`, with explicit widening from 12 to 13 trits.
It is an equivalence reference for nonnegative tolerance; unlike the new instruction,
it assumes that precondition instead of trapping on negative values.

Inputs are integer ticks in one shared scale (for example, 1 tick = 1/729 units).
This is an exact scaled-integer variant, not a bit-for-bit port of `FloatT` or its default
1e-9 tolerance. The zero result means “inside the configured no-change band” under this
model; it does not itself establish chemical equilibrium. It lowers to software comparisons and branches in both experimental assembly
backends; it is not a new hardware opcode.

Tests enumerate all 10,206 combinations of three-trit operands and nonnegative
three-trit tolerances, compare compact/expanded examples on 726 input combinations,
check extremes at every width through 256, and cover negative tolerances, signatures,
SSA names, parsing, branching, and instruction budgets.

### TRIAD source version

[examples/triad/reaction-direction.triad](examples/triad/reaction-direction.triad)
implements the same inclusive band using `BandedComparison(forward, reverse, tolerance)`,
which lowers directly to TIR `tcmp.band`:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/reaction-direction.triad
```

The example returns `1 : trit`. Change the forward rate to `102` or `98` for
`0 : trit`, or to `97` for `-1 : trit` (reverse rate `100`, tolerance `2`).
`@algebra(std)` fixes the function's arithmetic regardless of its caller's algebra.

`BandedComparison(left, right, tolerance)` accepts three matching `ti<N>` operands
and returns numerical `trit`. Integer literals infer their width from typed arguments;
with only literals the default is `ti<12>`. The result context does not select operand
width. The intrinsic is independent of algebra scopes and its function name is reserved.
Arguments evaluate once, left to right. The internal difference is exact, including
opposite signed extremes; negative tolerance raises `InvalidToleranceException` when
executed. Untaken branches do not execute it. No new TIR opcode is required.

Zero denotes the configured no-change band, not proof of chemical equilibrium.
This example uses scaled integers; it does not calculate rates or reproduce
floating-point `FloatT` rounding. Source tests cover 726 rate/tolerance combinations,
both inclusive endpoints, and maximum-width nonnegative rates.

## Three-way selection example

Run `dotnet run --project src/TIR.Interpreter -c Release -- examples/select3.tir`.
It prints `-20 : ti<12>` by selecting one of three already-defined values with
`tselect3`. See [TIR-SYNTAX.md](TIR-SYNTAX.md#three-way-value-selection) for syntax,
typing, execution order, and the distinction from conditional execution via `switch3`.
The selection tests cover every type width, all three outcomes, equivalence to a
branch/merge, invalid operands and syntax, dominance, repeated loop visits, exact
execution budgets, and traps in an unselected value's producer.

## Typed memory and search-tree lookup

The minimal typed memory model is implemented: `buf<trit>` / `buf<ti<N>>`,
`mem.alloc`, `mem.len`, `mem.load`, and destination-free `mem.store`.
Buffers are zero-initialized, bounds-checked, and shared by handle through block
parameters and selections. Each run enforces configurable cell and allocation limits.

See [MEMORY.md](MEMORY.md) for the complete contracts, budgets, traps, and C# API changes.
Run `examples/memory.tir` for a store/load demo (42), or `examples/tree-lookup.tir`
for a prebuilt ternary search-tree lookup (22 for `car`).

## Algorithm workloads and digit operations

[ALGORITHMS.md](ALGORITHMS.md) documents the new ordinary-TIR workloads:
three-way partition, iterative quicksort, and fixed-pool tree insertion/update/lookup.
It also specifies `tcmp.range`, `tabs`, `tmin`, `tmax` and the seven `trit.*`
digitwise operations, including complete truth tables and their differences from
checked integer arithmetic. Runnable examples are in `examples/partition.tir`,
`quicksort.tir`, `tree-insert.tir`, `range-order.tir`, and `tritwise.tir`.

The optional stdTernary suite now has 13 passing cases, including sorting, tree,
and digit-operation comparisons. Core runtime behavior remains independent of stdTernary.

## Digit movement and implication

`[tshl.checked, tshr, trol, tror]` provide checked left shifting, digit-discarding right
shifting, and width-bounded rotations. `trit.extract` and `trit.insert` use zero-based
least-significant-digit indexing. `trit.imp` uses stdTernary's `max(-a,b)` digit table.
See [DIGIT-OPERATIONS.md](DIGIT-OPERATIONS.md) for full semantics, error rules, and
verification, and run `examples/digit-motion.tir` for a complete example.

## Historical Step 5: compiled backend baseline

A restricted TIR backend emitted RV32I input for the pinned thesis R2R
toolchain, which assembles and simulates both RV32I and mixed binary/ternary
REBEL-6. That early baseline supported scalar operations, joins, and loops.
Current support, including buffers and source arrays, is in the
[target matrix](docs/targets.md#current-capability-matrix).

See [BACKEND.md](BACKEND.md) for the supported subset, reproduction commands, measurements, and distinction from a future direct native ternary backend. Run `python3 tools/backend/run_experiment.py` after building and installing the pinned optional simulator checkout as documented there.

## Direct native REBEL-6 assembly

Use `tools/BackendExperiment --native` to emit the supported scalar subset directly as native `.T` instructions. The pinned Workbench assembler checks all 98 corpus programs, including encoding round trips. **Native runtime execution remains unverified** pending access to the matching simulator. See [NATIVE-BACKEND.md](NATIVE-BACKEND.md) for commands, output conventions, and limitations.

## Value structs

TRIAD supports nominal value structs with named construction, field access, nested structs, function arguments/returns, mutable fields, ordinary or explicitly mutating methods, static factories, and read-only computed properties. Struct values flatten to existing TIR values, including through merges and loops. See [value structs](docs/value-structs.md) for semantics and current limits, and run `examples/triad/value-structs.triad` for a reaction-direction example.

## TRIAD source-language frontend

Boolean `&&` and `||` short-circuit from left to right and accept only `bool` operands. `&&` binds more tightly than `||`; both bind less tightly than comparisons. Both operands are statically checked, even when one is skipped at runtime. Skipped operands do not call functions, mutate arrays, print, or trap. Trit algebra operators remain separate; no implicit bool/trit conversion is introduced.

Module constants use explicit types and are private unless exported:

```triad
// Math.triad
@rounding(evenRank);
public const PI: tf<18,9> = 3.14159265358979323846264338327950288419716939937510
public const TAU: tf<18,9> = 2.0 * PI
```

With `import Math`, callers can use `Math.PI`. Constants retain the declaration's format and rounding; a different float format requires an explicit conversion such as `tf<12,4>(Math.PI)`. Current constant initializers support numeric literals, same-typed constant references, unary signs, and `+`, `-`, `*`, `/`, with each intermediate result checked or rounded. Function calls, cycles, division by zero, and nonfinite constants are rejected. See `examples/typed-constants/Main.triad` for a complete example.

### CLI float display

`run` displays a float return value as a decimal by default:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/typed-constants/Main.triad
# 34.13420827 : tf<18,9>
dotnet run --project src/TRIAD.Cli -c Release -- run examples/typed-constants/Main.triad --float-format fraction
# 163262860/4782969 : tf<18,9>
```

`--float-format decimal` explicitly selects the default. This run-only option controls the final CLI result, including `run --tir`; it does not change program `print`, interpolation, generated code, or arithmetic. Decimals are rounded for display using exact integer arithmetic and decimal ties-to-even, with one guard digit beyond the decimal digit count of `3^P`. Trailing zeros are omitted. Scientific notation is used for decimal exponents below -4 or at least the significant-digit count. Special values remain `nan`, `+inf`, and `-inf`. Use fraction mode when the exact rational value is needed.

Program `print`, interpolation, and float array output also default to decimals, independently of the CLI option. Source code can select exact output explicitly:

```triad
let third: tf<18,9> = 1.0 / 3.0
print(third)                       // 0.3333333333
print("third={third}")             // third=0.3333333333
print(third.toString(.exact))      // 1/3
print("exact={third.toString(.exact)}")
```

`value.toString()` and `value.toString(.decimal)` select ordinary decimal formatting; `.exact` preserves exact float fractions. The methods work on scalar values and arrays (formatting each float element), and leave integers, booleans, and text unchanged. Receivers are evaluated once. TIR uses `text.format` for ordinary formatting and `text.format.exact` for exact formatting; both return `string`. The interpreter and the compiled floating-point runtime share this implementation.

TRIAD now compiles a small source language into validated TIR: explicit integer/trit types, mutable and immutable locals, checked arithmetic, comparisons, if/else, while loops, and returns.

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/sum.triad
# 55 : ti<12>
```

The CLI also provides `check`, `emit-tir`, `emit-r2r`, and `emit-native`. See [the implemented language subset](docs/language-spec.md) for syntax, commands, SSA lowering, limitations, and character/string design intent.

The `TRIAD.Float` reference library, typed TIR operations, and initial source float syntax are implemented; see [source floats](docs/source-floats.md). Native assembly validation is not native execution validation.

The supplied [TRIAD v0.3 working draft](docs/triad-v0.3-working-draft.txt) is now preserved separately from the implementation guide. The [conformance audit](docs/v0.3-conformance.md) records missing source features, semantic differences, and the implementation sequence; the current frontend is not yet v0.3-conformant.

### Typed Boolean and three-way source control flow

The frontend now supports distinct `bool`/`trit` values, `<=>`, bool-valued comparisons, ordinary bool/trit conditions, polarity arms with fallthrough/fallback, unary inversion, and lazy three-way `:` expressions. Run `examples/triad/polarity.triad`, `boolean.triad`, or `lazy-selection.triad` with the TRIAD CLI. Boolean results print as `true : bool` or `false : bool`. Algebra scopes and statement updates are now implemented; local inference remains pending. The updated [conformance checklist](docs/v0.3-conformance.md) records the exact boundary.

### Algebra attributes and updates

Use `@algebra(std)` or `@algebra(Consensus)` for lexical operator selection. Custom algebra declarations support single inheritance and validated overrides; functions retain their defining algebra. Statement `i++`/`i--` and compound assignment are implemented. Run `examples/triad/algebra.triad` and `examples/triad/updates.triad`; see [attribute design, semantics, and limits](docs/algebras.md). Other attributes, apart from the compilation targets below, remain proposals.

## Source compilation targets

Use `@target(REBEL6);`, `@target(RV32I);`, or `@target(MacOS_ARM64);` before declarations and `triad emit-asm`
to select an existing assembly backend. Portable files can instead use `--target`.
See [target selection and limits](docs/targets.md), including conflict checks and
the distinction between interpreter execution and native assembly emission.

## Native Apple Silicon executable

```sh
dotnet run --project src/TRIAD.Cli -c Release -- build examples/triad/target-macos-arm64.triad -o ./reaction-direction
./reaction-direction
```

Prints `1 : trit` from a native ARM64 Mach-O executable. Requires macOS and Apple
Clang (Xcode or Command Line Tools); the resulting program needs no .NET runtime.
The compiler uses validated TIR, a C11 intermediate, and LLVM code generation.
`emit-c`, `emit-llvm`, and `emit-asm` expose the intermediate artifacts. See
[ARM64 usage, semantics, and limits](docs/targets.md#apple-silicon).

### Native typed buffers

The ARM64 backend now compiles TIR allocations, loads, stores, and lengths with
checked indices, cumulative memory budgets, and cleanup at run end. For example:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- build examples/tree-lookup.tir --tir --target MacOS_ARM64 -o ./tree-lookup
./tree-lookup
```

Returns `22 : ti<12>`. Source arrays and initial text types are now supported;
[typed-memory semantics and budget options](docs/targets.md#native-typed-memory)
are available at the TIR level now.

### Floating-point arithmetic reference

`TRIAD.Float.FloatArithmetic` now implements exact-then-rounded addition,
subtraction, multiplication, and division, including NaN, infinities, canonical
zero, and both existing tie policies. See [semantics and C# usage](docs/floating-point.md).
Typed TIR integration, source float syntax, and Apple Silicon NativeAOT execution are implemented.

### Typed float TIR

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/float-thirds.tir --tir
```

Prints `1 : tf<18,9>` using exact radix-three thirds. TIR supports typed float
constants, arithmetic, explicit conversions, classification, and NaN-aware Boolean
predicates. See [instructions and semantics](docs/tir-floats.md). Apple Silicon builds
use exact software ternary arithmetic through NativeAOT; REBEL6/RV32I still reject floats.

### Source float syntax

```triad
@rounding(evenRank)
func main() -> tf<18,9> {
    let third: tf<18,9> = 1.0 / 3.0;
    return third + third + third;
}
```

Run `dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/float-thirds.triad`.
See [source floats](docs/source-floats.md) for exact literals, lexical rounding,
comparisons, and current limits.


### Float conversions and native builds

```triad
let wide: tf<18,9> = 5.0;
let narrow: tf<2,2> = tf<2,2>(wide);
let integer: ti<12> = TruncateToInt<ti<12>>(narrow);
let missing: bool = IsNaN(tf<18,9>.nan);
```

```sh
dotnet run --project src/TRIAD.Cli -c Release -- build examples/triad/float-thirds.triad --target MacOS_ARM64 -o ./float-thirds
./float-thirds
```

Builds a standalone ARM64 executable with exact ternary float semantics. See
[native float requirements and limits](docs/targets.md#native-ternary-floats).


### Typed float buffers

TIR now supports `buf<tf<P,E>>` with canonical zero initialization, exact typed
loads/stores, aliasing, and checked bounds. Interpreter and Apple Silicon NativeAOT
execution use the same semantics. Run:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/float-buffer-thirds.tir --tir
```

Output: `1 : tf<18,9>`. See [float buffer semantics](MEMORY.md#float-buffers).
Source arrays now expose these buffers; see [arrays and output](docs/arrays.md).


### Source arrays, push/pop, and iteration

```triad
var items: [ti<12>] = [1, 2, 3];
items.push([4, 5]);
let removed: [ti<12>] = items.pop(2); // [4, 5]
let last: ti<12> = items.pop;        // 3
for item in items { print(item); }
```

Run `dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/arrays.triad`.
Array assignment copies values; `let` protects contents; iteration uses a snapshot.
The interpreter, Apple Silicon NativeAOT, and the bounded RV32I compatibility
path support the documented array subsets. Direct native REBEL6 and the MacOS
C11 source-array path reject them. See [the array guide](docs/arrays.md) and
[target matrix](docs/targets.md#current-capability-matrix).


### Characters and strings

```triad
let symbol: char = '\u{1F600}';
let greeting: string = "Hello, 世界!";
print(greeting);
print(symbol);
```

Run `dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/text.triad`.
Text is Unicode-validated and immutable; native Apple Silicon builds preserve the
same values and output. See [text types and escapes](docs/text.md) for the supported
subset and remaining string operations.


### Interpolation and string operations

```triad
let name: string = "Jacob";
var myString: string = "Hello, {name}, how are you?" + " " + "No, really, {name}, how are you?";
```

Run `dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/interpolation.triad`.
Strings also support `+=`, comparisons, Unicode-scalar `.count`, indexing, and
character iteration. Use `{{`/`}}` for literal braces. See
[interpolation and string semantics](docs/string-operations.md).

## Optional semicolons, counted loops, and modules

TRIAD now accepts newline-terminated statements and counted `for (var i: ti<12> = 0; i < 10; i++)` loops. Import sibling files explicitly with `import Chemistry`, call `Chemistry.ReactionDirection(...)`, and export functions with `public func`; plain `func` stays private to its file. See [the rules and limitations](docs/modules-and-statements.md).

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/counted-for.triad
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/modules/reactions.triad
```

## Void functions

`func main() -> void` needs no result value. Void helpers can fall through or use bare `return`, and local/imported functions can be called as standalone statements. See [void functions](docs/void-functions.md) and run `examples/triad/modules/show-direction.triad` for an exported chemistry helper with no trailing result line.

## Loop control

`break` and `continue` work in while, counted for, and array/string for-in loops. Counted-loop continue executes the update; break skips it. See [semantics and examples](docs/loop-control.md) and `examples/triad/loop-control.triad`.

## RV32I-to-REBEL6 compatibility backend

Target compilation and compatibility testing now share one RV32I emitter. See [capabilities, wrappers, and register allocation](docs/rv32-consolidation.md).

Generate a self-checking RV32I program for Soppe's RV32I-to-REBEL6 translator:

```sh
dotnet run --project tools/Rebel6Compat -- examples/triad/rebel6-add.triad /tmp/triad_v07_add.s
```

This tool supports ti<1..19>, bool/trit, checked arithmetic, comparisons, branches, bounded loops, and block-parameter merges. Registers are reused across non-overlapping SSA lifetimes, including loops; see [register allocation and limits](docs/rebel6-register-reuse.md). An optional final max-steps argument sets the shared interpreter/simulator execution budget. See [Phase 3 scope and simulator commands](docs/rebel6-compat-phase3.md) and the [Phase 1 baseline](docs/TRIAD-v0.7.0-RV32I-COMPAT.md).


## ALU-backed ternary VM

Compile an unannotated scalar TRIAD program to the 27-trit educational VM:

```sh
dotnet run --project tools/TernaryVm -c Release -- compile examples/ternary-vm/sum-countdown.triad -o /tmp/sum.tvm --tir-max-steps 1000
dotnet run --project tools/TernaryVm -c Release -- run /tmp/sum.tvm --max-steps 10000
```

This returns 6. The VM executes encoded instructions through the digit-level
ternary ALU; it is separate from the hybrid TIR runner and native REBEL6.
The initial compiler supports basic scalar arithmetic/control flow with
conservative stack spilling, `tf<21,6>` float lowering, and checked basic buffers.
Integer, trit, bool, F27 and typed buffer print use monitor output services.
Buffer copy supports basic source array declarations; concat/slice, text, other source I/O, and extended
trit operations are rejected. See the [VM contract](docs/ternary-vm-contract.md)
for the exact operation list, 4,096-word code/stack limit, CLI, and independent
TIR/machine budgets.

Version-2 VM assembly now supports `tf<21,6>` arithmetic, comparisons,
classification, and integer conversions through the digit-level float ALU:

```sh
dotnet run --project tools/TernaryVm -c Release -- assemble examples/ternary-vm/float-thirds.asm -o /tmp/float-thirds.tvm
dotnet run --project tools/TernaryVm -c Release -- run /tmp/float-thirds.tvm
```

This computes three exact thirds and explicitly converts the sum to integer 1
for the existing monitor result display. The assembler selects version 2 for
float instructions; integer-only assembly still defaults to version 1. The compiler also lowers `tf<21,6>` TRIAD/TIR to these instructions. Try
`compile examples/ternary-vm/float-thirds.triad -o /tmp/float-thirds.tvm`
with the same tool, then run the resulting image. Other float formats remain
unsupported by this VM backend; the source default format is unchanged.


Compiled VM float returns now display readable decimals automatically. For example:

```sh
dotnet run --project tools/TernaryVm -c Release -- compile examples/ternary-vm/float-result.triad -o /tmp/float-result.tvm
dotnet run --project tools/TernaryVm -c Release -- run /tmp/float-result.tvm
```

The result is `0.333333333333`. Recompile older float images to include the new
result-type metadata; unmarked images retain their signed-integer word display.


The VM now supports checked TIR buffer allocation, length, loads, and stores for
bool, trit, ti<1..27>, and tf<21,6>. See the [buffer memory contract](docs/ternary-vm-buffers.md)
and `examples/ternary-vm/float-buffer-sum.tir`. Buffers share the 4,096-word RAM
with code and spills and remain allocated until execution ends. Source-array
copying operations are a separate milestone.

### Printing integers in the ternary VM

```sh
dotnet run --project tools/TernaryVm -c Release -- compile examples/ternary-vm/primes.triad -o /tmp/primes.tvm
dotnet run --project tools/TernaryVm -c Release -- run /tmp/primes.tvm --max-steps 1000000
```

The example is expected to print the 31 primes from 2 to 127, one per line,
and halt with result 31 (reported on stderr). `print` currently accepts `trit`
and `ti<1..27>` as well as F27 (`tf<21,6>`, via SYS 4), bool (SYS 5),
and buffers of those types (SYS 6). Text remains unsupported.
Try `compile examples/ternary-vm/typed-print.triad -o /tmp/typed-print.tvm`
then `run /tmp/typed-print.tvm --max-steps 1000000`.
