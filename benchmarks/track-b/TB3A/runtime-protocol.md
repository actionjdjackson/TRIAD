# TB-3A v1.0 — Runtime construction and verification protocol

Status: versioned supplement to the immutable TB-2D-v1.0 reference freeze, before comparator implementation or source measurement. This protocol is not external preregistration. It does not alter the 183 reference probes, their expected outcomes, or the historical evidence.

## 1. Runtime interface and domain

Each adapter receives four command-line arguments after its configured command prefix: `CONTRACT MODE A B`. A and B are raw decimal integers (not typed source literals). The common test inputs are small signed integers representable exactly in all six languages. Parsing command-line transport is not a contract operation; no normalization, clamping, wrapping or domain validation may be performed by the common harness. Arbitrary strings, fractional values and non-integer runtime values are outside this version's dynamic boundary scope.

| Contract | Modes | First raw value | Second raw value | Result |
|---|---|---|---|---|
| B01 | `add` | [-4,4] | [-4,4] | checked sum |
| B02 | `select`, `trace` | [-1,1] selector | [-4,4] start | selected expression |
| B03 | `std`, `Consensus`, `scope` | [-1,1] | [-1,1] | conjunction or scope trace |

Every raw value must be checked/constructed into the required domain before *any* contract operation, even if a lazy selector would not use that value. Invalid input is a distinct construction failure, not an arithmetic overflow. Values outside the requested domain must not be silently changed. Once both inputs are constructed, execute the measured contract implementation. For valid B02 inputs only the selected branch executes; traced mode observes the same selection mechanism and arithmetic. For B03 scope mode, return no scalar value and observe the five ordered scope results in one execution. An implementation may choose idiomatic mechanisms; native operator syntax is not required.

## 2. Wire response

A completed semantic outcome is one UTF-8 JSON object followed by LF, with no other stdout, no stderr, and process exit code zero. This zero means that the *adapter reported an outcome*, not that the semantic operation necessarily succeeded. Required fields:

- `status`: `ok`, `overflow`, or `reject-input`.
- `stage`: `construction` for `reject-input`, otherwise `execution`.
- `value`: exact JSON integer for scalar success, null for void success and failure. JSON Boolean is not an integer.
- `trace`: array of exact printed lines (without line endings). B02 trace mode uses `negative`, `zero`, or `positive`; B03 scope uses five decimal strings. The trace must survive a selected branch overflow. Other modes have empty trace.
- `diagnostic`: null on success; nonempty string identifying the actual typed rejection or arithmetic trap otherwise. Each adapter must narrowly catch the intended error or otherwise demonstrate its typed failure mechanism. TRIAD diagnostics are checked exactly; other languages may use their own wording.

Examples:

```json
{"status":"ok","stage":"execution","value":3,"trace":["negative"],"diagnostic":null}
{"status":"overflow","stage":"execution","value":null,"trace":["positive"],"diagnostic":"Value 5 does not fit ti<2>."}
{"status":"reject-input","stage":"construction","value":null,"trace":[],"diagnostic":"Value 5 does not fit ti<2>."}
```

The first example is B02 trace with -1,4; the second is B02 trace with +1,4; the last is B01 add with 5,0. Nonzero exit, malformed/missing/duplicate JSON fields, extra output, nonempty stderr, timeouts, compilation failures or generic exceptions fail verification. No conversion of those failures to a passing semantic status is allowed. A result adapter must not receive expected answers, reference case IDs or the oracle; only mode and raw inputs. Source review and executable negative controls are required to ensure the adapter is not synthesizing answers, traces, or status labels independently of the actual implementation. JSON alone does not prove its claims.

## 3. Frozen case inventory

`runtime-manifest.json` is independently regenerated from the mathematical rules and reconciled against the pinned TB2D manifest and archived static-boundary drivers. It contains 162 admissible-domain observations: 81 B01, 54 B02, 27 B03. It appends exactly 16 dynamic boundary observations (4 B01, 4 B02, 8 B03), mapped one-for-one to the TB2 static boundary placements. B02 invalid start is tested with selector zero, so validation cannot be deferred to a nonzero branch. No original expected result has changed.

