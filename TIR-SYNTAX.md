# TIR text format — Step 3

The `.tir` format represents the same IR objects used by the reference interpreter. Parsing creates a `TirProgram`; static validation remains mandatory before execution. One file contains one parameterless function. The first block is the entry, regardless of its label. The function name is currently descriptive metadata consumed by the parser; `TirProgram` does not retain it or support calls.

## Run a file

From the TRIAD directory:

```sh
dotnet run --project src/TIR.Interpreter -c Release -- examples/factorial.tir
dotnet run --project src/TIR.Interpreter -c Release -- examples/factorial.tir --check
dotnet run --project src/TIR.Interpreter -c Release -- examples/infinite-loop.tir --max-steps 100
```

The first command prints `3628800 : ti<64>`. `--check` parses and statically validates without executing arithmetic or entering loops. `--max-steps N` requires a positive 64-bit integer and defaults to 100,000. Each instruction and terminator counts as one step. No arguments runs the original built-in demos; `--help` prints usage.

Exit codes: **0** success; **1** runtime trap (overflow, zero divisor, negative tolerance, reversed range bounds, memory errors, invalid digit counts/indices, execution budget); **2** invalid command line, unreadable file, parse error, or validation error. Errors go to standard error; successful results go to standard output.

## Example

```text
func @compare() -> ti<12> {
entry:
    %a: ti<12> = const 7
    %b: ti<12> = const 10
    %cmp: trit = tcmp3 %a, %b
    switch3 %cmp, less(%a), equal(%b), greater(%a)
less(%low: ti<12>):
    br merge(%low)
equal(%same: ti<12>):
    br merge(%same)
greater(%high: ti<12>):
    br merge(%high)
merge(%result: ti<12>):
    ret %result
}
```

Branch arguments are SSA names, not literal expressions. Define constants before passing them. `switch3` targets appear in **less, equal, greater** order. Each target has its own arguments. All definitions, including parameters, must have globally unique names.

## Grammar

```text
program     := "func" "@" identifier "(" ")" "->" type "{" block+ "}"
block       := identifier [ "(" [ parameters ] ")" ] ":" instruction* terminator
parameters  := value ":" type ("," value ":" type)*
instruction := value ":" type "=" operation
             | "mem.store" value "," value "," value
             | "mem.reserve" value "," value
             | "mem.push.adaptive" value "," value
operation   := "const" integer
             | "mem.alloc" value
             | "mem.len" value
             | "mem.load" value "," value
             | binary-op value "," value
             | unary-op value
             | "tcmp.band" value "," value "," value
             | "tcmp.range" value "," value "," value
             | "trit.insert" value "," value "," value
             | "tselect3" value "," value "," value "," value
binary-op   := "tadd.checked" | "tsub.checked" | "tmul.checked"
             | "tdiv.checked" | "trem" | "tcmp3" | "tmin" | "tmax"
             | "trit.min" | "trit.max" | "trit.xor" | "trit.cons" | "trit.sum" | "trit.mul" | "trit.imp"
             | "tshl.checked" | "tshr" | "trol" | "tror" | "trit.extract"
unary-op    := "tneg.checked" | "tconvert.checked" | "tabs" | "trit.neg"
terminator  := "ret" value
             | "br" target
             | "switch3" value "," target "," target "," target
target      := identifier [ "(" [ arguments ] ")" ]
arguments   := value ("," value)*
value       := "%" identifier
type        := scalar-type | "buf" "<" scalar-type ">"
scalar-type := "char" | "string" | "bool" | "trit" | "complex" | "complexp" | "ti" "<" width ">" | "tf" "<" precision "," exponent-width ">"
identifier  := [A-Za-z_][A-Za-z0-9_.]*
integer     := [+-]?[0-9]+
width       := [0-9]+  // numeric value 1 through 256
```

Identifiers and operation names are case-sensitive. `%` and `@` are separate tokens. Decimal integers are parsed exactly as `BigInteger`, independently of the machine's locale; no hex, floating point, underscores, or exponent notation. Widths are unsigned decimal digits. No semicolons are used.

Whitespace (including newlines) separates tokens but does not terminate statements. Fixed operand counts and required punctuation delimit instructions. `//` starts a comment through the end of the line. LF, CRLF, and CR line endings are supported, as is a leading UTF-8 BOM. `name` and `name()` both denote a zero-argument target; likewise `entry:` and `entry():` have no block parameters. Trailing commas are rejected.

