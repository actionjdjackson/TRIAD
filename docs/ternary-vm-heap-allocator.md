# Experimental non-moving heap allocator, phase 1

This is a standalone research component in TernaryVm.Core; it is not yet the
VM allocation ABI and changes no TIR or language semantics. In particular,
MEMORY.md's cumulative reference-interpreter budgets remain unchanged.

The allocator owns metadata for a fixed half-open word-address range within
4096-word VM RAM, not the actual payload. A block partitions that range with
no gaps or overlap. First-fit selects the lowest suitable free block; split
on allocation, coalesce adjacent free blocks on final release. Empty arenas
are valid. Allocation size must be positive (empty strings/arrays still need
positive descriptor storage). No moving or resizing, no implicit collection.

Logical state is a balanced trit: -1 free, 0 managed, +1 pinned. A managed
block starts with one owning reference. Retain increments and Release decrements;
zero reclaims. Pinned blocks have zero reference count, Retain and Release are
no-ops and they survive for allocator lifetime. Every handle carries address
and a monotonic generation local to this allocator. Callers must not transfer
handles between allocators. Stale/invalid handles throw InvalidOperationException;
invalid sizes throw ArgumentOutOfRangeException. Exhaustion or fragmentation
returns false and changes only the failed allocation counter. Generation and
reference counters are checked host integers. Single threaded only. This is a
host API, not a guest security boundary or protection against forged handles.

Metadata uses host objects and integers; state values fit one trit but are not
physically packed, and no per-block guest RAM overhead is charged. Payload
initialization and clearing remain the future VM adapter's responsibility.
Diagnostics report occupied/free words, pinned words, block counts, largest
free extent, peak live words, lifetime allocations, reclaimed blocks/words,
and failed allocations. External fragmentation can be derived as
1 - largestFreeBlock/freeWords when freeWords > 0. Invariant checker is an
explicit debugging tool; first-fit and handle lookup are linear in block count.

## Integration gates

Do not mix this allocator with existing bump-pointer allocation until all
allocation paths, descriptor bounds and stack collision checks share a single
authority. Future adapter must zero reused payloads, validate allocation
provenance, protect pinned constants and prevent stale guest pointers from
accessing reused blocks. A host generation handle alone does not solve stale
raw VM addresses. Dynamic stack movement requires coordinated heap bounds.
Compiler lifetime insertion must handle aliases, SSA block arguments, loop
backedges and edge copies (retain new values before releasing old ones), plus
string-valued array cells when supported. Cycles are not addressed; current
immutable strings have no child references. Preserve observable trap/budget
behavior or explicitly version the contract. Do not enable automatic GC or
release until differential tests cover these cases.

Research: evaluate packed state maps and parallel first-free-run detection
against this reference. Do not infer hardware speed or energy improvements
from host execution time alone.

Validation: TernaryHeapAllocatorTests includes first-fit splitting/coalescing,
fragmentation, aliases, pinning, stale handles, invalid sizes, 10,000 temporary
allocation iterations and a seeded 10,000-operation independent cell oracle.
Run `dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~TernaryHeapAllocatorTests`
and the full solution regression suite. No existing VM paths are changed.

## Phase 2 integration

See [managed heap](ternary-vm-managed-heap.md) for opt-in VM integration and memory services.
