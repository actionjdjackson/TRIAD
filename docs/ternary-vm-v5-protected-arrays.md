# M1D-F3C-A — Proposed protected scalar array contract

Design checkpoint only. Baseline: F3B verified, 1484 passing tests, one existing skip; historical corpus 101 matching executable pairs. This document extends the F2 target contract, not the instruction set. Versions 1–4 and default target selection remain unchanged.

## Representation

A validated `buf<T>` reference occupies one 27-trit word containing the existing packed allocation handle. T is initially ti<1..27>, trit or bool. Each element occupies one full word, with its existing scalar value encoding (bool 0 or 1). No nested buffers, text, float, packed elements, array entry arguments or array returns in this stage.

One allocation contains length at offset 0, capacity at offset 1, and signed type tag at offset 2, with element i at offset i+3. Proposed tags: integer width 1..27, trit 28, bool 29; positive tags designate growable arrays and negative tags designate fixed-capacity arrays; zero is invalid. Absolute tags 30–80 are reserved for floating-point formats as specified below; C4I-A later assigns 81 to char. Type and capacity policy are immutable; length and capacity may change only through validated array operations. The tag is a representation invariant, not a security boundary: raw guest assembly can write header words through HSTORE. No new capability or hardware type enforcement is claimed. Compiler-generated access uses only SYS 13 heap calls, never raw heap addresses.

For initial length n and capacity c, validate 0 <= n <= c; apply the following count checks to c. validate c >= 0 and c <= LogicalWords-3 before adding 3; negative count traps InvalidAllocationSize, count exceeding architectural capacity traps MemoryLimitExceeded. Actual available contiguous space and handle slots are checked by HALLOC. Zero-length arrays allocate three words and have distinct identities. Initialize header with HSTORE; payload remains demand-zero, without a loop of zero stores. Header writes consume physical capacity. A failure after successful HALLOC is terminal, and may leave a partially initialized allocation; do not claim multi-instruction atomicity. Do not publish the destination reference before initialization succeeds.

## Lowering and checks

Use existing validated AllocOp, LengthOp, LoadOp, StoreOp and BufferCopyOp. F3C-B implements alloc/len, C implements indexed load/store, D implements copy and lifetime policy. Concat and slice (source push/pop) remain rejected until separately implemented and tested. All unsupported operations, including unreachable ones, must be rejected before image publication.

Use r5 selector 3646 HALLOC (r0 count/result), 3647 HFREE (r0 handle), 3648 HLOAD (r0 handle, r2 offset, r3 result), 3649 HSTORE (r0 handle, r2 offset, r3 value). r1 becomes zero on success. Preserve live compiler values across these clobbers using stack homes. Load length before indexing; compare signed index against zero and length before computing offset. Invalid index traps IndexOutOfBounds, including empty arrays. Header reads must resolve a live handle; stale handles fault MemoryBounds. Validated TIR supplies element type; compare absolute tag before element access (reject invalid signed tags), mismatch traps BufferTypeMismatch. Length conversion must preserve checked result-width semantics. Bounds checks must not narrow or wrap input values.

Source uses ti<40> for count and index constants and mem.len. Initially admit only proven word-representable ti<40> constants and length results, and explicitly audited checked conversions whose mathematical result fits a word. Reject general wide arithmetic, wide block parameters, wide returns and unproven conversions. Do not silently redefine ti<40> as ti<27>. Source forms requiring unsupported wide operations remain rejected. Add acceptance and rejection tests before broadening this rule.

## Value semantics and lifetime

TIR block argument transfers alias the same buffer; simultaneous copies preserve identity and cyclic edge behavior. Source array assignments already emit mem.copy; preserve this explicit deep copy, including zero length, rather than copying only the handle. Copy reads source cells and writes destination cells, with distinct allocations and no mutation of source. Initial copy may materialize zero pages; sparse-copy optimization is deferred. Failure during copy is terminal and may leave an unpublished partial allocation.