Each instruction has an explicit result type. `tcmp3`, `tcmp.band`, `tcmp.range`, and `trit.extract` must declare `trit`; all other types and signatures are checked against the shared validator. `trit` is numerical, distinct from `ti<1>` and from the unsupported logical type `tlogic`. Arithmetic and conversion semantics are documented in [README.md](README.md).

## Diagnostics and API

```csharp
using Triad.Tir;
using Triad.Tir.Text;

var text = File.ReadAllText("examples/sum.tir");
var validated = TirParser.ParseAndValidate(text, "examples/sum.tir");
var result = new TirInterpreter().Run(validated);
```

`TirParser.Parse(text, sourceName)` returns raw, possibly semantically invalid IR. `TirParser.ParseAndValidate` parses and calls `TirValidator.Validate`. `Run(TirProgram)` also validates automatically, so parsing cannot bypass SSA/type checks.

Syntax errors throw `TirParseException`, with a `SourceLocation` containing source name and one-based line and column. For example:

```text
bad.tir(3,14): Unknown instruction 'nope'.
```

Columns count UTF-16 code units; a tab counts as one column. Parsing reports the first error. Duplicate block labels and missing/extra terminators are rejected rather than overwritten or ignored. Trailing text and multiple functions are rejected.

Semantic errors use existing `TirValidationException` diagnostic codes and SSA/block context. The CLI prefixes the file path. Semantic errors and runtime traps do **not** yet carry precise source spans; preserving an IR source map is future work. The parser does not execute or constant-fold expressions: a well-typed division by zero parses and validates, then traps only if executed.

## Examples and scope

- `examples/diamond.tir`: three-way merge, result −1.
- `examples/sum.tir`: loop-carried index and accumulator, result 55.
- `examples/factorial.tir`: multiplication/subtraction loop, result 3,628,800.
- `examples/arithmetic.tir`: every current operation and explicit conversions, result −1 as `trit`.
- `examples/infinite-loop.tir`: valid IR that reaches the execution limit.

No function arguments, multiple functions, calls, expressions inside operands, formatter, or serializer are included. The parser tokenizes the entire input and has no separate input-size quota; the execution budget limits execution, not parsing or validation.

## Tolerance-band comparison

```text
%direction: trit = tcmp.band %left, %right, %tolerance
```

The three inputs have one matching `ti<N>` type. Returns -1 if `left-right` is below
`-tolerance`, +1 if above `tolerance`, or 0 inside the inclusive band. The difference
is exact and cannot overflow. Negative tolerance traps at runtime (including constant
negative values), while `--check` only validates types and SSA. The result can directly
drive `switch3`. See `examples/reaction-direction.tir` and the expanded reference in
`examples/reaction-direction-expanded.tir`.

## Three-way value selection

```text
%chosen: ti<12> = tselect3 %decision, %negativeValue, %zeroValue, %positiveValue
```

`%decision` must be numerical `trit`. The three alternatives must have exactly the
declared result type, which may be `trit`, any supported `ti<N>`, or a matching `buf<T>`. The argument order
is **negative, zero, positive**, matching `switch3`. No conversion occurs.

All four operands must already be defined and dominate this instruction, even when a
constant condition makes a choice unselected. This is selection among values, not lazy
evaluation: computations producing unselected values have already executed and can
trap. Use `switch3` to execute only the chosen computation. Selection itself adds no
arithmetic traps and consumes one instruction-budget unit.

C# construction:

```csharp
new Select3Op("%chosen", TirType.Ti(12), "%decision", "%negativeValue", "%zeroValue", "%positiveValue");
```

Run `examples/select3.tir` for a complete example (result `-20 : ti<12>`).
This is an IR operation; no hardware instruction or branchless machine-code guarantee
is implied. It can be lowered to a three-way branch with a merge parameter, provided
all input-producing computations remain before the branch and preserve trap behavior.

## Typed buffers

```text
%items: buf<ti<12>> = mem.alloc %capacity
%length: ti<12> = mem.len %items
mem.store %items, %index, %value
%loaded: ti<12> = mem.load %items, %index
```

`mem.store` is the first instruction without a result assignment. All other operations
retain explicit result types. Buffer elements may be bool, trit, ti<N>, tf<P,E>, char, string, complex, or complexp; nested buffers are rejected. [CX6E1](docs/complex-cx6e1-source-tir.md) defines the two complex buffer formats and target boundaries. Float stores/loads preserve the exact value and require matching precision and exponent width.
Counts/indices are `ti<N>` values; load/store types exactly match the element type.
Function return types remain scalar. See [MEMORY.md](MEMORY.md) for aliasing,
initialization, runtime bounds, and the `--max-cells` / `--max-allocations` options.

