# RV32I compatibility stack and register spills

The shared RV32I emitter uses a compiler-owned, downward-growing stack frame when register allocation cannot keep all live scalar values in registers. This applies to program RV32I emission and the RV32I-to-REBEL6 compatibility harness.

## Stack convention

- Use the simulator-provided initial `sp`; never hard-code a memory address.
- For scalar-only programs, reserve the spill frame rounded up to 16 bytes with
  `addi sp, sp, -frame`.
- Each spilled scalar has a distinct four-byte word slot, accessed with RV32I `sw` and `lw` at nonnegative offsets from the adjusted `sp`. Signed scalar values retain their integer representation; these are not packed ternary digits.
- Limit spill storage to 2,032 bytes (508 slots), with offsets at most 2,028.
  Spill-only allocation and release fit signed 12-bit immediates.
- Release the frame exactly once at the common exit, before result/status handling, including arithmetic traps and execution-limit exits.
- Keep `ra` untouched. No frame pointer, nested calls, recursion, callee-saved register contract, general-purpose heap, or external-function ABI is provided.

Programs using TIR buffers reserve a larger 67,584-byte frame with scalar and
paired-wide spills at offsets 0–2,031, runtime state at 2,032–2,047, and the
bounded buffer arena at 2,048–67,583. The arena layout, budgets, and startup
image check are specified in the [RV32I buffer contract](rv32-buffer-contract.md).
The larger reservation is released at the same common exit, including memory
traps. `ti<20..40>` values used by source-array counts and indices occupy
low/high stack-word pairs and share the 2,032-byte spill region without
overlapping scalar spills.

The translator preserves word load/store offsets. Its REBEL6 simulator initializes `sp` differently from RV32I; this convention preserves the incoming alignment rather than promising binary 16-byte absolute alignment on REBEL6. The frame size is a multiple of 16 on both paths.

## Allocation and edge copies

First attempt the existing deterministic register coloring without spills, preserving small-program output. If it runs out of registers, retry with x5–x9 reserved: x5–x8 reload up to four distinct spilled operands, and x9 receives a spilled result. Other values stay in the remaining allocation registers; uncolorable values get individual stack slots. Buffer and paired-wide lowering reserve t0–t2 as scratch; memory programs also reserve a5 to preserve a0 across helpers. Helper scratch registers remain reserved, including x26/x27 for tritwise binary operations.

Each instruction reloads its spilled operands before execution and stores its result afterward. Branch edges use simultaneous copies across register and stack locations: t5 breaks cycles and t6 transfers memory values. This supports register/stack cycles, repeated sources, and repeated loop visits. Spill traffic does not consume TIR execution steps; source instructions and terminators still do.

This is deterministic greedy spilling, without spill-cost optimization, rematerialization, or slot reuse. Programs exceeding the frame or existing image bounds fail explicitly before execution.

## Coverage and scope

Tests exercise adjacent slots, signed 32-bit extremes, the far end of the maximum frame, stack restoration, scalar helpers under pressure, traps, budget exhaustion, and 24-parameter loop rotations across register/stack locations. The integration harness runs the same assembly on both upstream simulators and compares against the TIR interpreter; it also checks that spilled programs restore their incoming stack pointer.

Direct native REBEL6 emission still rejects register exhaustion. RV32I source
arrays of bool, trit, and `ti<1..19>` use the separate typed buffer arena;
`ti<20..40>` counts and indices use paired spill words. Printing, strings,
float arrays, and other unsupported buffer element types remain unsupported on
the RV32I path.

Earlier validation snapshot: 855 Release tests passed with no skips, and the
integration test passed 873 cases through both unmodified simulators while
rejecting a deliberately corrupted oracle. The latest full-suite result is
859 tests with no failures or skips, including the simulator test with
`TRIAD_R2R_SIMULATOR` configured; see [RV32I consolidation](rv32-consolidation.md).
The earlier reports remain in each test project's ignored
`TestResults/stack-spills-full_*.trx` files.