First implementation retains allocations until run end, matching the TIR interpreter's retention policy. Do not free a handle merely because an SSA name is overwritten or goes out of scope. F3C-D must design and verify alias-aware reclamation before enabling HFREE in compiled code; block transfers, loops, copies and last-use analysis must be covered. If early reclamation is introduced, document differences in allocation-budget behavior explicitly. No refcount header is reserved in this layout; a later ownership scheme may use compiler metadata or require an explicit ABI revision. Machine disposal ends all lifetimes; HALT does not itself imply zero live heap allocations.

## Resource and fault contract

TIR interpreter defaults (one million cells, ten thousand allocations) differ from architectural logical space, physical frames and handle capacity. Header words are not TIR cells. F3C does not claim resource-limit equivalence; compare semantic results under sufficient capacity, and separately verify target-specific exhaustion. TIR instruction budgets count original TIR operations; internal lowering loops and heap calls consume VM steps, not extra TIR instructions. Preserve existing budget ordering. Each heap syscall is fault-atomic under M1D, not the entire lowered array operation. No swap, process isolation, recovery handler or guest page-table API.

## Acceptance gates

- B: zero/one/large sparse allocations, header/tag, demand-zero payload, negative and excessive count, narrow length overflow, source ti<40> constants/length and rejection of unsupported wide values.
- C: first/last element, negative and length index, empty array, page crossings (indices 725/726 for page-aligned allocation), signed min/max, bool/trit, stale handle and type mismatch in low-level fixtures, no raw heap LD/ST.
- D: independent source copies, TIR aliasing, simultaneous block transfers, loops, zero-length copy, copy failure, lifetime/reclamation contract and stale handle tests. Retention remains default until safe reclamation is verified.
- E: shared-page isolation, header and payload pressure, sparse reads, failed first writes, independent machines, instruction-budget interruption, frame accounting and no claim of operation-level rollback.
- F: differential TIR/legacy/v5 where supported; source and direct TIR, explicit v5 CLI, historical legacy executable comparisons, full Release regression. Record resource-limit differences and unsupported fixtures. No performance or physical hardware claims.

Open decisions: reclamation strategy, growth policy measurement, packed element representation, wide arithmetic and any guest-enforced header protection. These require separate review; this proposal does not change runtime behavior.

## Approved language direction and staged implementation

[ARRAY-CAP1](array-cap1.md) implements name-first literal declarations
in the source compiler and interpreter. Use `.count` for length.

```triad
let capacity: ti<12> = 50;
var values: float[capacity] = [1.25, 2.5, 3.75];
var other: float[50] = [1.5, 2.8, 3.9, 4.5];
var more: float[] = [1.0, 1.5, 2.0];
var fixedValues: float[15!] = [1.0, 2.0, 3.0];
var samples: float[15=] = [];
print(values.count);      // 3
print(values.capacity);   // 50
print(samples.count);     // 15
```

The following paragraphs preserve historical design goals. Type-first
declarations, `.len`, `.clear()` and `.shrink()` are outside CAP1.
[ARRAY-CAP2](array-cap2.md) uses a full fixed-capacity allocation
and compiler-generated checks against shortening it in expanded VM code.

`var` permits mutation and reassignment; `let` prohibits both, including scalar element mutation. Support type-first, name-first and inferred declarations. Empty brackets infer capacity from initializer length. A capacity expression is evaluated once, checked as an integer without narrowing, and must be at least the initializer length. A terminal `!` inside brackets selects fixed capacity, not fixed length; it is not a unary operator applied to the capacity expression. Parser work must preserve existing syntax and resolve any ambiguity with existing operators. Capacity is an allocation property, not a distinct element type. Fixed policy must survive value copies and reassignment into fixed declarations; incompatible capacity/policy assignments must be rejected rather than silently relaxing the constraint. Exact assignment conversion rules require frontend design tests.

