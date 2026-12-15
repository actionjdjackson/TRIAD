# IO1D — Typed argument transport

The new `triad run path [options] -- arg1 arg2 ...` route binds typed inputs to
an already validated TIR program using `RunWithArguments`. CLI compilation occurs
once per process; embedding applications may reuse a `ValidatedProgram` across
invocations. `EntryValueFactory.FromRational` constructs a finite float from an
exact rational with fixed EvenRank rounding, rejecting any magnitude beyond the
maximum finite value. Typed callers can still supply exact `TirValue` payloads.

Examples (substitute `dotnet src/TRIAD.Cli/bin/Release/net10.0/triad.dll` for
`triad` if no launcher is installed):

```sh
triad run add.triad -- 3 -1
triad run identity.triad --float-format fraction -- 1.5
triad run sum.triad -- '[1,2,3]'
triad run greet.triad -- '["Jacob","λ","😀"]'
triad run program.tir --tir -- -4
```

Arguments after `--` are literal tokens, including tokens beginning with `-`.
Only `run` accepts the separator. The CLI uses strict ASCII signed integer and
fixed-point decimal grammar, lowercase `true`/`false`, and `nan`, `+inf`, `-inf`
for float types. Scientific notation is deferred. Text preserves scalar sequences
without normalization; raw OS argv cannot contain embedded NUL, but JSON text
array elements can represent it via `\u0000`. Malformed Unicode detected after
OS argv decoding is rejected; earlier OS replacement cannot be recovered here.
JSON arrays require exact element kinds and do not permit nested containers,
nulls, comments, trailing commas, numeric strings or exponent notation. Explicit
float special values are JSON strings. Numeric JSON lexemes are not converted
through a host binary float. Float argument overflow differs from arithmetic
float overflow, which retains the existing infinity behavior.

`--max-input-text-scalars N` sets the shared input Unicode-scalar budget (default
1,000,000). Existing cell and allocation budgets apply to input arrays as well.
The transport additionally caps numeric tokens at 32,768 UTF-16 code units and
individual JSON tokens at 16,777,216 code units before DOM parsing. JSON parsing
itself uses bounded temporary transport storage, not program memory cells.
All arguments must be accepted before the body executes. A malformed whole JSON
array can report only the argument index; valid JSON with an invalid element
reports both indices. Allocation failures of the host itself are not semantic
argument errors.

Opt in to `--json-diagnostics` **before** the separator to receive one JSON
object on stderr for handled setup, input and execution errors. Fields:
`code`, `stage`, `argumentIndex`, `elementIndex`, `message`. Indices are zero-based
or null. Argument errors use `construction` and exit 2; runtime arithmetic overflow
uses `ExecutionOverflow`/`execution` and exit 1; other existing runtime traps use
`ExecutionTrap`/`execution`. Setup errors use `SetupError`/`setup` and exit 2,
except guarded backends use `UnsupportedEntryTarget`. Success is exit 0. Program
stdout is unchanged, including traces emitted before an execution trap. Normal
human-readable diagnostics remain the default. The standalone TIR.Interpreter
CLI is unchanged; use `triad run file.tir --tir -- ...` for typed inputs.

## Verification

```sh
dotnet test tests/TIR.Tests --filter FullyQualifiedName~EntryArgumentTextTests
dotnet build src/TRIAD.Cli -c Release
python3 -B tests/cli/verify_io1d.py
dotnet test
```

The C# tests exercise the actual transport and typed interpreter; the Python
script invokes the actual CLI in fresh processes. Neither replaces the full
IO1F benchmark acceptance gates. No hardware ABI is introduced here.