The 178 runtime observations comprise 138 successes, 24 checked arithmetic overflows, and 16 construction rejections. All 21 original static probes remain separate B-S capability probes. Dynamic input rejection does not count as static rejection. There are 199 combined probes, not 199 equivalent runtime tests. These are finite test cases, not proofs over arbitrary widths or input domains.

## 4. TRIAD host-mediated construction

The available TRIAD CLI/compiler archive uses parameterless `main` and has no source-level external runtime argument interface for these integer values. The reference adapter therefore uses the public TIR API in a C#/.NET host. The compiler produces a fixed TIR graph from one of six deterministic TRIAD source templates, identical for every raw input in that mode. Each template starts with two typed placeholder constants (0 and 1). No raw argument is interpolated into source or compiled as a typed literal. The host checks the exact initial instruction layout, constructs both values with `TirValue.Create`, substitutes only the two typed constant values, revalidates the resulting graph, and invokes `TirInterpreter.Run`. The graph is not executed if checked construction throws. Unexpected layout/type changes fail closed. There is no manual range-checking oracle in the host; the native TIR checked construction API enforces range.

This is an embedding-level runtime construction boundary, **not** native TRIAD source-level I/O, dynamically parameterized compiled machine code, or a claim that arbitrary external data can be supplied to ordinary TRIAD programs. Compilation of the fixed template precedes construction; construction precedes contract execution. Rebinding constants is a host transport technique, not a general-purpose dynamic argument ABI. The full 162 admissible-domain probes are rerun through this same host path so the fixed-template and input-slot behavior can be checked against the historical reference. All 16 dynamic probes must also pass before claiming this embedding-level boundary is verified. If the host fails or the compiler does not preserve the expected slots, retain the restricted TB-2D results and document the limitation; do not change the oracle to accommodate it.

## 5. Source accounting and fair comparison

TB-2D measurement rules still apply. All authored semantics-bearing support must be counted. For TRIAD, the original contract bodies in `TB2/implementations/triad` are the reference implementation. `triad-host/RuntimeBoundary.cs` is authored support containing the mode/type policy, checked construction, slot binding and validation. Include its full source in the conservative host-assisted B-R support configuration (standalone support per contract, shared support once). It must not be hidden as an unmeasured harness. `Program.cs` performs transport, fixed template compilation, execution and output normalization; review its source boundary before measuring and count any semantics-bearing portions, if any. The project file and dependency/build configuration are disclosed separately. The generated templates duplicate reference bodies and add test-driver placeholders and trace-only helpers; do not double count duplicated contract bodies. All semantic support outside the original bodies must be identified and charged once as appropriate; trace-only instrumentation and input/response transport may be excluded consistently. Use the same boundary audit for other languages; their domain constructors, value wrappers and algebra policies are authored support, not unmeasured serialization.

Publish the restricted admissible-domain baseline separately from the expanded embedding-level B-R configuration. Label TRIAD's host-assisted configuration explicitly. Do not present host mediation as an intrinsic source-only feature. Record source selections, toolchains, build flags and dependency boundaries before computing ratios. If the host bridge is replaced by future native TRIAD I/O, freeze a new version rather than rewriting this one.

## 6. Evidence and acceptance

`tb3a-lock.json` pins the TB2D lock, this protocol, manifest, harness, tests, templates and host source. This is an integrity/drift check, not a cryptographic signature or independent proof of provenance. `run_tb3a.py` first runs TB2D's verifier, regenerates the manifest and templates, checks the new lock, and then invokes adapters without a shell. Each run writes a new directory with raw subprocess results, command lines, normalized outputs, per-probe verdicts, summaries, source hashes, compiler revision and available build metadata. It never overwrites existing evidence. For comparator runs, source and toolchain metadata are supplied explicitly; actual executable/build hashes and audited source boundaries will be finalized in TB3B/TB4. `--verify-run` checks recorded results against the frozen oracle, not a fresh execution or independent binary attestation.

TB3A acceptance: oracle/lock checks, transport matcher tests, and 178/178 TRIAD host runtime probes on the user's actual compiler. Archive evidence and retain failures in fresh directories. The Python tests are matcher/protocol tests, not the still-pending executable semantic negative controls of TB3C. Before publication, all comparator implementations must pass the common runtime tests, B-S capability mapping must be reviewed separately, deliberately incorrect executable implementations must be detected, and source accounting/measurement and reproducibility locks must be audited. No source rankings are produced in TB3A.