Header invariant: 0 <= length <= capacity; allocated words = capacity + 3. Signed tag magnitude identifies element type, sign identifies fixed versus growable policy. Existing alloc(n) lowers to length = capacity = n, positive tag. Existing TIR operations retain their semantics; explicit capacity and policy require versioned or backward-compatible TIR extensions before frontend lowering. Do not reinterpret legacy syntax or executable versions 1–4. `.len` and `.capacity` are read-only. Indexing is bounded by length, not capacity.

`push` appends, growing only growable arrays when full; fixed arrays trap on overflow. `pop` returns the last element and decrements length without shrinking capacity; empty pop traps. `clear` resets length, retaining capacity. `reserve(n)` ensures at least n capacity; fixed arrays reject requests above capacity. `shrink()` reduces growable capacity to length; fixed arrays reject capacity-changing requests. `concat` and `slice(start,end)` return independent growable arrays with capacity equal to result length; slice uses a half-open interval and checked bounds. Source copies preserve independent values and capacity policy. Spare cells are not readable through normal indexing; newly exposed cells must be initialized before publishing length. Reallocation must preserve the original array until the replacement is complete. Alias-aware handle relocation or an explicit indirection scheme must be designed before enabling resizing; do not free a still-aliased handle. Terminal VM faults are not recoverable exceptions. Tripling is a provisional growth policy to benchmark against 1.5x and 2x; checked arithmetic and architectural limits take precedence.

Floating-point roadmap: `float` aliases tf<18,9>; `floatp` aliases tf<21,6>; `floatr` aliases tf<15,12>. Reserve absolute tags 30,31,32 respectively, 33–56 for other single-word formats, 57–80 for future float extensions. Aliases and equivalent explicit formats share identity. Validate supported format parameters against the existing float implementation before assigning remaining tags. Contextually convert initializer literals with existing checked conversion/rounding rules. Scalar floating point and float arrays are required later milestones, not supported by F3C-B. Multiword formats require a separately reviewed layout. F3D must include concat, slice, push, pop, capacity management, fixed policy, scalar float and float arrays; F4 must verify all these features end to end. No claim of current implementation.

### D3 initial reclamation analysis

`ProtectedArrayLifetimeAnalysis` builds on the existing SSA ownership/liveness report. It reports instruction-local release candidates for scalar `mem.alloc` and `mem.copy` results, including unused results. It conservatively retains references transferred through block arguments, live across terminators, or involved in potential alias creation. A local allocation in a loop can be eligible only if its reference does not survive the iteration. A candidate is an instruction index after successful completion, not a release instruction. No code generation or allocation-budget behavior changes in D3. D4 must separately verify handle availability, register preservation, fault behavior and opt-in policy before emitting HFREE. Reference counting, region allocation and tracing remain possible future policies; none is required by the array ABI.

### Experimental static reclamation (F3C-D4)

Expanded v5 defaults to retention. The backend option `expandedStaticReclamation: true`
(or CLI `--expanded-v5 --expanded-static-reclamation`) emits HFREE after the
instruction result has been stored, for locally proven candidates from
`ProtectedArrayLifetimeAnalysis`. R4D3-fix1 extends candidates to direct cross-block scalar array uses involving
reservation, when no handle is transferred or aliased and exactly one instruction
is a proven last use. Paths bypassing that instruction may retain the allocation.
Other cross-block and uncertain references remain retained. No array header or instruction encoding changes are required.
Reclamation adds VM instructions but does not consume additional TIR steps.
Allocation failures and machine-step exhaustion may differ between policies;
terminal traps do not guarantee cleanup. This is not a general garbage collector.

### E1 explicit capacity in textual TIR and expanded v5

The TIR interpreter and expanded v5 accept these additional operations.

```tir
func @f() -> ti<27> {
entry:
    %n: ti<27> = const 5
    %c: ti<12> = const 15
    %a: buf<ti<27>> = mem.alloc.fixed %n,%c
    %b: buf<ti<27>> = mem.alloc.capacity %n,%c
    %l: ti<27> = mem.len %a
    %k: ti<27> = mem.capacity %b
    %r: ti<27> = tadd.checked %l,%k
    ret %r
}
```

