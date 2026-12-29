# CX5A · NativeAOT complex scalars

Baseline: the December 26 CX3/CX4 patch applied after CX1/CX2 and
M1D above-heap differential verification. CX5A is an isolated extension of
the existing NativeAOT C# emitter. It neither changes the source/TIR contract
nor implements the proposed [CX5B VM extension](complex-cx5b-vm-proposal.md).

## Implementation

- Route programs that use `complex` or `complexp` to NativeAOT, even
  if their externally observed result is a scalar bool or float.
- Emit direct C# control flow with `TirValue` or `RuntimeValue` locals,
  preserving parallel block argument copies and all existing TIR budget steps.
  Each complex operation invokes the shared `ComplexExecution` runtime
  helper exactly once; finite intermediate products are not rounded separately.
- Export the complex runtime as embedded source alongside the existing
  floating-point helpers. Standalone projects do not depend on the repository.
- The existing MacOS_ARM64 build path selects NativeAOT. C11, Clang/LLVM
  emission, R2R, native REBEL6 and TernaryVM retain their complex rejection.
- A typed scalar entry argument may be used to construct an internal pair, but
  complex-valued external entry arguments remain invalid TIR. Arrays of pairs,
  protected tags, selectors and two-word guest result ABI remain gated.

The NativeAOT implementation uses the exact host rational arithmetic already
shared by CX2 and the interpreter. It is not a native ternary arithmetic or
hardware cost experiment, and no new optimization or guest metric is claimed.

## Run the existing example on Apple Silicon

```sh
dotnet run --project src/TRIAD.Cli -c Release -- build examples/triad/complex.triad --target MacOS_ARM64 -o /tmp/triad-complex
/tmp/triad-complex
```

The output should contain `4 + 2i`, `11 - 2i`, `-1 + 2i`,
`3 - 4i`, `25` and the return value `true : bool`.

## Verification

`ComplexNativeAotTests.ExportedComplexCodeMatchesOracleAndInterpreter`
exports a self-contained project, compiles it and executes all cases twice.
On Apple Silicon it publishes an actual NativeAOT binary. Elsewhere it
compiles the exported C# for managed execution and reports that distinction.
The oracle batches compare all 1,892 components from 172 independent
CX2 rows, including both formats, both midpoint policies, subnormal and
overflow boundaries and exact cancellation. Expected values use canonical
scalar encodings; comparisons use validated scalar equality or NaN class.
The fixture covers both inline locals and larger runtime-value frames.
Additional cases cover output, evaluation order, loops, equality,
conjugation, squared magnitude, exceptional values, a ternary selection,
typed scalar entry and the exact budget boundary. The separate Mac build
test exercises the actual build dispatch, native return output and malformed
entry diagnostic.

```sh
dotnet test tests/TIR.Tests -c Release --filter FullyQualifiedName~Complex
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ComplexTargetTests
dotnet test TRIAD.slnx -c Release
```

The Apple Silicon test requires .NET 10 NativeAOT packages and Xcode Command
Line Tools. A Linux managed run does not establish native execution.

### December 26 implementation evidence

On the isolated Linux x64 checkout with .NET SDK 10.0.100, the independent
`python3 -B verification/cx2/oracle.py | diff -u verification/cx2/vectors.tsv -`
comparison passed. The full
`dotnet test TRIAD.slnx -c Release --no-restore -m:1` run passed:

| Suite | Passed | Skipped |
|---|---:|---:|
| TernaryAlu.Tests | 24 | 0 |
| TernaryVm.Tests | 915 | 1 |
| TIR.Tests | 1,064 | 7 |
| TRIAD.Float.Tests | 55 | 0 |
| TRIAD.Text.Tests | 13 | 0 |
| Total | 2,071 | 8 |

Zero failures. Seven skipped tests require Apple Silicon native toolchains;
one requires the external R2R simulator. The full run included the 31-case
complex export corpus executed twice via managed C# (all 1,892 oracle
comparisons per replay). NativeAOT publication and execution on the author's
Mac remain a distinct acceptance step. No commits or tags were created.
