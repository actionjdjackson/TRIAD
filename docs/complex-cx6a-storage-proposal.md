# CX6A · Proposed protected complex array contract

**Status: architecture approved; CX6A model verified.** The author
approved tags 32–33, the tag-specific r6 convention, and atomic pair storage.
[CX6B](complex-cx6b-protected-heap.md) implements pair storage and
[CX6C](complex-cx6c-mutations.md) completes the heap mutation subset.
[CX6D](complex-cx6d-guest.md) enables the approved raw v6 guest ABI. [CX6E1](complex-cx6e1-source-tir.md) implements source/TIR complex buffers on host targets; [CX6E2](complex-cx6e2-compiler.md) connects them to this guest ABI.
The v5 array ABI and existing CX5B3 compiler scope remain unchanged;
source/TIR integration remains gated until CX6E.

## Representation and capability

| Candidate absolute tag | Source element | Component format | Words per element |
| --- | --- | --- | --- |
| 32 | `complex` | tf<18,9> | 2 |
| 33 | `complexp` | tf<21,6> | 2 |

The two approved tags are implemented in the internal heap and the
CX6D v6 identity-gated guest profile. V5 guest services still reserve
32–80. All existing tags remain unchanged; tags 34–80 remain reserved
in the extended profile. A signed negative tag retains the existing fixed
capacity policy. `r4` contains the expected *absolute* tag for typed calls;
the protected backing descriptor remains authoritative. No mixed-component
format or implicit conversion is allowed.

Use the existing two-word identity (reference count, backing handle) and
four-word backing header (owner count, length, capacity, signed tag).
Length and capacity count **elements**, not words. A backing of capacity
C occupies `4 + 2*C` logical words. The identity adds two more words.
Element i is laid out real then imaginary at offsets `4 + 2*i` and
`5 + 2*i`. There is no additional alignment or padding; pairs may straddle
pages. Validate the complete extent size and bounds before calculating the
offsets, using checked wide arithmetic and the installed logical limit.
The absolute theoretical isolated maximum capacity is
floor((LogicalWords - 6)/2), subject to fragmentation, other allocations,
identifiers and installed physical frames.

Both components use the existing scalar [protected F27 storage
adapter](ternary-vm-v5-protected-arrays.md) convention **independently**:
scalar canonical zero encodes as raw storage zero; an absent storage
word decodes as canonical F27 zero in the selected format. A zero pair
therefore needs no payload frame when constructed demand-zero.
NaN, infinities, subnormals and finite nonzero values retain their exact
canonical component encodings. Raw all-zero F27 guest operands are
invalid, even if the other component is valid. Do not apply the storage
sentinel to arbitrary scalar registers, stack homes, or arithmetic.

Enable these tags in CX6D only with v6 **and** the existing opt-in
array-identity runtime capability (`--string-array-identities`, historical
name). No new image version, metadata field, selector number or separate
flag is proposed. The compile CLI currently permits identities with v5
only; CX6E would explicitly enable the combination for v6. The default
source assignment policy remains value-copying independently of the runtime
storage capability: using identity storage need not opt into source alias
semantics. A separate source identity profile retains its established
semantics. V1–v5, and v6 without the identity capability, reject the
candidate tags. Existing v6 scalar programs remain unchanged. Neither
ordinary raw-buffer services nor legacy string-array services acquire
access to candidate protected payloads.

## Proposed SYS 13 register extension (only for candidate tags)

Reuse existing HIA selectors 3680–3694 and HREF 3663. For single-element
calls keep the old component register for real; use previously preserved
`r6` for imaginary on **these two tags only**.

| Selector | Inputs beyond r0 identity, r4 expected absolute tag, r5 selector | Successful result |
| --- | --- | --- |
| 3682 HIALOAD | r2 index | r3 real, r6 imaginary |
| 3683 HIASTORE | r2 index, r3 real, r6 imaginary | None |
| 3684 HIAAPPEND | r2 real, r6 imaginary | None |
| 3685 HIAPOP | None | r3 real, r6 imaginary |
| 3687 HIAPUSHADAPT | r2 real, r6 imaginary | None |

For these operations r1 remains zero status on success; the only new
result/clobber is r6 on complex load/pop. Input-only r6 is preserved.
r4, r5, r7 and r8 are preserved, so the compiler's TIR budget is not
displaced. Old scalar and string calls retain all prior register inputs,
outputs and clobbers, including preservation of r6.

