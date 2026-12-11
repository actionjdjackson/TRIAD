# TRIAD v0.7.0 — RV32I-to-REBEL6 Compatibility Backend, Phase 1

Historical Phase 1 snapshot. [Phase 2](rebel6-compat-phase2.md) added
comparisons, branches, and block-parameter merges; current register reuse,
spilling, memory, and capability limits are in
[RV32I consolidation](rv32-consolidation.md) and the
[target matrix](targets.md#current-capability-matrix).

This implements the Phase 1 plan from “TRIAD Syntax Design” against the current repository. `Rebel6Rv32CompatBackend` and `tools/Rebel6Compat` generate self-checking RV32I assembly for Soppe's unmodified RV32I-to-REBEL6 translator. The translator assembles and executes both architectures. This is a compatibility test path, not direct native REBEL6 instruction selection.

The existing broader `R2RBackend`, direct `NativeRebel6Backend`, CLI target routing, enums, modules, void functions, and loop-control features remain available. Phase 1 is deliberately smaller and does not replace them.

## Supported subset

- One validated TIR basic block, no block parameters, and a value return.
- `ti<1..19>` constants, `tadd.checked`, and `tsub.checked`.
- At most 20 SSA definitions; registers are assigned without spilling or liveness reuse.
- Unsupported operations, widths, memory, floats, text, bool/trit values, void returns, and control flow are rejected before writing output.

At 19 trits, the maximum magnitude is 581,130,733. The unchecked sum or difference of any two legal values therefore fits signed 32-bit arithmetic. Signed range checks after each arithmetic instruction enforce the narrower ternary range. Width 20 would invalidate that guarantee and is rejected.

## Independent reference and completion protocol

The emitter runs the validated program through the TIR interpreter to obtain either its exact return value or an expected checked-overflow outcome. It still emits the original arithmetic instructions; it does not replace computation with the expected answer. After execution, generated assembly checks both outcome and value against this reference.

`a4` carries the calculated result; `a1` carries the calculated status (0 for a value, 1 for overflow); `gp` is the upstream test number (1). Scratch and SSA registers are distinct. Successful verification sets `a0=0` and executes `ecall`; failure sets `a0=1`. The failure handler precedes the final success handler because the simulator's success `ecall` reports a result but does not halt execution immediately. The unconditional success branch works even when the expected numeric result is zero.

An expected overflow that is correctly detected produces **TEST PASSED**: this means agreement with the interpreter, not successful numerical computation. The tool prints “Reference outcome: checked integer overflow (expected trap)” for such programs. Unexpected overflow, missed overflow, and incorrect results fail verification.

## Generate and run

From the TRIAD repository root:

```sh
dotnet run --project tools/Rebel6Compat -- examples/triad/rebel6-add.triad /tmp/triad_v07_add.s
dotnet run --project tools/Rebel6Compat -- examples/triad/rebel6-sub.triad /tmp/triad_v07_sub.s
```

Reference results are 12 and 2. Use unannotated source for this Phase 1 tool; existing `@target(RV32I)` annotations still undergo the older target's validation and limits before this tool runs. Other explicit targets are rejected.

The simulator writes `.bas`, `.mbo`, and `.tas` files into its working directory. Run it from an output directory:

```sh
mkdir -p /tmp/triad-v07-results
cd /tmp/triad-v07-results
/Users/jacobjackson/Documents/Code/RV32IToREBEL/build/RV32IToREBEL /tmp/triad_v07_add.s
/Users/jacobjackson/Documents/Code/RV32IToREBEL/build/RV32IToREBEL /tmp/triad_v07_sub.s
```

Each run should contain both `RV32I TEST PASSED` and `REBEL-6 TEST PASSED`.

## Tests and evidence

```sh
export TRIAD_R2R_SIMULATOR=/Users/jacobjackson/Documents/Code/RV32IToREBEL/build/RV32IToREBEL
dotnet test tests/TIR.Tests/TIR.Tests.csproj --filter FullyQualifiedName~Rebel6Rv32CompatBackendTests
```

The simulator test is skipped when that environment variable is absent. With it set, 72 cases cover addition/subtraction of minimum, zero, and maximum values at widths 1, 2, 12, and 19, including both overflow directions. A deliberately corrupted expected result must fail. Tests also check unsupported IR, raw-IR validation, register capacity, and source examples.

Locally verified on Apple Silicon against an unmodified upstream checkout at `b83a384804da7fd30cb35410a6a7a9adeec8a78a`: all 72 cases passed on both simulators, and the corrupted oracle was rejected. Both source examples were separately generated with the CLI and executed successfully. Their logs and assembly are in ignored `TestResults/rebel6-compat/`.

This checks functional agreement for the supported subset. Instruction counts include reference-verification overhead, and register bit/trit flip counts are not direct measurements of energy consumption.
