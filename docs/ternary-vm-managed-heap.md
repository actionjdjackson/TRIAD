# Managed heap phase 2 (experimental, opt-in)

Phase 1's standalone allocator now manages actual VM RAM in an explicitly
selected mode. Existing executables and default compiler output continue to use
the legacy bump-pointer ABI. `TernaryVmBackend.Compile(program, managedMemory: true)`
opts heap-using programs into managed mode with version-2 images. This is not
an automatic reclamation implementation; compiler-created allocations remain
live until machine disposal. Existing TIR semantics and budgets are unchanged.

## Address space

Reserve the stack first, then initialize a fixed heap range `[imageEnd, ceiling)`.
The ceiling must not exceed the current stack pointer. The stack may shrink or
grow above this ceiling, but cannot descend below it, even if part of the heap
is free. No dynamically resizable boundary is implemented. Managed memory is
zeroed on allocation and final release. Managed-mode LD/ST may access image
words (read-only), live heap words or active stack words; unallocated gaps trap.
Monitor descriptor accesses must begin at a live block base and fit inside that
block. These checks do not provide full object capability safety: arbitrary
assembly can forge pointers into other live blocks or mutate pinned payloads.
Address reuse can make a stale raw pointer readable again. Generation checks
protect retain/release, not ordinary LD/ST. No automatic releases are emitted
until compiler ownership analysis is ready.

## SYS 13 memory family (r5 selector)

| Selector | Inputs | Success outputs |
| --- | --- | --- |
| 2188 allocate | r0 positive word count | r0 address, r2 generation, r3 ceiling |
| 2189 retain | r0 address, r2 generation | unchanged |
| 2190 release | r0 address, r2 generation | unchanged |
| 2191 allocate pinned | r0 positive word count | r0 address, r2 generation, r3 ceiling |
| 2192 query | r0 metric index | r0 metric value |
| 2193 validate | none | unchanged |
| 2194 initialize | r0 exclusive heap ceiling | r3 ceiling |

All successful calls set r1=0; other registers are preserved except as listed.
Initialize exactly once, before legacy heap writes/allocations. Memory calls
before initialization and unknown selectors trap InvalidSystemCall. Invalid
ceiling or stale handle traps MemoryBounds; nonpositive allocation traps
InvalidAllocationSize; exhausted RAM traps MemoryLimitExceeded. Generation
identifiers are limited to the positive word range. Pinned retain/release
validate identity but do not change allocation state. The allocator is per VM
instance and survives Run instruction-limit suspensions.

Query metrics 0..11 respectively: capacity, live words, pinned words, free
words, largest free block, live blocks, free blocks, peak live words, allocations,
reclamations, reclaimed words, failed allocations. Values beyond the word range
trap ArithmeticOverflow. Requests larger than RAM are rejected before reaching
the allocator and do not increment its failure counter. Host diagnostic APIs
ManagedHeapDiagnostics and ManagedHeapBlocks expose immutable snapshots (null
statistics and empty blocks for legacy mode).

## Existing text/buffer paths

In managed mode, r3 on text and buffer monitor services means the fixed ceiling,
not a bump pointer; r7 in generated code retains this ceiling. Concatenation,
slicing and scalar formatting allocate via the managed allocator, return their
pointer in r0 and generation in r2, retain r3=ceiling. All legacy register
contracts and trap behavior remain unchanged when not initialized. The opt-in
compiler emits pinned allocation for lazy literal sites, managed allocation for
buffer allocation/copies, and routes dynamic text through the monitor. Existing
unsupported buffer operations remain unsupported. No ownership counts are
inserted for SSA aliases yet, and generated pointers do not carry generations.
Manual release is safe only when the caller tracks all aliases and generations.

## Next milestone

Add SSA lifetime/ownership analysis, generation propagation for references and
branch-edge copies, tests for aliasing and loop backedges, then automatic release.
Measure managed peak live words, reclamation counts and fragmentation separately
from instruction counts. Host-side metadata is not physical ternary RAM or a
hardware acceleration claim. No change to the instruction format is required;
older v2 interpreters reject the new selectors.

CLI opt-in: `ternaryvm compile source.triad -o program.tvm --managed-heap`.
The run command prints heap diagnostics to stderr in managed mode only.
`examples/ternary-vm/managed-heap-reuse.asm` explicitly allocates and releases
32 words 10,000 times, expecting peak live=32, final live=0, result=10000.
