# RV32I TIR buffer contract

**Status: base contract reviewed and approved on December 10, 2026.** The
project owner approved the configurable budget profile and proposed default:
`maxCells = 6,384`, `maxAllocations = 10,000`, combined maximum 16,384 words.
Insufficient stack/image space fails at startup with target memory-limit status
9. This contract governs issue #5's RV32I compatibility path and issue #6's
source-array lowering; it does not change interpreter semantics or authorize
direct native REBEL6 memory.

## Scope and supported values

The buffer element subset is `bool`, `trit`, and `ti<N>` for `1 <= N <= 19`.
These values have an exact signed 32-bit representation in the RV32I
compatibility backend. `bool` is 0 or 1; `trit` is -1, 0, or 1; `ti<N>` retains
its existing checked range. Source-array copy, concatenation, slicing, indexing,
count, push/pop, and snapshot iteration use this same element subset.

Allocation counts, load/store indices, and `mem.len` result types support
`ti<1..40>`, matching source-array semantics. Values in `ti<20..40>` are
represented by paired signed 32-bit stack words and support checked add,
subtract, negate, conversion, comparison, selection, and control-flow edge
copies needed by array lowering. Integer program return values remain limited
to `ti<1..19>`; other operations on wide values and widths above `ti<40>` are
rejected before assembly generation. Floats, text, and aggregate buffer
elements remain unsupported by this target path. Other backends and interpreter
support are unchanged.

## Handles and word layout

TIR continues to carry a statically typed `buf<T>` SSA handle. At runtime on the
RV32I path, the handle is the byte address of that buffer's length header:

```text
handle + 0             signed 32-bit element count
handle + 4             element 0, signed 32-bit word
handle + 4 * (i + 1)    element i, signed 32-bit word
```

The header and each element occupy one four-byte RV32I word. Values are not
packed ternary digits. Memory addresses are byte addresses; all words are
four-byte aligned. The header length is an element count, not a byte count.
The source/TIR buffer type carries element type; no runtime type tag is stored.
Handles cannot be fabricated from numeric source values.

Allocation reserves a unique header even for a zero-length buffer. Its handle
must be distinct from every other live or retained allocation in the run.
Loading or storing any element of a zero-length buffer traps out of bounds.
Passing a handle through a block parameter or `tselect3` copies the address,
not the cells; aliases see the same stores. Separate `mem.alloc` executions,
including repeated visits to one instruction in a loop, create independent
buffers.

## Reserved frame region

The proposed arena is 65,536 bytes (16,384 words) reserved from the incoming
stack pointer, independently of spill storage:

```text
new sp +     0 .. 2031    scalar and paired-wide spill frame
new sp +  2032 .. 2047    16 bytes of runtime control state
new sp +  2048 .. 67583   65,536-byte buffer arena
new sp + 67584            incoming sp
```

The total reservation is 67,584 bytes. Scalar spill slots use four bytes and
each `ti<20..40>` spill uses an adjacent low/high word pair; both remain within
the 2,032-byte spill region and are disjoint from buffer headers/cells and
runtime counters. The arena grows upward from `new sp + 2048`; it must not
overlap the image/data boundary or incoming stack. Entry setup checks the
available stack range before executing the program. Failure to reserve the
frame is a target resource failure, not a TIR allocation instruction.

The layout depends on the simulator-provided initial `sp`, ordinary RV32I
byte-addressed `lw`/`sw`, four-byte word alignment, and the image-end symbol.
It is a private backend representation, not a general ABI or a physical
address-space promise. The direct native REBEL6 backend is outside this issue.

## Allocation, bounds, and budgets

The interpreter contract remains authoritative: cells and allocations are
cumulative per run; there is no free or refund; each `mem.alloc` execution
charges one allocation even at length zero; buffers are zero initialized;
loads/stores and `mem.len` retain their existing observable results and traps.
Every TIR memory instruction consumes exactly one TIR execution step. Generated
initialization loops and address checks do not consume additional TIR steps.

To keep address arithmetic checked, allocation validates the signed count and
remaining logical/physical capacity before scaling by four or forming an end
address. It then reserves one header word plus `count` element words, zeroes all
elements, and publishes the handle. The safe arena condition is:

```text
allocated_cells + allocated_headers <= 16,384
```

Equivalently, a requested `count` must fit the remaining word capacity after
including its header. Counters are updated only after validation; a failed
allocation has no partially usable handle. An element address is formed only
after `0 <= index < length` has been established. `mem.len` checks that the
length fits its declared `ti<N>` result type before returning it.

The interpreter defaults (`maxCells = 1,000,000`, `maxAllocations = 10,000`)
exceed this target's physical capacity. A target therefore cannot silently
clamp these budgets and still claim equivalent behavior. The preferred policy
is a target budget profile supplied at compile/emission time, with
`maxCells + maxAllocations <= 16,384`; reject profiles outside that envelope
rather than silently reducing them. A provisional default that preserves the
interpreter's allocation-count default is `maxCells = 6,384` and
`maxAllocations = 10,000`. Profiles may choose a different split as long as
their combined maximum fits the arena.

At runtime, a dynamic allocation that exceeds its accepted profile traps with
status 9. The compatibility-test oracle must run the interpreter with that same
profile. Compile-time validation applies to the *profile*, not to individual
`mem.alloc` counts: counts are values evaluated at runtime, and rejecting a
large count in an untaken branch would change the interpreter's lazy execution
semantics. The general interpreter defaults remain unchanged. The emitter
exposes `maxCells` and `maxAllocations` through `R2RBackend.Emit` and
`Rebel6Rv32CompatBackend.Emit/Compile`; the compatibility oracle uses the same
profile. General programs with data-dependent or looped allocations cannot in
general be proven to fit at compile time.