Both arrays start with five zero elements and room for fifteen. The result is 20.
The first allocation has a fixed capacity and the second carries the growable policy.
The original one-operand `mem.alloc` still creates a growable buffer with equal
length and capacity. Legacy VM targets reject the three new operations.

Lengths and capacities must be integers. Negative sizes or length above capacity
trap with InvalidAllocationSize before allocation. Capacity determines the
interpreter cell charge and the v5 logical reservation. The VM checks the
architectural maximum before adding the header. The capacity query checks the
destination integer width. Indexed access still requires an index below length.
A copy preserves both sizes and policy and copies only live elements.
Interpreter print, slice and concat use logical lengths. Slice and concat
produce growable results with capacity equal to the result length.

E1 exposes no length or capacity setter. No operation in this subset can
resize either array. Future push and reserve operations must enforce the
fixed limit before any growth. TRIAD declaration syntax, float arrays and
expanded-v5 concat and slice lowering remain separate work.

### E2 bounded push and pop

Textual TIR now supports two in-place operations in the interpreter and
expanded v5. This example returns 42 and leaves an empty fixed buffer
with capacity 15.

```tir
func @f() -> ti<27> {
entry:
    %n: ti<27> = const 0
    %c: ti<27> = const 15
    %a: buf<ti<27>> = mem.alloc.fixed %n,%c
    %v: ti<27> = const 42
    mem.push.inplace %a,%v
    %r: ti<27> = mem.pop %a
    ret %r
}
```

The value or result must match the element type exactly. Expanded v5
accepts ti<1..27>, trit and bool. Both operations preserve allocation
identity, capacity and signed tag. Block aliases observe each change,
while mem.copy produces an independent buffer.

- `mem.push.inplace` requires a spare slot under either capacity policy.
  A full buffer traps with IndexOutOfBounds before any write. A successful
  push writes the payload before increasing length. If the payload write
  exhausts physical frames, the visible length is unchanged.
- `mem.pop` requires a nonempty buffer or traps with IndexOutOfBounds.
  It returns the last live element and reduces length by one. The former
  slot remains outside indexed access until a push overwrites it. Pop
  does not erase physical storage or decommit a page.

Each operation counts as one TIR instruction. VM instructions can be
interrupted between heap calls. Static reclamation may free an eligible
local buffer after its final mutation, once any pop result is stored.
Automatic growth, TRIAD method syntax and floating-point elements remain
future work. The bounded push instruction never reallocates.

### E3A growth design

See [Growing protected arrays without invalidating aliases](ternary-vm-v5-array-growth.md) for the proposed reserve transaction and baseline tests. E2 behavior is unchanged.

### E3D-A experimental growth instrumentation

Hypothesis: larger growth factors reduce relocation frequency and payload scan work,
but can increase unused capacity and transient logical occupancy. Physical frame
pressure depends on residency and placement, not capacity alone.

`ExpandedVmMachine(..., profileGrowth: true)` enables per-machine host counters;
by default `GrowthMetrics` is null. Requests count HRESERVE dispatches including
invalid handles; failures count trapped requests; no-ops and relocations partition
successful requests. LiveElementsRelocated counts logical live payload length on
successful relocation, including implicit zeros. PayloadWordsExamined counts actual
resident payload reads in both preflight and write passes, including partial failed
preflights; nonresident ranges and header reads are excluded. NonzeroPayloadWordsWritten
counts destination payload writes only, excluding the three header stores.
PeakLogicalHeapWords includes all live heap extents and provisional replacement
extents during preflight, even if physical preflight fails. PeakAllocatedFrames
includes image, stack and heap, sampled at instruction boundaries and inside
relocation before source release. These are host-side diagnostic counters, not
modeled metadata traffic or hardware cycles. MachineSteps remains separate.
Timing comparisons should use profiling disabled in a separate equivalent run.
The existing GrowthMetrics request/failure schema includes raw HRESERVE and
managed-string reserve services, but excludes primitive HIARESERVE; primitive
identity operations do not change the historical counter definitions.