Numerical range/order and tritwise operation signatures and truth tables are defined
in [ALGORITHMS.md](ALGORITHMS.md). Range comparisons require matching `ti<N>` inputs.
`tabs`, `tmin`, and `tmax` use `ti<N>`; the `trit.*` operations accept matching numerical
`trit` or `ti<N>` operands and results. No implicit conversions or logical types are added.

For digit motion and access, counts/indices are `ti<N>`. Extraction returns `trit`,
insertion requires a `trit` replacement, and shift/rotation/insertion results preserve
the input scalar type. [DIGIT-OPERATIONS.md](DIGIT-OPERATIONS.md) defines direction,
count handling, bounds, traps, and the `trit.imp` truth table.

## Boolean scalar

`bool` is a distinct scalar type with numeric TIR constants `0` (false) and `1` (true). Negative values and values greater than one are rejected. Bool may be used in typed block parameters, returns, buffers and selection alternatives. `switch3` still requires a numerical `trit`, and arithmetic/digit operations reject bool. `tconvert.checked` is an explicit scalar representation conversion: bool-to-trit/integer preserves 0/1; conversion to bool traps for any other value. There is no implicit conversion, and TRIAD source currently exposes no cast syntax.

Both assembly backends represent bool as 0/1 and check the destination's lower bound of zero when converting. Their existing register, image-size and supported-operation limits still apply. TIR `tselect3` remains eager; lazy TRIAD `:` expressions lower to control-flow blocks.

## Floating-point extension

`tf<P,E>` constants, arithmetic, conversions, and NaN-aware predicates are now
supported by the parser and interpreter. See [the complete float instruction
reference](docs/tir-floats.md) and `examples/float-thirds.tir`. Float
buffer and native support depend on the [target and format](docs/targets.md).

## Complex-number extension

`complex` uses `tf<18,9>` components; `complexp` uses `tf<21,6>`.
Each operation has an explicit result type:

```text
func @imaginary_square() -> complex {
entry:
    %zero: tf<18,9> = fconst 0, 1, evenrank
    %one: tf<18,9> = fconst 1, 1, evenrank
    %i: complex = cx.make %zero, %one
    %square: complex = cx.mul %i, %i, evenrank
    ret %square
}
```

`cx.add/sub/mul/div` take two matching complex operands and a rounding mode;
`cx.neg/conj/real/imag` take one operand; `cx.eq/ne` take two matching
operands and return bool; `cx.abs2` takes one complex operand and a rounding
mode and returns its component float type. No ordering is defined.
See [CX3/CX4](docs/complex-cx3-cx4.md) for the full signatures and
[CX6F](docs/complex-cx6f-acceptance.md) for typed arrays, target boundaries
and acceptance evidence.


## Array copying and output

`mem.copy %buffer`, `mem.concat %left, %right`, and
`mem.slice %buffer, %start, %count` produce a new typed `buf<T>` result. The
buffer element types must match exactly; slice start/count must be integers.
The experimental `%b: buf<T> = mem.snapshot %a` creates an independent
array value for the registered primitive, string and complex types, with eager fallback or lazy backing sharing depending on
the [target profile](docs/ternary-vm-v5-string-array-identity-compiler.md).
`print %value` has no result and accepts a scalar or buffer. See
[copying and output contracts](MEMORY.md#copy-concatenate-slice-and-print).


## Text constants

`%value: string = text.const "Unicode text"` and
`%value: char = text.const '\u{1F600}'` create immutable text values. Single quotes
require exactly one Unicode scalar; double quotes permit zero or more. See
[text literal and escape rules](docs/text.md). Scalar text and text buffers may
be printed, passed through block parameters, and selected using `tselect3`.


## String operations

`text.format`, `text.concat`, `text.count`, `text.at`, and `text.cmp3` implement
value formatting, string concatenation, Unicode-scalar count/indexing, and text
comparison. `%copy: string = text.copy %source` requires a string operand
and requests an independent immutable string (or the canonical empty value).
See [signatures and semantics](docs/string-operations.md#tir-and-native-execution).
TIR `text.const` remains literal: brace interpolation exists only in TRIAD source.

## Void completion

A function may declare `-> void` and terminate with bare `ret`. Value-returning functions still require `ret %value` of exactly their declared type. Void cannot be an SSA value, block parameter, or buffer element. See [source and execution semantics](docs/void-functions.md).
