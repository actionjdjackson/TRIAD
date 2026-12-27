# Balanced-ternary ALU simulator

This standalone .NET 10 tool executes balanced-ternary digit algorithms. Its
core has no dependency on TIR, `BigInteger`, `stdTernary`, a compiler backend, or
a packed representation. TIR is used only by the test project as the semantic
oracle.

## Run

Digits are written most-significant first using `-`, `0`, and `+`. Every
operand in a binary operation must have the same width, from 1 through 256.

```sh
dotnet run --project tools/TernaryAlu -c Release -- mul "+-" "-+"
dotnet run --project tools/TernaryAlu -c Release -- cmp "+-" "+0"
dotnet run --project tools/TernaryAlu -c Release -- lt "+-" "+0"
```

The CLI supports `add`, `sub`, `mul`, `div`, `rem`, `neg`, and `cmp`. The
derived `lt`, `le`, `gt`, `ge`, `eq`, and `ne` operations return `bool` by
testing the three-way comparison result. Arithmetic results are `ti<N>` values;
`cmp` returns a numerical `trit`. Checked overflow and division by zero are
reported as traps with exit code 1. Invalid commands or digit strings exit 2.

## Algorithms and step counters

- Addition uses the balanced full-adder from the contract.
- Subtraction digitwise negates the right operand, then uses that full-adder.
- Negation flips each input trit.
- Multiplication accumulates single-trit schoolbook partial products in a `2N`
  work vector and reports checked overflow if any high result trit is nonzero.
- Division and remainder use signed-magnitude radix-3 shifted subtraction,
  normalize the raw quotient digits, and restore the specified signs.
- Comparison scans from the most-significant trit to the least.

The CLI reports separate, deterministic counters rather than a single blended
"cycle" total:

- `full-adder`: applications of the balanced full-adder;
- `trit-products`: single-trit product-table lookups, including zero products;
- `compare-digits`: digit positions inspected by lexicographic comparisons,
  including comparisons internal to division;
- `sign-digits`: positions inspected to determine an operand's sign;
- `digit-negations`: individual trits negated by the algorithms;
- `division-subtractions`: shifted-divisor subtraction iterations.

These are algorithmic work counters, not physical cycles, target instruction
counts, timing, switching, or energy measurements. They are separate component
counts, not a complete cost total; allocation, zero-divisor scans, quotient
normalization, and host-language control flow are not included.

## Validation

Run the focused oracle suite from the repository root:

```sh
dotnet test tests/TernaryAlu.Tests/TernaryAlu.Tests.csproj -c Release
```

The suite checks all full-adder inputs, exhausts operand pairs at widths 1–4,
compares results and traps against `TirInterpreter`, and exercises deterministic
generated cases at every supported width with seed `0x54414C55`, including
extrema, carry chains, zero divisors, and mixed signs. It also checks each
derived Boolean comparison. No packed representation or hardware execution is
validated by this tool.

## Standalone complex arithmetic

The library's `BalancedTernaryComplexAlu` accepts immutable pairs of
canonical F27 components in either supported format. Multiplication,
division and squared magnitude retain exact digit intermediates and round
only the final components. The [CX5B1 contract](../../docs/complex-cx5b1-alu.md)
defines metrics and verification; use

```sh
dotnet test tests/TernaryAlu.Tests -c Release --filter FullyQualifiedName~TernaryComplexAluTests
```

This API is not exposed through the integer CLI; neither VM dispatch nor the
hybrid runner's complex operation routing has changed.

## Hybrid TIR execution

The separate `tools/TernaryAlu.Runner` command runs source TRIAD or validated
TIR with the reference interpreter handling control flow, memory, printing,
float comparisons/conversions, and other non-ALU operations. It routes checked
`ti<N>` arithmetic and three-way comparison, plus `tf<P,E>` addition,
subtraction, multiplication, and division, through digit-level ALU algorithms:

```sh
dotnet run --project tools/TernaryAlu.Runner -c Release -- run examples/triad/scalar-arithmetic.triad
dotnet run --project tools/TernaryAlu.Runner -c Release -- run examples/triad/float-thirds.triad
dotnet run --project tools/TernaryAlu.Runner -c Release -- run examples/tree-lookup.tir --tir --max-instructions 1000000
```

By default, the runner treats the input as TRIAD source; pass `--tir` to parse
TIR explicitly. `--max-cells` and `--max-allocations` preserve the interpreter's
memory budgets. Ternary floats use all TIR-supported formats (`tf<2..256,2..9>`),
both existing tie policies, gradual underflow, overflow, canonical zero, NaN,
and signed infinities. Float comparisons and conversions intentionally remain
interpreter fallbacks. The runner reports integer and float ALU operation,
finite-significand conversion, and algorithm-step counters separately. Its
instruction budget still counts TIR instructions; algorithm-step counters are
not an additional execution limit. These counts describe simulated algorithms,
not target instructions, native REBEL6 execution, timing, or physical energy.
