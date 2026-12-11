# RV32I-to-REBEL6 compatibility backend — Phase 2

Historical Phase 2 snapshot. [Phase 3](rebel6-compat-phase3.md) added bounded
loops, and the current [RV32I consolidation](rv32-consolidation.md) supersedes
the register-capacity, spilling, memory, and void-return limits described here.

Phase 2 extends `Rebel6Rv32CompatBackend` and the existing `tools/Rebel6Compat` command with comparisons and acyclic control flow. The Phase 1 arithmetic tests and simulator verification protocol remain supported.

## Supported operations

- `ti<1..19>`, numerical `trit`, and `bool` constants and scalar returns.
- Checked addition, subtraction, negation, and explicit scalar conversions.
- `tcmp3` and `tselect3`, including Boolean results from source comparisons.
- `br` and `switch3`, with typed positional block arguments and merge parameters.
- Source `<=>`, the six ordinary comparisons, ordinary if/else, polarity arms, and lazy three-way selection, provided their generated IR fits this subset.

Comparison uses signed ordering, including negative values and ti<19> limits. The frontend's bool/trit distinction is retained. Only the selected branch executes: an overflowing expression in an unselected lazy arm does not trap. An overflow on an executed path must match the interpreter's expected trap.

Branch arguments are captured into temporary registers before destination parameters are written. Generated block labels do not depend on source label spelling or dictionary order. All returns jump to shared verification code. Long unconditional transfers use `jal zero`; short conditional branches route distant overflow exits through local jump stubs.

## Bounds and exclusions

Programs must have an acyclic CFG with at most 64 blocks. Cycles are rejected before reference interpretation, so unsupported loops cannot hang the tool. The interpreter reference budget is the sum of all instructions and terminators, which bounds every path in an acyclic program.

At this milestone, twenty registers were available for **all SSA definitions
plus the largest simultaneous branch-argument copy**. There was no register
reuse or spilling. Void returns, memory, floats, text, multiplication/division,
and enum runtime-check instructions were unsupported by this compatibility
path. These are historical limits, not the current capability contract.

## Run the decision example

From the TRIAD repository:

```sh
dotnet run --project tools/Rebel6Compat -- examples/triad/rebel6-branch.triad /tmp/triad_branch.s
```

The reference result is **30** because 7 is greater than 5. Changing `value` to 5 selects 20; changing it to 3 selects 10. The result is assigned in a branch and carried through a merge block.

```sh
mkdir -p /tmp/triad-branch-results
cd /tmp/triad-branch-results
/Users/jacobjackson/Documents/Code/RV32IToREBEL/build/RV32IToREBEL /tmp/triad_branch.s
```

Both simulators should report TEST PASSED. As in Phase 1, this verifies agreement with the interpreter, including expected overflow; it is not a direct ternary-native backend or a performance benchmark.

## Validation

The simulator test adds all three diamond outcomes, each lazy-arm outcome, differently ordered arguments to the same merge block, nested Boolean decisions, all six comparisons across negative/zero/positive inputs, ti<19> comparison limits, negation, and failed narrowing conversions. Independent expected values also verify the interpreter reference. Invalid targets/types/counts, register-copy exhaustion, cycles, and excessive block counts are rejected.

```sh
export TRIAD_R2R_SIMULATOR=/Users/jacobjackson/Documents/Code/RV32IToREBEL/build/RV32IToREBEL
dotnet test tests/TIR.Tests/TIR.Tests.csproj --filter 'FullyQualifiedName~Rebel6Rv32CompatBackendTests|FullyQualifiedName~Rebel6CompatControlFlowTests'
```

The simulator executable is optional for portable unit tests; its integration test is skipped when the environment variable is absent.

Verified locally on December 5, 2026: 772 tests passed (722 compiler/runtime and 50 floating-point), including 142 RV32I/REBEL6 differential cases and 530 Apple Silicon cases run twice. The CLI-generated decision example was separately executed for inputs 3, 5, and 7; both simulators returned the expected outcomes 10, 20, and 30. Assembly and simulator logs are in ignored `TestResults/compat-phase2/`.
