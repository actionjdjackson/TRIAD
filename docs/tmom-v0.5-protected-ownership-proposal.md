# TMOM v0.5 — protected ownership metadata and ABI (proposal)

Status: **for author review, not yet approved or implemented**.
Baseline: C4J-A archive and TMOM v0.3/v0.4 language decisions. Complete
C4J-B scalar string services and C4J-C string-handle arrays before turning
on automatic reclamation. This proposal does not change the existing
allocator, executable format, handle codec or SYS 13 assignments.

## 1. Existing contract and audit

M1A P2 already specifies a nonnegative 27-trit ownership count with maximum
3,812,798,742,493. The current expanded implementation does not enforce
that ownership contract: ExpandedVmHandleAllocator keeps sparse host
extent/generation information, ExpandedVmHeap tracks allocation sizes and
page sharing, and ExpandedVmMachine dispatches unconditional HFREE plus
raw HLOAD/HSTORE over live handles. The heap's page-owner count measures
allocation intersections, not references to an object.

The older managed VM has reference counting, pinned objects and owner-slot
replacement (compact selectors 2197–2199). Reuse its verified lifetime
rules where applicable, not its allocator or ABI. The expanded VM uses
12 identifier trits and 15 generation trits. It must not repurpose any
handle bits.

C4J-A uses a three-word string descriptor (scalar count, unit count, tag
83) followed by packed UTF-9T payload. Protected arrays use length,
capacity and signed type tag followed by elements. Tag 82 is reserved
for string handles. The raw tag is not currently an authority boundary.

## 2. Representation alternatives and recommendation

| Alternative | Strength | Cost / limitation |
| --- | --- | --- |
| Host-only count in allocator dictionaries | Simple reference model | No modeled trit storage, unsuitable as authoritative architectural evidence |
| Separate sparse protected count table indexed by handle ID | Preserves payload offsets; metadata independent of relocation | Additional mapped pages, quota/lookup/accounting design, sparse page overhead |
| One protected ownership word immediately before typed object | Count is stored in modeled ternary RAM with the existing object; simple initial accounting | One additional word per managed object; changes physical typed-object offsets/extent, can cross a page boundary |

Recommend the third option for the first **opt-in managed-object research
profile**, leaving legacy and execution-lifetime objects unchanged. A dense
one-word-per-ID table alone would need 531,441 words, equal to all currently
installed words (729 frames of 729 words). A sparse separate table is a
reasonable later research alternative. No permanent dense table is needed.

Proposed physical managed allocation:

| Physical offset | String | Array |
| --- | --- | --- |
| 0 | Ownership count | Ownership count |
| 1 | Scalar count | Length |
| 2 | UTF-9T unit count | Capacity |
| 3 | Marker 83 | Signed element tag |
| 4 onward | Packed UTF-9T words | Element words |

Typed object-relative offsets 0,1,2,3... are preserved internally by a
checked translation (+1 for a managed object). Physical allocation length
is exactly 1 + typed header + payload capacity. Bounds and maximum capacity
must use that extent. All live managed objects start at count 1. Zero is
not a live count and is not published. The empty string remains the
canonical zero handle, with no allocation or ownership word.

Store count authoritatively in the modeled word, not a parallel host count
dictionary. Record trusted allocation kind (raw vs typed managed string
vs typed managed array) when the allocator creates it, independent of guest
tag/payload values. The present host extent metadata can serve as the
correctness-reference classification; explicitly account for it and mark
its physical protected-table implementation as deferred. A count mirror,
if any, is not authoritative. Profile modeled metadata reads/writes,
logical words, physical frame pressure and host bookkeeping separately.

Every managed creation/relocation preflight must include the count word and
adjusted header addresses, including boundary pages. Relocation copies the
count without changing it, preserves parent handle/generation, and must
not register child edges twice. A successful final release clears/reclaims
the complete extent, including the metadata word. Existing three-word
C4J-A layout and unowned array images are not reinterpreted as owned objects.

## 3. Proposed service assignment

Keep existing selectors and invalid gaps (3650, 3652, 3654) unchanged.
3655–3661 remain the previously approved scalar string services.

| Selector | Name | Meaning |
| --- | --- | --- |
| 3662 | HSTRCOPY | Reserved proposal for a separate nonempty string allocation (copy); zero returns zero |
| 3663 | HREF | Validate, retain or release a managed object |

HREF: SYS 13, r5 = 3663, r0 = packed reference, r2 = full signed operation.
r2 exactly -1 releases one owning obligation, 0 validates an eligible
reference, +1 establishes another owning obligation. Other values trap
InvalidSystemCall; no truncated selector or operation lookalikes. On success,
r1=0, PC advances once, all other registers preserved. Releasing the last
owner leaves the now-stale handle in r0, matching HFREE convention. Null
is an ownership no-op in all three modes, not a valid array dereference.
Validating a reference here is handle/kind/ownership-metadata validation;
HSTRCHECK still defines complete UTF-9T payload validation.

Suggested fault ordering: selector/mode, live reference identity, trusted
managed kind, valid count/descriptor, arithmetic/resource checks and
required child-edge preflight. Malformed/stale handles trap MemoryBounds,
wrong kind BufferTypeMismatch, malformed metadata InvalidEncoding,
overflow ArithmeticOverflow. Count overflow must trap before changing the
count or any dependent state. Faults preserve registers and all modeled
ownership/object/frame/extent state, apart from normal terminal trap/step
reporting. Profile attempts separately from committed effects.

No HSTRFREE, HREFCOUNT or guest-accessible metadata-inspection service is
required. Statically resolved lifetimes use HREF -1 once at the safe
last use; diagnostic count inspection stays in the trusted test interface.
An exact HSTRCOPY register and allocation ABI and typed array services
need separate review.