### C4H-B — protected float payloads

The [C4H-B float-array extension](ternary-vm-v5-float-arrays.md) assigns
tags 30 and 31 to the existing F27 formats and records the array-only
zero sentinel decision. Earlier scalar and array checkpoint descriptions
are historical. Integer payload layout and raw protected heap services
remain unchanged.

### C4I-A protected character arrays

See [the character array contract](ternary-vm-v5-char-arrays.md). Absolute
tag 81 denotes one full Unicode scalar word per cell, with the ordinary
sign convention. The reserved float tags are unchanged; code point zero is
a natural demand-zero word. Character allocation, typed access, copying,
bounded mutation, reserve, adaptive push and conservative reclamation
reuse the single-word array ABI.

### D7E-4E2A2 primitive-array identity tags

The heap-only primitive identity checkpoint adopts the existing absolute
element tags: `ti<1..27>` use 1..27, `trit` uses 28, `bool` uses 29, and
`char` uses 81. Positive and negative tags retain the existing growable and
fixed-capacity policy convention; zero and unsupported tags are invalid.
Tags 30..80 remain reserved for float formats, while 82 and 83 identify
managed string kinds rather than primitive elements.

The identity remains two words (reference count and backing link); the
primitive backing remains four header words (backing-owner count, length,
capacity, and signed tag), followed by demand-zero element words. Protected
memory remains authoritative for both reference counts. Primitive elements
are values, so allocation and reclamation do not retain child objects.

Scalar semantics are unchanged: `trit` is -1/0/+1 and is not `ti<1>`;
`bool` is encoded as 0/1. Demand-zero therefore represents `Trit.Unknown`
for `trit` and `false` for `bool`. This checkpoint changes only identity
allocation and typed descriptor validation; it adds no identity-backed
element access ABI, snapshots, copy-on-write, growth operations, or guest
selector.

### D7E-4E2B — primitive identity access and snapshot/COW (heap only)

The existing identity retain/release operation is shared with strings.
Primitive snapshots use the same two-word identity publication helper:
one new identity and one increment of the backing owner count, regardless
of capacity. Typed access and snapshot require a positive expected element
tag matching the backing's absolute tag. The new internal heap operations
are `LoadPrimitiveArrayIdentity`, `StorePrimitiveArrayIdentity`, and
`SnapshotPrimitiveArrayIdentity`. No SYS 13 selectors or compiler entry
points are assigned; the existing string identity operations remain
string-specific. The default source array copy contract is unchanged.

Loads and stores check identity liveness, kind, backing descriptor, exact
tag and logical length before indexing. A payload is one 27-trit word:
integer overflow traps ArithmeticOverflow, invalid trit/bool/Unicode
encodings trap InvalidEncoding. A raw Boolean word 1 is valid; identifying
a source integer literal as distinct from a Boolean is the responsibility
of higher-level typing, not the word codec. Loads validate stored live
values and publish a zero result on failure. Spare capacity is not readable
or copied; bounds checks use the full signed index before narrowing.

A successful exclusive write updates one payload word in place, including
zero; an explicit zero store to a nonresident page may need a frame, as in
the existing memory write path. A successful write through shared backing
always detaches, even if the word is unchanged (the D7E-4E2B architectural
oracle policy). String-array same-handle no-op behavior is unchanged.
The replacement keeps the signed tag, length and capacity; only the final
live nonzero words are copied. Source pages without residency are skipped.
Logical extent, identifier availability, valid copied values and the union
of needed cold pages are checked before allocation or publication. The
replacement is fully constructed before updating the writer identity's
backing link and dropping its old backing owner count. No child references
are retained; no authoritative ownership metadata or full-capacity scratch
copy is introduced. The cold-page set is bounded by the frame budget plus
one. An invalid copied live word traps without publication; the overwritten
word is not copied. Allocation, count and frame failures preserve live
extents, links, counts and contents, excluding diagnostic observation work.

