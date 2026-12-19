# E3A — Growing protected arrays without invalidating aliases

**Design and baseline tests only.** E2 remains the executable contract.
This proposal covers single-threaded expanded v5 and the TIR interpreter.
It adds no source syntax and enables no new syscall in E3A.

## Decision

Keep the packed identifier and generation stable. Change the extent behind
the existing entry in `ExpandedVmHandleAllocator.live`. Every register,
stack home and block argument holding the handle then resolves to the new
storage on its next access. The interpreter keeps the same RuntimeBuffer
object and replaces its Cells backing array. A prior mem.copy owns a
different object and handle, so its contents and capacity remain independent.

For example, let x and y name a growable array with length 3 and capacity 3,
and let z be a copy. Reserving 9 through x leaves both x and y at (3, 9).
An in-place push of 42 through y makes x[3] equal 42. The copy stays at
(3, 3). After the final HFREE, both original aliases are stale. Growth
never consumes an identifier, advances a generation or retires a slot.

The first implementation uses a separate contiguous destination while
keeping the source live. This gives deterministic failure behavior at the
cost of temporary space. Adjacent extension and shrink are separate work.

## E3B interface

The R4 operation `mem.reserve %buffer,%minimum` has no result. Evaluate the integer minimum
once. Admit the same proven single-word count forms as allocation on v5.
Reject unsupported backends and widths before emission, even in dead blocks.
Use the existing scalar array subset. Treat reserve as a mutating use in
validation, liveness and reclamation. It publishes no new reference. Release
an eligible last-use handle only after success. Block-carried aliases retain
the current conservative treatment.

E3B-R3 implements SYS 13 selector **3651** (HRESERVE) in expanded v5.
Selector 3650 stays invalid as
required by ExpandedVmHeapServiceTests and ExpandedVmMemoryIsolationTests.
Versions 1–4 and selectors 3646–3649 retain their meanings.

| Register | Input | Success |
| --- | --- | --- |
| r0 | Packed handle | Same bits |
| r2 | Signed minimum capacity | Preserved |
| r3 | Expected positive scalar type tag | Preserved |
| r5 | 3651 | Preserved |
| r1 | Ignored | Zero |

Preserve other registers. Advance PC once on success. Charge one attempted
VM step. On a guest fault retain the faulting PC and input registers, record
the terminal trap, and leave all heap state unchanged. One VM step may
include substantial host work. Count that work separately in E3D.

### Validation in order

1. Resolve the live handle and generation. A stale, null or invalid handle
   traps MemoryBounds. Reject extents shorter than three words with
   InvalidAllocationSize before reading any header.
2. Require an expected tag in 1..29 and a stored tag equal to that value
   or its negative. Otherwise trap BufferTypeMismatch. The sign is policy.
   Raw HSTORE can change header data, so this is not a security boundary.
3. Check signed length and capacity against the actual allocation size.
   Require `0 <= length <= capacity == words - 3`. Reject inconsistent
   sizes or a negative request with InvalidAllocationSize.
4. A minimum at or below capacity succeeds without allocating, including
   for fixed arrays. A higher minimum on a fixed array traps IndexOutOfBounds.
5. Compare a growable request with LogicalWords minus three before adding
   the header or narrowing to a host index. An oversized request, insufficient
   contiguous logical space or insufficient frames traps MemoryLimitExceeded.
   Otherwise reserve exactly the requested capacity. Preserve length and tag.

The interpreter applies the same logical rules with its own resource limits.
Charge the old and new capacities together during replacement. After success
charge only the new capacity for this object. Do not count backing storage
as a second buffer identity. Keep the existing retention policy for other
objects. Check against host array bounds before converting an integer.

## Transaction and sparse copying

Use a private pending extent inside the handle allocator. Keep this operation
synchronous, without guest callbacks or VM step boundaries. No raw address
or staging handle escapes to guest code.

1. Ask ExpandedVmLogicalAllocator for a first-fit extent of minimum + 3
   words. Keep the source entry and ExpandedVmHeap.sizes unchanged. Track
   pending words in peak measurements. A failed reservation leaves no entry.
2. Preflight physical demand before mapping or writing. Count distinct
   destination pages for all three header stores and each nonzero live
   payload store, excluding pages already resident. Use absolute destination
   addresses since the source and destination can have different alignment.
   Iterate the source by page, skipping nonresident spans and comparing
   resident words to numeric zero. Restrict each span to the live payload.
   Never read spare slots. Stop if the count exceeds FreeFrames, release
   the pending logical extent and trap. Do not count source frames as free.
3. On success, add destination page owners before removing any old owner.
   Map only previously unowned pages. Write the three header words and
   repeat the same sparse traversal for the payload. Demand-zero storage
   and clearing of released subranges guarantee zero in skipped cells.
   A second pass avoids a host buffer proportional to virtual capacity.
   In this single-threaded model every guest-fallible operation must be
   checked before the first write. An unexpected frame failure here is
   an implementation invariant violation. Host process failure is outside
   the guest fault contract.
4. Commit the new address and word count to the existing live entry and
   update sizes for the same packed handle. Detach the old range using
   its saved address and size. Factor range cleanup out of heap Release.
   Do not call handle Release or resolve the old range via the updated
   handle. Clear only the old subrange on shared resident pages and unmap
   last-owner pages. Return the old logical extent and update counters.
