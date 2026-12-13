# Step 4 — Reproducible correctness testing

The suite now checks arithmetic and traps against mathematical references, exercises all supported integer widths, compares object-built IR with parsed text, and compares `ti<32>` with the unmodified `stdTernary.IntT` implementation. This is a bounded test campaign, not a proof of equivalence for all programs or a performance claim.

## Run the self-contained suite

From the TRIAD directory:

```sh
dotnet test TRIAD.slnx -c Release \
  --logger "trx;LogFileName=triad-tests.trx" \
  --logger "html;LogFileName=triad-tests.html"
open tests/TIR.Tests/TestResults/triad-tests.html
```

Historical Step 4 result: **119 passed, zero failed or skipped**, including the previous 109 regression cases and 10 new property-test cases. Each new case runs many generated inputs.

### Mathematical and property coverage

| Campaign | Inputs / checks |
| --- | --- |
| Arithmetic and comparison | 7 operations × 256 widths × 40 samples = 71,680 vectors; each runs through both object-built IR and parsed `.tir`, for 143,360 executions. |
| Width conversions | Every source/target width pair: 256 × 256 = 65,536 conversions. Uses positive/negative bounds and generated values; checks exact results or overflow. |
| Independent digit addition | 256 generated pairs, one per width, using balanced-digit carry logic rather than integer addition for the expected result. |
| Generated loops | 200 parsed programs with different iteration counts and positive/negative increments, checked against a closed-form result. |
| Existing regression suite | Exhaustive small-width arithmetic, trit conversions, branch/merge/loop semantics, malformed programs, parser diagnostics, dominance, and runtime bounds. |

New campaigns execute 209,352 TIR runs in addition to earlier tests. Some inputs intentionally repeat at small widths. Counts describe generated executions, not exhaustive coverage of the entire input space.

`CorrectnessSupport.Reference` is test-only code: it does not call the interpreter's arithmetic or range-check helpers. Bounds use the recurrence `bound = 3*bound + 1`; signed division uses absolute magnitudes and applies signs explicitly; remainder is reconstructed as `a - q*b`. Addition/subtraction/multiplication still share .NET's `BigInteger` primitives with TIR. The independent digit-addition oracle and packed-trit `stdTernary` implementation provide additional representation diversity.

The xorshift generator has fixed seeds and an explicit algorithm rather than relying on a runtime-specific `Random` sequence:

- Arithmetic: `0x54495204`.
- Conversions: `0x434F4E56`.
- Digit addition: `0x44494749`.
- Loops: `0x4C4F4F50`.
- External differential tests: `0x53544404`.

Failures include the operation, operands, width, and seed/sample context where applicable. To rerun one family, use `--filter "FullyQualifiedName~EveryWidthMatchesReferenceAndTextPath"`. No automatic counterexample shrinking is implemented; recorded operands can be inserted directly into a small `.tir` reproducer.

## Run the stdTernary comparison

The optional test project is intentionally outside `TRIAD.slnx`. Normal builds have no dependency on another repository. Supply an absolute path to a `stdTernary` checkout:

```sh
dotnet test tests/TIR.Differential.Tests/TIR.Differential.Tests.csproj -c Release \
  -p:StdTernaryRoot=/absolute/path/to/stdTernary \
  --logger "trx;LogFileName=stdternary-tests.trx" \
  --logger "html;LogFileName=stdternary-tests.html"
open tests/TIR.Differential.Tests/TestResults/stdternary-tests.html
```

On this machine the checkout used was `/Users/jacobjackson/Projects/stdTernary`. If the path contains spaces, quote the entire `-p:StdTernaryRoot=...` argument. Missing sources produce a build error, not silently skipped tests.

Verified baseline: **8 test cases passed, zero failed or skipped**, at commit `5ff6126e93df9ce4aa028932575f18152d7ee3fa` in `https://github.com/actionjdjackson/stdTernary.git`, with a clean external working tree. The exact source SHA-256 hashes and environment are recorded in [stdternary-baseline.json](tests/TIR.Differential.Tests/stdternary-baseline.json). Future runs use the supplied checkout; the baseline manifest documents this run and does not lock or automatically update that checkout. Verify its commit and file hashes when reproducing the baseline.