Hypothesis: with capacity C, a single identity uses C+6 live words, a
snapshot adds two, and detachment adds C+4; aliases add no extent. These
are logical layout predictions, not performance measurements. The shared
snapshot observer records primitive snapshot/detachment events and sparse
copy work when explicitly enabled; no historical measurements are revised.

Verification uses Copilot's unmodified files under verification/d7e-4e2b.
The semantic adapter targets all 510 operations across 30 types; fixture
creation is a zero-initialized allocation followed by nonzero typed stores,
not a new atomic initialized-create API. The architectural adapter targets
356 operations across 44 scenarios, checking identity/backing groups,
reference counts, shape, signed tag, live allocations/words, detachment
count, failure preservation and resident frames for matching page geometry.
It does not compare allocator free-extent placement or resident page
addresses. The logical, identifier and fragmentation scenarios replay at
native page geometry without comparing the model's eight-word page counts.
The model's physical-frame scenario is covered by an explicit 729-word-page
failure/retry test, and its invalid JSON integer-as-bool case is covered by
invalid raw bool encodings in the native tests. The original JSON is not
edited or silently reinterpreted.

```sh
python3 -B -m unittest discover -s verification/d7e-4e2b -p 'test_*.py' -v
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmPrimitiveArrayIdentity
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArray
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

The .NET execution gate remains pending on a .NET 10 environment. Growth,
bulk mutation, floating-point backing, multiword elements, guest dispatch
and source ownership selection are separate checkpoints.

### D7E-4E3D — F27 identity backing integration (heap only)

The two existing F27 formats now use the D7E-4E2B primitive identity
allocation, size, typed access, snapshot, retain/release and transactional
COW operations. Tags 30 (tf<18,9>) and 31 (tf<21,6>) are admitted by the
same backing descriptor validator; the existing sign convention applies.
Tags 32–80 remain unavailable. No new storage width, registry entry,
header, selector, child ownership rule or source/compiler behavior is
introduced. The existing legacy three-word float-array ABI is unchanged.

The D7E-4E3C protected-element codec gains internal single-word bridges
between canonical scalar F27 words and protected storage words. The heap
accepts only a matching positive expected tag. It checks shape, type and
index before encoding the scalar input, and maps decode errors to
InvalidFloatEncoding before allocation or mutation. Strict scalar decode
rejects raw zero, wrong word width and malformed F27 encodings. A canonical
scalar zero is stored as the protected all-zero sentinel. Typed loads decode
that sentinel back to the canonical (nonzero) scalar zero for the tag.
A forged but valid nonzero scalar-zero payload is readable as zero, as in
the existing float-array contract, and is copied exactly if projected by
a shared write. The expected tag identifies the format; an untagged word
by itself cannot prove the source value's float type. The caller must
supply its actual expected element tag.

COW operates on storage words, not scalar results. The existing sparse
projection omits sentinel writes into the fresh backing and validates
each copied nonzero float word through the storage codec before publishing
the replacement. The edited cell is not copied; encodings in other live
cells are validated, spare cells ignored. No rounding, arithmetic or
float conversion occurs during copying. Successful same-value shared
writes still detach; exclusive explicit zero writes retain the existing
physical-write failure behavior. Demand-zero reads never attach a frame.
Counts, logical extents, backing links and failure ordering retain the
D7E-4E2B transaction rules.

Hypothesis: one-word float backing has the same logical word cost as
other primitive backing (capacity+6 initially, +2 per snapshot, capacity+4
additional words at detachment). Float-specific value validation/zero
translation adds codec work, but no additional modeled ownership words
or arithmetic conversion. No timing, cycle or energy claim is made.

The independent D7E-4E3A/B fixtures are unchanged. The C# adapter selects
only the two registered F27 types: 50 semantic operations over six cases
and 72 architectural operations over eight cases. It compares exact scalar
and stored field words respectively, identity/backing groups, counts,
signed tags, length/capacity, live allocation counts/words, detachment
events and failure outcomes. For matching 729-word page geometry it also
checks resident-frame counts. For the smaller eight-word model it replays
logical and identifier failures and zero-length cases without comparing
page counts. A dedicated native-page test covers physical exhaustion and
retry in both formats. It does not claim to replay unregistered formats,
exact free-extent addresses or the model's physical-frame geometry.
The wrong-format fixture passes the supplied value format's tag to the
heap, mapping the model's invalid_value result to BufferTypeMismatch.
Separate tests exercise malformed words, sentinel/zero translation,
coexistence with strings, stale handles, sparse shared zero writes and
exclusive zero stores to nonresident pages. See verification/d7e-4e3/README.md
for the test command and evidence boundary.

Multiword element storage, generalized resizing/bulk operations, and
guest/compiler identity services remain separate work.

### D7E-4E4A/B — single-element identity mutations (heap only)

All 32 registered single-word scalar element types (integer widths 1–27,
trit, bool, the two F27 formats, and char) now share reserve, bounded
append, growing push, pop, clear and shrink. The existing managed-string
identity reserve, append, adaptive push and pop are unchanged; clear and
shrink complete that heap-level operation set. Identity and backing
headers, absolute tags, signed policy and reference operations are
unchanged. This is not guest dispatch or source/compiler lowering.

- Reserve rejects negative minima and is a no-op when capacity already
  suffices, even when the backing is shared or fixed. Growth reserves the
  exact minimum; fixed-capacity growth traps. Primitive growing push at
  capacity likewise uses the exact minimum (old length + 1); bounded
  append never grows. Adaptive primitive identity candidates are deferred
  to the later policy checkpoint, not substituted for existing string
  adaptive push.
- Pop returns the typed scalar and leaves capacity unchanged; empty pop
  traps. F27 pop returns canonical scalar zero for the demand-zero storage
  sentinel. Clear preserves capacity and resets length; empty clear is
  a no-op. Shrink reduces capacity to length; if already equal it is a
  no-op, otherwise a fixed-capacity array traps. Exclusive clear and pop
  clear occupied slots without faulting in cold zero pages.
- For exclusive growth, the allocator's existing disjoint relocation
  transaction reuses the same backing handle/generation. The destination
  stages the complete final live image (including an appended nonzero
  value) before releasing the old extent. This conservative primitive
  preflight does not borrow frames from the old extent to stage the
  append; later adaptive policy work may evaluate post-detach frame reuse.
  Exclusive spare-capacity append preflights both length and data writes,
  including a zero payload (as for the existing primitive explicit store).
  Fresh destination images elide zero storage words.
- Shared capacity/length changes construct only the final sparse image,
  then publish the writer's identity link and drop one old backing owner.
  All aliases of that identity observe the mutation; other snapshot
  identities retain their old size, capacity and cells. Values copied
  into new primitive backings are validated before commit. Discarded
  primitive slots do not introduce ownership edges.
- Exclusive shrink returns only the extent tail, coalesces the free
  logical interval with its right neighbor, preserves the backing
  handle/generation and drops page owners only on wholly removed pages.
  The freed portion of a retained boundary page is cleared without
  disturbing the retained prefix or other extents. No new identifier or
  frame is needed. Shared shrink instead detaches to a length-sized
  backing. Exclusive string clear preflights aggregate duplicate child
  obligations, clears live slots, and releases each multiplicity exactly
  once using checked counts. Shared string clear constructs an empty
  backing without changing the child edges owned by other snapshots.

Hypothesis: exclusive reserve/full push should succeed without a free
identifier when sufficient disjoint logical space and frames exist;
exclusive shrink should work without temporary allocation or frame
headroom and reduce live words by the old capacity minus length. Shared
mutations need an additional backing allocation, so logical extent,
identifier and frame pressure may reject them without publishing any
change. These are functional predictions, not measured performance
claims. The existing D3 snapshot-work observer is not a complete
relocation or shrink accounting schema.

Validation targets: all registered scalar tags, F27 exact scalar/sentinel
conversion, fixed policies, aliases/snapshots, no-op mutations, duplicate
string child counts, logical fragmentation, identifier exhaustion,
physical exhaustion/retry, tail page release and cleared reallocation.
Multiword floats, bulk operations for scalar identities, adaptive scalar
identity push, guest selectors and compiler integration remain separate.

### D7E-4E4CD Phase 1 — primitive bulk operations (heap-only)

The expanded heap now provides typed primitive-identity bulk append,
suffix removal, slice and concatenation operations. These operations cover
the 32 registered single-word scalar tags only. They preserve the existing
two-word identity and four-word backing headers; floats at tags 30 and 31
are copied as exact F27 storage words. No child-object references are
created or adjusted.

Bulk append borrows the source and mutates the destination identity. It
captures both logical lengths before mutation, supports self-append and
distinct identities sharing a backing, and preserves fixed/growable mode.
Policy -1 tries the existing adaptive sequence (3x, 2x, then ceil(1.5x)),
falling back to the next feasible candidate. Policies 1, 2 and 3 select
ceil(1.5x), 2x and 3x respectively; policy 0 is spare-capacity-only. A
zero-length source is a no-op. On an exclusive backing with spare capacity,
all appended words are written before length is published; on shared backing
the destination detaches. Values and overwritten spare slots are validated
before publication.

Bulk pop preserves source capacity and policy and returns a fresh growable
suffix with capacity equal to its length. A zero-count pop returns a fresh
empty identity without changing the source. When source backing is shared,
the retained prefix backing, suffix backing and suffix identity are all
preflighted before the source identity is detached. Slice and concatenation
also return fresh growable identities whose capacities equal their lengths;
they validate full signed ranges and support self-concatenation.

Logical extents, identifiers and required resident frames are checked before
committing new storage. Rejected operations preserve contents, identities,
backing ownership and allocation state; successful retries are covered by
the focused tests. Existing scalar primitive push remains exact-minimum
growth as specified in D7E-4E4A/B. This checkpoint does not add guest
dispatch: selectors 3676/3677 and 3693/3694 remain managed-string
operations, and no selector, ABI, compiler or source-array semantics change.
Live differential replay against the independent D7E-4E4CD model remains
the next verification phase.

### D7E-4E4E — primitive array source and guest integration

The Phase 3 opt-in identity profile now routes registered primitive arrays
through the existing SYS 13 HIA selectors 3680–3694. The earlier Phase 1
statement that those selectors remain string-specific is historical and is
superseded for this profile only. No selector number, two-word identity,
four-word backing header, absolute tag assignment, or protected ownership
word changed. Primitive tags are 1–31 and 81; string tag 82 and its child
ownership behavior remain unchanged, and 32–80 remain reserved.

For typed primitive calls, r4 carries the expected absolute element tag and
the protected backing descriptor is checked against it. HIANEW retains its
signed tag input in r3. Managed-string HIA calls continue to ignore r4.
Primitive arrays contain scalar values only and do not adjust child-object
reference counts.

The identity-enabled source profile is opt-in. The default source compiler
continues to value-copy arrays. In this profile, mutable named bindings can
share the same identity; immutable bindings and `~=` receive independent
snapshot identities, and explicit copies remain independent. Managed-string
assignment rules and function/value-copy boundaries do not change. The TIR
interpreter and NativeAOT preserve observable values with eager copies;
expanded v5 uses shared protected backing and COW. Rejected HIA operations
retain the existing transactional preservation guarantees.

Typed primitive `mem.snapshot`, adaptive push, bulk push/pop, slice, concat,
reserve, load/store, scalar push/pop and copy are covered by the generalized
profile. Guest adaptive push uses the established 3x, 2x, then
ceil(1.5x) growth candidates; the existing heap-only exact-minimum push API
remains unchanged. No new source grammar, compiler default, SYS selector, or
backend capability is implied.
