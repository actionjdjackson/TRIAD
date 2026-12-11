# TRIAD architecture

TRIAD keeps source-language meaning independent of target implementation:

```text
TRIAD source --parse/bind/lower--\
Textual TIR --parse--------------+--> typed TIR --validate--> validated TIR
Public IR API -------------------/                            |
                                                              +--> reference interpreter
                                                              +--> MacOS_ARM64 C11 / NativeAOT
                                                              +--> shared RV32I emitter
                                                              +--> direct native REBEL6 emitter
```

## Source and binding

The source frontend parses modules, resolves names and imports, binds types and
algebra operators, and lowers the statically resolved program to typed SSA TIR.
Bounded inlining is used for source-level helper calls; it does not create a
general runtime-call ABI. Source arrays retain value-copy behavior, while TIR
buffer handles can alias. See the [language contract](language-spec.md),
[array semantics](arrays.md), and [buffer contract](rv32-buffer-contract.md).

TIR can also be created through the public IR API or parsed from textual `.tir`.
The source frontend and textual TIR parser converge on the same validation and
execution layers.

## Validation and reference execution

`TirValidator` checks instruction signatures, types, control-flow edges,
dominance, SSA definitions, and terminators, then returns a validated snapshot.
The interpreter executes validated TIR with checked arithmetic, traps, and
instruction, memory, and allocation budgets. `triad run` uses this interpreter;
a source `@target` annotation does not cause `run` to launch a machine simulator.

Backends consume validated TIR and reject unsupported lowered operations before
emission. A target limitation must not change source semantics or silently select
another backend.

## Backend routes

- **MacOS_ARM64:** the C11/Clang route handles a restricted scalar and typed-TIR
  buffer subset. NativeAOT handles richer programs, including floats, text,
  source arrays, and output. Both routes have host execution tests.
- **RV32I:** `@target(RV32I)` and the R2R compatibility harness share
  `Rv32Emitter`. The compatibility harness adds an interpreter oracle and runs
  generated RV32I input through the pinned RV32I-to-REBEL6 tools; its execution
  evidence is indirect and is not direct native REBEL6 execution.
- **Native REBEL6:** `NativeRebel6Backend` emits Workbench-ISA assembly directly.
  Assembly and encoding round trips are validated, but execution on the matching
  native simulator remains unverified.

The exact per-feature limits and evidence are maintained in the
[target capability matrix](targets.md#current-capability-matrix). Emission,
assembly acceptance, and execution are separate validation claims.