The initial arithmetic baseline linked `IntT.cs` and `BalancedTernaryEncoding.cs`. The expanded reference project now links unmodified library sources, excluding `Program.cs` and `ConverterExamples.cs`, to test sorting, trees, and tritwise operations as well. It still excludes the executable and benchmark dependency; the expanded hashes are in `algorithm-baseline.json`. Build outputs stay under TRIAD, and no external source files are edited or vendored. The reference assembly preserves upstream's default unchecked C# arithmetic setting; explicit overflow checks in its numerical implementation remain intact.

### Exact comparison scope

`IntT` is a 32-trit integer, mapped only to `ti<32>`, with maximum magnitude 926,510,094,425,920. Each of seven operations gets 121 boundary pairs (11 × 11) and 1,000 reproducibly generated pairs: **7,847 operation vectors**. Nine constructor/conversion inputs check both valid and out-of-range cases, for **7,856 vectors total**.

For each operation, both TIR and `stdTernary` are compared to the mathematical reference. Expected overflow and zero-divisor traps are compared by exception type, not exception text. Successful values must match exactly. Mismatches are accumulated with their operands and fail the test; they are not normalized away or skipped.

| Operation | Agreement checked |
| --- | --- |
| Add, subtract, multiply | Exact result if representable; `OverflowException` otherwise. |
| Negation | Exact opposite; symmetric minimum/maximum range. |
| Divide | Truncation toward zero; zero divisor trap; minimum / −1 is representable. |
| Remainder | Dividend sign, consistent with truncating quotient; zero divisor trap. |
| Comparison | Less/equal/greater sign normalized to −1, 0, +1. |
| Conversion | `IntT(long)` round-trip compared with explicit `ti<64>` → `ti<32>` conversion and mathematical bounds. |

Logical operations, floating-point types, unsigned types, packed serialization, and the rest of the stdTernary API are outside this comparison. TIR widths above 32 have mathematical/property coverage but no `IntT` equivalent. Numerical `trit` remains distinct from logical values.

## Result and next work

No discrepancies were found in the tested baseline. That Release solution build had zero warnings/errors. Both readable HTML reports and raw TRX results are generated locally under their respective `TestResults` folders (ignored by Git).

Step 4's initial correctness milestone is complete. Future expansion can include more seeds, shrinking, mutation testing, and additional external types. Step 5 subsequently introduced the restricted REBEL-6 experiment; see [BACKEND](BACKEND.md).

## Expanded workload baseline

The later historical workload baseline recorded 222 self-contained passing cases and 13 optional differential cases. See [ALGORITHMS.md](ALGORITHMS.md) for the added workload and tritwise
coverage. The 119/8 counts above describe the original Step 4 baseline.

Digit movement and implication coverage is specified in [DIGIT-OPERATIONS.md](DIGIT-OPERATIONS.md).
The linked stdTernary source revision and hashes remain the algorithm baseline; no
upstream source modifications were needed.

## Current validation layers (Phase 4E)

Run these from the repository root with .NET 10 and Python 3.9+:

```sh
dotnet test TRIAD.slnx -c Release
dotnet test tests/TernaryAlu.Tests -c Release
dotnet test tests/TernaryVm.Tests -c Release
python3 -m unittest discover -s scripts -p 'test_benchmark_triad.py' -v
```

The first command covers the solution; the focused commands are useful when investigating regressions. Record the actual counts, failures and skips for each new revision. Optional external stdTernary and REBEL-6 checks retain their own setup and evidence requirements.

- ALU tests cover digit arithmetic, float execution, representation codecs, hybrid execution and field routing.
- VM tests cover encoded instructions, trap boundaries, float/text/buffer lowering, ownership, memory safety checks and profiling.
- [Packed allocator differential tests](docs/ternary-packed-allocator-differential.md) run 100,000 seeded iterations, checking paired operations and logical invariants, with explicit synthetic overflow fixtures. [Integration tests](docs/ternary-packed-allocator-vm.md) additionally exercise guest state, traps and suspension.
- [Research suite verification](docs/ternary-vm-research-suite.md) validates parsed guest profiles and reconciles metadata counters. The recorded [Phase 4E baseline](docs/research-results.md) completed 42 configurations, 840 timing samples and 21 same-image allocator comparisons. It is distinct from unit-test coverage and does not establish physical hardware performance.

This audit does not rerun those historical tests. A passing mocked runner test is not a live VM execution; a passing assembly round trip is not native execution. Retain failing cases, revision IDs and raw evidence when changing a contract.
