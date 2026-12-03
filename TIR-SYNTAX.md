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

Exit codes: **0** success; **1** runtime trap (overflow, zero divisor, negative tolerance, execution budget); **2** invalid command line, unreadable file, parse error, or validation error. Errors go to standard error; successful results go to standard output.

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
operation   := "const" integer
             | binary-op value "," value
             | unary-op value
             | "tcmp.band" value "," value "," value
             | "tselect3" value "," value "," value "," value
binary-op   := "tadd.checked" | "tsub.checked" | "tmul.checked"
             | "tdiv.checked" | "trem" | "tcmp3"
unary-op    := "tneg.checked" | "tconvert.checked"
terminator  := "ret" value
             | "br" target
             | "switch3" value "," target "," target "," target
target      := identifier [ "(" [ arguments ] ")" ]
arguments   := value ("," value)*
value       := "%" identifier
type        := "trit" | "ti" "<" width ">"
identifier  := [A-Za-z_][A-Za-z0-9_.]*
integer     := [+-]?[0-9]+
width       := [0-9]+  // numeric value 1 through 256
```

Identifiers and operation names are case-sensitive. `%` and `@` are separate tokens. Decimal integers are parsed exactly as `BigInteger`, independently of the machine's locale; no hex, floating point, underscores, or exponent notation. Widths are unsigned decimal digits. No semicolons are used.

Whitespace (including newlines) separates tokens but does not terminate statements. Fixed operand counts and required punctuation delimit instructions. `//` starts a comment through the end of the line. LF, CRLF, and CR line endings are supported, as is a leading UTF-8 BOM. `name` and `name()` both denote a zero-argument target; likewise `entry:` and `entry():` have no block parameters. Trailing commas are rejected.

Each instruction has an explicit result type. `tcmp3` and `tcmp.band` must declare `trit`; all other types and signatures are checked against the shared validator. `trit` is numerical, distinct from `ti<1>` and from the unsupported logical type `tlogic`. Arithmetic and conversion semantics are documented in [README.md](README.md).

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

No function arguments, multiple functions, calls, strings, memory, expressions inside operands, formatter, or serializer are included. The parser tokenizes the entire input and has no separate input-size quota; the execution budget limits execution, not parsing or validation.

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
declared result type, which may be `trit` or any supported `ti<N>`. The argument order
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
