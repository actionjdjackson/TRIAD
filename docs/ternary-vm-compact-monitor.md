# Compact heap monitor (Phase 3E.2)

The one-word handle codec from Phase 3E.1 is now available through SYS 13.
Existing images and selectors 2188–2195 retain their legacy ABI. No image
format or instruction encoding changes are required. The compiler does not
emit compact services yet.

## ABI

Set r5 to the selector and execute SYS 13. On success r1 becomes zero;
registers not listed as outputs are preserved. The compact handle is the
centered-residue 27-trit representation, not a raw RAM address.

| Selector | Operation | Inputs | Outputs (besides r1) |
|---|---|---|---|
| 2202 | Compact heap init | r0 exclusive heap ceiling | r3 ceiling |
| 2196 | Allocate managed | r0 positive word count | r0 handle, r3 ceiling |
| 2197 | Retain | r0 handle | none |
| 2198 | Release | r0 handle | none |
| 2199 | Replace owner slot | r0 incoming handle, r1 mode, r4 SP-relative offset | memory slot |
| 2200 | Allocate pinned | r0 positive word count | r0 handle, r3 ceiling |
| 2201 | Decode live handle | r0 handle | r0 address, r2 generation |
| 2203 | Encode live handle | r0 address, r2 generation | r0 handle |

Reserve stack before initialization (as with 2194). Init is one-shot and
cannot follow legacy heap writes. The compact services require 2202, not
2194. Legacy allocation and text services still work in compact mode; their
results use the old register ABI and can be converted by 2203. Both bridge
operations validate allocation identity and do not change reference counts.
Null is exactly zero; retain/release of null are no-ops. Pinned handles use
the allocator's existing retain/release no-op semantics.

Slot replacement validates both handles before changing ownership. Mode 0
transfers a separately owned incoming handle; mode 1 retains a borrowed
incoming handle before releasing the old slot owner. Mode 0 self-replacement
with only one managed owner traps instead of installing a stale handle.
With multiple owners the caller must still supply a real transferable owner;
reference counts cannot prove which individual slot owns it. Mode 1 permits
self-replacement. A reclaimed payload is zeroed. A slot is one stack word,
including the last word of RAM. The operation is indivisible at the VM
instruction/suspension boundary, not a hardware atomicity guarantee.

Malformed or stale handles trap MemoryBounds, invalid mode or missing compact
init traps InvalidSystemCall, invalid slot traps StackBounds. Invalid sizes
and ordinary capacity exhaustion retain existing trap behavior.

## Generation policy

In compact mode all allocation paths go through the same preflight bound in
TryManagedAllocate. The default limit is 3^19 - 1. The allocator's existing
invariant equates its generation counter to successful allocations. The
limit is checked before any heap allocation, payload clearing, or accounting
mutation, including pinned allocation and legacy text allocation. Exhaustion
traps HeapGenerationExhausted, and never wraps. A host may pass a smaller
compactGenerationLimit to the VM constructor for testing or a stricter policy;
it does not affect legacy mode. The limit is fixed for a VM instance and
survives suspended execution. It is not serialized into the executable.

## Scope

No compiler slot changes, no compact text/buffer access services, no full
provenance protection for raw address accesses, no trap-time unwinding.
Decoding a live handle does not grant an enduring guarantee for later raw
accesses. The monitor uses the existing host-side allocator and codec.
A VM instruction count is not a measurement of host or physical hardware
execution time.