HIANEW still receives r0 length, r2 capacity, r3 signed tag, and returns
the new identity in r0. HIAINFO still returns length/capacity in r2/r3.
Reserve, copy, deep copy, snapshot, push-many, pop-many, slice and concat
use their original identity/count/policy register conventions without
additional payload registers. HREF remains type-agnostic and checks its
mode and capability before protected identity processing. Adaptive push
and bulk mutation retain their existing independent capability gates.
Mixed expected tags, cross-format bulk inputs and illegal signed tags
must reject before mutation. Only the compiler for the candidate profile
may emit the new pair-register contracts.

## Atomicity, ownership and failure ordering

- Resolve and validate the handle, identity/backing kind/extent, capability,
  expected tag, bounds and applicable fixed-capacity or growth policy
  before mutation. Decode both guest components (real then imaginary)
  before planning allocations, reference transitions, or frame writes.
  A load or pop resolves both strict scalar results before publishing
  either result register. Preserve existing documented fault ordering
  for each corresponding one-word operation; test ambiguous
  failure combinations explicitly.
- For an exclusive explicit pair store/append, preflight the **union**
  of the two destination pages and all metadata pages to be written,
  counting each cold page once. Like current explicit primitive stores,
  an explicit zero component writes its destination and may materialize
  a cold frame. In sparse construction/copy/relocation, only nonzero
  final payload words materialize pages; zeroing inactive cells does
  not materialize otherwise cold storage.
- For snapshots, growth, detach, pop-many and other multi-object changes,
  preflight complete logical extents, handle availability/generations,
  final sparse page image, and reference transitions before committing.
  Do not borrow frames from old live storage during staging. On
  failure there is no change to either component, header, live extent,
  backing link, owner count, free list, generation or residency, nor
  any published result register. Existing trap/PC/step behavior remains.
  Diagnostic attempt counters are not architectural state.
- Identity aliasing, independent snapshots with COW (including a
  same-value shared store), independent copy/deep-copy, fixed capacity,
  mutable slice/concat and result policies mirror existing primitive
  semantics. Copy and deep copy are equivalent for complex elements:
  no managed child-object edges. A release reclaims the full width
  accounting. Preserve exclusive relocation handle identity and
  generation, and all existing string child multiplicity behavior.
- Growth candidates count elements (existing 3x, 2x, ceil(1.5x));
  resource and copy footprints count words and distinct pages. No
  growth heuristic or performance claim is introduced. Do not put
  complex reserve into the legacy GrowthMetrics schema.

The contract covers protected element operations, not individual
ordinary stack instructions. CX5B3 pair spills can still trap between
two independent STSP instructions; CX6 does not promise pair-stack
atomicity or guest instruction rollback beyond the protected services.

## Implementation checkpoints

| Checkpoint | Deliverable and gate |
| --- | --- |
| CX6A | Candidate layout, pair ABI, independent model, approval before production |
| CX6B | Width-aware codec, descriptor, allocation/load/store and release; page-crossing pair and failure tests |
| CX6C | Width-aware growth, all bulk and copy/snapshot/slice/concat operations; differential/fragmentation/reclamation tests |
| CX6D | v6 identity-gated SYS 13 dispatch, typed register contract, full guest replay and v1–v5 regressions |
| CX6E1 | Approved source/TIR buffer broadening; eager interpreter/NativeAOT snapshots; default value-copy, opt-in identity profile |
| CX6E2 | V6 protected compiler lowering; unsupported targets reject |
| CX6F | Generated source/guest/model differentials, resource and instruction-budget probes, full test suite, independent review and documentation |

CX6E includes typed allocation, zero initialization, indexing, mutation,
push/pop and bulk forms, reserve, copies, slice/concat, snapshots and
established function/return boundaries where supported. Do not claim
full complex array support until those paths are verified. Guest complex
text, external complex entry arguments, direct NativeC11/RV32I/REBEL6
complex compilation and new aggregate types remain separate work.

Before CX7, return to M1A closure: the M1D above-heap replay was supplied by
M1D-V1 (reported passing on the author's Mac), but P3 privilege transitions,
P4 quotas/delegation/grants, P2 ownership/provenance completion, P5 separate
artifact and acceptance probes H–J are still open. The external simulator
test still needs an actual configured simulator run. Consult the
[M1D acceptance report](../verification/m1d-completion/REPORT.md).
This ordering is a recommendation, not a declaration that M1 is complete.

After the complex-number track, consolidate documentation across the
language spec, arrays guide, TIR spec, target support, VM contract,
README, examples and roadmap, and update public website/playground only
for supported and verified features.