## 4. Ownership rules and compiler optimization

Use one representation: positive count equals outstanding runtime owning
obligations, including container edges and cache roots. Borrowed names
do not count. An object with count 1 need not have exactly one source
reference: multiple borrowers may share the owner's lifetime. Maintain
at least one real counted root while borrows survive.

| Event | Count change |
| --- | --- |
| Allocate dynamic nonempty object | Initialize to 1 |
| Borrow while owner guaranteed live | 0 |
| Transfer an existing owning obligation | 0 |
| Create independent shared owning obligation | +1 |
| Release one owning obligation | -1 |
| Last owner releases | Destroy, invalidate generation, reclaim extent |

A literal cache holds an ordinary owning reference until execution teardown;
repeated use can borrow that root, or retain an independently escaping
reference. A cache root is not a kernel pin. Actual kernel pins, revocation,
process sharing, protected provenance tags and privilege transitions from
M1A P2/P3 are separate architectural work. Do not claim them in this
single-machine research profile. Cache holds prevent premature reclamation
without requiring a second count field or a special pinned count sentinel.

Static proofs aim to eliminate retain/release pairs, not to introduce
a second untracked allocation class or unconditional free path. Return
escapes, CFG merges, loop dynamic instances, ownership slots and container
edges must be analyzed; liveness of one SSA name is not sufficient.
Publish new owner slots only after validation and any required retain.
If an ownership obligation is transferred, the former owner cannot later
release it. Do not infer these proofs from count==1 alone.

## 5. Typed object protection

Raw HFREE cannot destroy an owned object. Raw HSTORE must not modify
its metadata, contents, typed array header or untracked child handles.
Raw HLOAD must not bypass typed child-access ownership rules. In the
opt-in managed profile require typed operations for these objects; raw
HALLOC remains raw, and a forged string/array marker in a raw allocation
must not promote it to managed status. Internal trusted access remains
available for verified typed operations and diagnostics. Check allocation
kind before touching payload. Old raw object paths remain governed by
their existing contract.

These restrictions protect typed-object representation against raw service
bypass, but are not full capability security: the present expanded VM has
no unforgeable protected owner-token provenance, so malicious assembly
could deliberately misuse an otherwise valid HREF handle. Initial automatic
reclamation is for validated compiler output, not arbitrary hostile guest
assembly. The future protected-tag/owner-slot model is a separate gate
before any stronger guarantee.

## 6. String-array edge ownership (C4J-D after C4J-C)

A live parent owns one obligation per nonzero live child slot, including
duplicates. Multiple aliases to the same parent do not multiply child
edges. Unused slots and zero handles have no child obligations. Strings
are leaves. The supported graph (flat arrays of immutable strings) is
acyclic; arbitrary nested or cyclic objects are out of scope.

- Store: validate incoming and displaced child plus index/type, preflight
  retain overflow, frame and any final release; retain/transfer incoming
  first, publish slot, release outgoing. Identical handle replacement
  in retain mode is a validated no-op.
- Push: preflight growth and new edge, commit edge and length together.
- Pop: remove logical edge and transfer its owning obligation to an
  owning result (or release if discarded); zero vacated cell where
  resident, never materialize a zero page just to clear it.
- Shallow copy/slice/concat: allocate independent parent and acquire
  one edge per copied nonzero live element; explicit deep copy duplicates
  nonempty strings according to the separately reviewed topology policy.
- Last parent owner release/clear: validate all children, aggregate repeated
  handles and their multiplicities, verify counts suffice, then commit
  decrements and reclaim children whose final obligations disappear.
  No guest instructions or resumable budget stop may intervene inside
  a service transaction. A read-only preflight rejection must not leave
  a partially decremented graph. Releasing a page must not allocate one.

Any transient preflight scratch structure must be bounded, accounted for
and non-authoritative; the modeled heap remains source of truth. Sparse
zero pages need no child traversal; repeated nonzero children must be
checked by aggregate multiplicity, not by independent one-edge checks
before commit. Exact scratch and batch-copy rollback strategy is a
subsequent design gate, not silently selected here. In particular,
don't issue generations for unpublished allocations during a failed
multi-object transaction unless the failure contract is explicitly revised.

## 7. Hypothesis and verification plan

Hypothesis: compiler-inferred borrows/transfers reduce ownership-service
calls versus retain/release at every independent source copy, while
preserving results and lifetime safety. No savings percentage is claimed.
The inline metadata adds exactly one logical word per managed nonempty
object, but may add physical frame pressure at page boundaries. A one-word
UTF-9T string uses 4 words before and 5 words after (+25% of object words),
and an array with capacity 10 uses 13 before and 14 after (+7.7%).
Neither arithmetic example measures simulator or hardware performance.

First implement a bounded standalone ownership-word codec/reference
model, then opt-in scalar string ownership with no automatic compiler
releases, raw-service denial and fault-injection tests. Next add
array edges and final-release transactions. Only then enable compiler
lifetime analysis and run controlled memory-exhaustion comparisons.
Preserve execution-lifetime comparison and historical baseline evidence.

Acceptance: count=1 initial, zero sentinel, complete +/-/0 mode checks,
borrow and ownership transfer traces, overflow rejection, release of
final reference, stale/forged/wrong-kind references, raw access denial,
generation retirement, cache holds, relocation with aliases, repeated
child multiplicity, shared child survival, failure-atomic replacement,
logical/identifier/frame pressure, rollback, profile on/off equivalence,
exact count-word/frame accounting and full existing regression suite.

This is a design proposal; no compiler, VM, ABI or test code changes and
no .NET execution evidence are made by this document.