5. At return, LiveCount is unchanged, LiveWords increases by the capacity
   delta, and image + stack + heap + free frames equals FrameCount.
   Account for shared pages once. On a rejected request compare all counts,
   table entries, generations, payload and allocator partition with entry.

### Why ordinary allocation and release are insufficient

ExpandedVmGrowthBaselineTests exercises three E2 behaviors.

| Case | Consequence |
| --- | --- |
| One available identifier, then release and reuse | The replacement gets a new generation. An existing alias is stale. |
| A neighbor owns 730 words but touches only its first page | A staged store on page two followed by ordinary release leaves that page resident. Checking only LiveWords misses the frame change. |
| A 27-word arena with two eight-word holes | Sixteen free words cannot satisfy a nine-word contiguous replacement. Releasing the blocker coalesces the holes. |

## E3C and E3D

Keep mem.push.inplace bounded. A future growing push first checks for spare
space, then rejects a full fixed array or requests growth for a full
growable array. For capacity zero start at one. Otherwise use checked wide
arithmetic for ceil(3c/2), 2c or 3c. Clamp to the architectural maximum and
require room for length + 1. Never wrap. Reserve and append are distinct
operations. A later failed payload write can leave a larger capacity but
must preserve the prior length and live values. A stronger all-or-nothing
push would require preflighting the appended write in the same transaction.

Compare identical workloads for each factor. Include empty starts, long
append runs, alternating pop/push, many small arrays, page crossings,
fragmented heaps and constrained frame pools. Record final checksum,
successful pushes, failed requests, relocations, live cells examined,
nonzero cells written, peak logical words including staging, peak resident
frames before source release, unused capacity, VM steps and host time.
Report failing workloads separately. Select no default until measured.

## E3B acceptance tests

- Verify the alias example above, cyclic block transfers, copy isolation,
  reserve after pop, final release and stale-handle rejection. Repeat with
  one identifier at its last valid generation.
- Exercise zero capacity, exact fits, smaller requests, fixed growth,
  invalid tags, forged header sizes, negative and oversized counts.
- Force source and destination to share a page and cross a 729-word
  boundary at different offsets. Include untouched pages, dirty spare
  cells after pop, a header split across pages and a live neighbor.
- Test exact frame budget and one frame short. On failure check registers,
  PC, step count, payload, free frames, mappings, table entries and future
  first-fit allocation. Validate the logical partition after each operation.
- Compare TIR and v5 results with ample resources, with reclamation on and
  off. Verify legacy rejection, unknown selectors and machine isolation.

## E3B-R1 implementation checkpoint

The internal `ExpandedVmHandleAllocator.TryRelocateForGrowth` primitive
implements the logical reservation and commit described above. Its sizes
are total words including any headers. A caller must handle no-op reserve
requests before invoking it. It rejects stale handles and non-growth sizes
before staging and returns false if first-fit cannot reserve a destination.

During synchronous preparation, Resolve still sees the source, LiveCount
counts handles and LiveWords includes both extents. Nested allocation,
release and relocation on this allocator are prohibited. A false return
or exception discards the pending range. Exceptions propagate. Success
redirects the original handle and releases its old logical range. Neither
path consumes a generation or requires an unused identifier.

Only logical metadata is covered. The preparation function is internal
host code and must leave its own state unchanged on failure. R2 must
preflight frame demand and perform all fallible checks before writing.
Capture the source range from the plan for later page cleanup. After a
successful return update heap size metadata and detach the saved range
before allowing another allocation or guest instruction. Do not release
the relocated handle. R1 has no guest-visible instruction, payload copy
or page mapping changes.

## E3B-R2 heap relocation

The internal ExpandedVmHeap.ReserveArray method accepts a decoded handle,
a signed minimum capacity and an expected positive scalar tag. It returns
null for success or a guest trap reason for rejection. R3 exposes the method to guest assembly. TIR lowering remains pending.

The heap validates the original header and reserves a disjoint logical
range through R1. ArrayWrites enumerates the three header stores followed
by nonzero live payload stores in ascending destination order. The first
pass counts each missing frame once, including split headers and shared
nonresident pages. A shortage rejects the pending extent before mapping
or writing. The second pass attaches destination page owners and performs
the same stores. Source and destination may share a page, but their word
ranges cannot overlap. After commit, the saved source span is detached
without releasing the handle. Existing aliases keep their generation.

The scan skips nonresident source pages and excludes spare cells even
when they contain old payload. Auxiliary traversal storage is constant.
Page ownership and mapping metadata still scale with reserved pages.
The guarantee covers modeled guest failures in the single-threaded VM.
Host allocation failures and internal invariant violations are outside it.

## E3B-R4 integration

The TIR interpreter and expanded v5 compiler accept `mem.reserve %buffer,%minimum`.
The effect has no SSA result; aliases retain identity. The interpreter checks
replacement storage against the cell budget before allocating and refunds the
old capacity only after success. Other allocations remain retained. Expanded
v5 emits HRESERVE with the positive scalar tag; local last-use reclamation
follows the successful service. Other backends reject reserve before emission.
No source-language syntax or automatic growth is introduced here.

## C4C adaptive growth proposal

[Adaptive integer push](ternary-vm-v5-adaptive-push.md) proposes an opt-in
transaction for resource-dependent growth. The executable reserve and
bounded push contracts above remain unchanged.

## C4H-C — float reserve

The [float array growth extension](ternary-vm-v5-float-growth.md)
admits expected tags 30 and 31 in HRESERVE. All relocation geometry,
word-based copying, failure ordering and register rules are unchanged.