## Traps and precedence

The preferred status mapping reuses the established interpreter/NativeAOT
memory-trap mapping:

| Status | Meaning |
|---:|---|
| 8 | Invalid allocation size (negative count) |
| 9 | Memory limit exceeded (logical budget or physical arena exhausted) |
| 10 | Index out of bounds |

`mem.len` overflow remains status 1, matching checked arithmetic overflow.
TIR execution-limit exhaustion remains status 2. Success remains status 0.
Failure to reserve the stack-relative frame because of the runtime image/stack
boundary fails at startup with status 9. This is a target resource failure,
not a source-level `mem.alloc` operation, and occurs before TIR steps begin.
Allocation checks the negative count first, then logical budgets, then physical
capacity; all budget/capacity failures use status 9. Loads/stores check bounds
before computing the element address or reading/writing a cell. The TIR step
limit is charged before executing each instruction, so exhaustion can precede
any memory trap from that instruction, as it does in the interpreter.

The interpreter currently distinguishes `InvalidAllocationSize`,
`MemoryLimitExceeded`, and `IndexOutOfBounds`; target status codes should
preserve that distinction. Host `Array.MaxLength` has no direct analogue on this
fixed arena and must not be used to change interpreter semantics.

## Alternatives considered

1. **Packed ternary digits.** Saves conceptual storage but requires new pack,
   alignment, extraction, and update semantics and does not match the current
   scalar RV32I representation. Deferred.
2. **One length word followed by one word per cell.** Selected for this
   proposal: simple bounds checks, exact typed scalar values, and straightforward
   aliasing. Costs one header word per allocation.
3. **Separate length table or descriptors.** Could reduce per-buffer headers
   or improve validation, but consumes a second allocation structure and adds
   indirection. Deferred.
4. **Heap in a fixed data section or simulator-defined absolute address.**
   Rejected for the first subset because the stack-relative arena preserves the
   simulator-provided stack convention and can be checked against image end.
5. **Static allocation-site reuse in loops.** Rejected because every dynamic
   allocation must be fresh and budgets are cumulative.
6. **Clamp interpreter budgets to fit the target.** Rejected because silent
   clamping changes execution behavior. Oversized configured profiles should be
   rejected explicitly; runtime allocations that exhaust accepted capacity
   should trap.

## Limits and implementation status

- The arena holds at most 16,384 combined header/cell words; spill-frame and
  control reservations are separate. Actual usable capacity can be lower if
  stack/image space is insufficient.
- No deallocation, resizing, float/text storage, direct native REBEL6 memory,
  pointer arithmetic, external ABI, or cross-run handles. Source-array
  copy/push/pop/slice are lowered by issue #6 on top of these TIR operations.
- Both RV32I program emission and the compatibility wrapper use the same memory
  lowering and accepted budget profile. Type rejection happens before
  assembly generation.
- The runtime tracks the arena cursor and remaining cells/allocations in state
  disjoint from scalar and paired-wide spill slots.
- The lowering covers `mem.alloc`, `mem.len`, `mem.load`, side-effect-only
  `mem.store`, and source-array `mem.copy`, `mem.concat`, and `mem.slice`;
  preserves one-step charging, aliasing, fresh loop allocations, and trap order.
- Cover zero initialization, signed extrema, distinct zero-length allocations,
  aliases through block parameters and selection, negative/upper-bound indices,
  `mem.len` overflow, repeated loop allocation, budget edges, stack/image
  collision, high register pressure, and cleanup/status behavior.
- Differentially compare values and trap status against the TIR interpreter on
  both simulators. Test program and compatibility-wrapper paths, then run the
  pinned automated backend validation. Do not claim REBEL6 native execution.

## Experiment evidence

The untracked `tools/backend/check_buffer_contract.py` is a handwritten
assembly experiment, not production TIR lowering. It exercises addressing,
headers, initialization, signed values, aliases, independent/repeated
allocations, budget edges, bounds, and the final arena word, then verifies that
a corrupted oracle fails. Reproduce from the repository root with:

```sh
python3 tools/backend/check_buffer_contract.py \
  --simulator "$TRIAD_R2R_SIMULATOR"
```

On December 10, 2026 it passed 24 cases on both RV32I and REBEL6, rejected the
corrupted oracle, and rejected four invalid budget profiles. It used simulator
source revision `b83a384804da7fd30cb35410a6a7a9adeec8a78a`; the tested simulator
binary SHA-256 was
`7fc8b77ba79741f95c4a01c3060aa1821156d08a2292683bda006ac86810930e`.
The report is in ignored `TestResults/buffer-contract/report.json`. The harness
requires the caller to build the simulator binary from the pinned source; the
hash identifies the tested binary but does not independently prove its build
provenance.

The experiments support the address scaling, word alignment, image/stack
separation, spill disjointness, boundary, and dual-simulator assumptions for
the tested layouts. They do not prove every possible stack size, implement TIR
instructions, validate dynamic source/TIR behavior, or establish native REBEL6
memory execution.

## Decision record

The approved profile is configurable at compile/emission time through
`R2RBackend.Emit` and `Rebel6Rv32CompatBackend.Emit/Compile`, and must satisfy
`maxCells + maxAllocations <= 16,384`; invalid profiles are rejected, never
silently clamped. The default profile is 6,384 cells and 10,000 allocations.
The profile is also passed to the compatibility wrapper's interpreter oracle.
Dynamic allocations that exceed an accepted profile trap at runtime with
status 9. Stack/image collision during frame reservation also fails with
status 9 before execution.

These decisions close the design dependency for issue #5. The issue remains
open until its implementation, regression coverage, and dual-simulator
validation satisfy its own acceptance criteria.
