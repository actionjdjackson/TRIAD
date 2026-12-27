# C4J-D4B — protected string-array guest services

Baseline: verified C4J-D4A, including D1A-fix1 and D3A.
The author approved the selector/register convention and opt-in
profile. This increment exposes the D4A heap-only ownership model
without new opcodes, image format, TIR, source syntax, assembler
directives or compiler lowering. D4D extends that interface with
the author's approved managed growth selectors 3670 and 3671.
D5B exposes the verified D5A shallow construction transactions.
D6B exposes verified D6A topology-preserving deep copying with the
author-approved selector 3675.
[C4J-D7B](ternary-vm-v5-managed-string-array-compiler.md) adds the
opt-in compiler lowering for creation, access, shallow copy and
conservative counted homes without extending this guest ABI.
[C4J-D7C-1](ternary-vm-v5-managed-string-array-growth-compiler.md)
adds typed compiler routing for reserve, append, adaptive push, pop,
slice and concat with the same guest transactions and flags.

```csharp
var machine = new ExpandedVmMachine(image,
    enableStringServices: true, enableStringOwnership: true,
    enableStringArrays: true, enableAdaptivePush: true);
```

String-array services require enableStringArrays, which requires
enableStringOwnership (and hence enableStringServices). All flags
default false. HSAPUSHADAPT additionally requires enableAdaptivePush;
HSARESERVE and the D4B primitives do not. HSAPUSHMANY and HSAPOPMANY
require the additional default-off enableStringArrayBulkMutation flag;
HSAPUSHMANY with policy -1 also requires enableAdaptivePush. Scalar-only guest profiles
keep their previous HREF behavior, invalid-selector gaps and raw
representation. The host
D4A heap API remains available in its previous ownership profile
for independent tests. No CLI or default-profile changes yet.

## SYS 13 ABI

The selector is the complete signed 27-trit value in r5. Each call
consumes one VM instruction attempt. Success sets r1 = 0, advances
PC once, and preserves all registers except the specified outputs.
On a VM trap, input registers, PC, SP, heap objects, extents and frame
state remain unchanged (diagnostic attempts and scratch peak may
advance). An instruction-budget stop cannot interrupt a service
transaction.

| Selector | Service | Inputs | Outputs other than r1 |
| --- | --- | --- | --- |
| 3663 | HREF (extended) | r0 reference, r2 mode (-1/0/+1) | None |
| 3664 | HSANEW | r0 length, r2 capacity, r3 signed tag (+82/-82) | r0 owning parent |
| 3665 | HSAINFO | r0 parent | r2 length, r3 capacity |
| 3666 | HSALOAD | r0 parent, r2 index | r3 owning string |
| 3667 | HSASTORE | r0 parent, r2 index, r3 string | None |
| 3668 | HSAAPPEND | r0 parent, r2 string | None |
| 3669 | HSAPOP | r0 parent | r3 owning string |
| 3670 | HSARESERVE (D4D) | r0 parent, r2 signed minimum capacity | None |
| 3671 | HSAPUSHADAPT (D4D) | r0 parent, r2 string | None |
| 3672 | HSACOPY (D5B) | r0 source | r0 owning parent |
| 3673 | HSASLICE (D5B) | r0 source, r2 signed start, r3 signed count | r0 owning parent |
| 3674 | HSACAT (D5B) | r0 left, r2 right | r0 owning parent |
| 3675 | HSADEEPCOPY (D6B) | r0 source | r0 owning parent |
| 3676 | HSAPUSHMANY (D7C-2B-2B) | r0 destination, r2 incoming array, r3 signed policy | None |
| 3677 | HSAPOPMANY (D7C-2B-2B) | r0 source, r2 signed count | r3 owning suffix parent |

HSANEW first validates the full signed tag (wrong tag:
BufferTypeMismatch). The D4A heap validates the full signed shape
and preflights extent, identifier and all nonzero header writes before
allocating. Only tag -82 is fixed; +82 permits future explicit growth.
Initial live slots contain empty strings. Even a length/capacity-zero
array has a nonzero parent identity and four modeled header words.

INFO checks the typed header, and returns both length and capacity.
LOAD acquires one owning obligation for a nonempty result; a compiler
must register, transfer or release that owner. STORE and APPEND borrow
the input reference and establish a separate counted child edge;
the caller keeps its original ownership obligation. Identical STORE
is a validated no-op. APPEND is explicitly the spare-capacity
primitive, not adaptive growth: a full parent traps IndexOutOfBounds
regardless of tag. POP transfers the removed slot's ownership to r3,
without a retain or release. Empty strings remain zero handle with no
ownership obligation.

HSARESERVE preserves the parent identity, count, length, signed tag
and existing child edges; reserve at or below capacity is a no-op,
including on fixed arrays. Larger requests allocate exactly the
requested capacity (fixed arrays reject). HSAPUSHADAPT uses the same
ownership-aware spare append as HSAAPPEND when there is room, even
on fixed arrays. A full growable parent uses the existing 3x, 2x,
ceil(1.5x) policy with its logical and physical preflight; a full fixed
array rejects. It borrows the input string and retains precisely one
new child edge on success. Both services preserve r0, r2, r3 and all
other registers except r1. The complete signed minimum is validated
before narrowing. r3 is not a type argument: the trusted managed kind
and signed header determine the operation. For both operations, no
new identifier is issued by relocation. Failure leaves parent and
child obligations unchanged. See [D4C](ternary-vm-v5-managed-string-array-growth.md)
for the heap semantics.

HSACOPY, HSASLICE and HSACAT require enableStringArrays, not
enableAdaptivePush. They borrow their inputs and return a new count-one
parent in r0; the caller must preserve any original ownership obligation
before overwriting r0. Copy preserves capacity and fixed policy; slice
and concat are growable with capacity equal to length. Empty results
have independent nonzero identities. Nonempty immutable children are
shared with aggregate retains. The verified [D5A heap contract](ternary-vm-v5-managed-string-array-copy.md)
provides all validation and resource preflight; the guest wrapper does
not duplicate it. Failure leaves registers and modeled heap unchanged.

HSADEEPCOPY requires enableStringArrays, independently of
enableAdaptivePush. It borrows r0 and replaces it with a new count-one
parent, preserving length, capacity and signed policy. The caller must
preserve or otherwise account for any original owner before overwriting
r0. Each distinct nonempty source string is copied once by full handle
identity (not text equality); duplicate slots point to the same new
child with exactly their aggregate edge count. Empty strings stay zero.
The new parent is independent even when empty. All source objects and
counts remain unchanged. The full encoding, ordered multi-object extent,
identifier and frame preflight comes directly from the verified
[D6A heap contract](ternary-vm-v5-managed-string-array-deep-copy.md).
There is no additional retain, release, allocation plan or frame
reservation in the guest wrapper. Failure leaves registers and modeled
heap unchanged. No source compiler integration or new flags.

## D7E-4E4E typed primitive identity extension

The existing HIA identity selectors 3680–3694 now also accept the 32
registered primitive element tags: `ti<1..27>` = 1–27, `trit` = 28,
`bool` = 29, `tf<18,9>` = 30, `tf<21,6>` = 31, and `char` = 81.
In v5, tags 32–80 remain reserved and string tag 82 retains its existing behavior.
The separate [CX6D v6 identity-gated extension](complex-cx6d-guest.md)
assigns tags 32–33 and a complex-only r6 convention; it does not change
this v5 ABI.
No selector, image format, identity/backing header, or string ownership
rule changed.

HIANEW continues to receive the signed type/policy tag in r3. Every typed
primitive HIA operation receives its expected absolute element tag in r4;
the protected backing tag remains authoritative and a mismatch traps
`BufferTypeMismatch` before access or mutation. Managed-string HIA
operations ignore r4, preserving the existing string ABI. HREF 3663 remains
element-type agnostic.

The typed calls retain their existing selector and register shapes:
3680 HIANEW, 3681 HIAINFO, 3682 HIALOAD, 3683 HIASTORE, 3684 HIAAPPEND,
3685 HIAPOP, 3686 HIARESERVE, 3687 HIAPUSHADAPT, 3688 HIACOPY,
3689 HIADEEPCOPY, 3690 HIASNAPSHOT, 3691 HIAPUSHMANY, 3692 HIAPOPMANY,
3693 HIASLICE and 3694 HIACAT. Primitive slice, concat, copies and bulk
operations use the already approved ownership and transaction rules;
primitive element words do not add child-object reference counts. Scalar
HIA adaptive push follows the existing 3x, 2x, ceil(1.5x) candidate order.
The host-only primitive heap API's exact-minimum push remains unchanged.

The identity feature gate keeps its existing API name and remains
opt-in. Expanded-v5 compiler calls provide r4 from the statically validated
element type. String calls continue using their existing path and ignore
the register. The default source compiler and all managed-string assignment
behavior remain unchanged.

HREF checks mode before identity. With the new profile, dispatch by
trusted allocation kind: string, managed string array, or primitive
array identity. Valid zero
references (in any of the three modes) are ownership no-ops, but zero
is not a valid parent for any HSA operation. Parent release at count
one validates and aggregates all live nonempty child slots before
mutating or reclaiming the graph; other retain/release operations
do not multiply child edges. No new host ownership mirror, scratch
reservation, frame allocation on release, or trust boundary is added.

Other scalar string services remain string-only; raw HALLOC does not
confer managed kind, and raw HFREE/HLOAD/HSTORE/HRESERVE/adaptive
scalar push cannot bypass the managed representation. Unknown and
widened selector lookalikes trap InvalidSystemCall. Full-width bounds
and tag checks precede narrowing. See the
[D4A reference contract](ternary-vm-v5-managed-string-arrays.md) for
the remaining detailed heap errors and atomicity rules.

## Example

This creates and releases an empty array with capacity three without
constructing any string objects. It can be assembled with the existing
assembler and wrapped in a version-5 image:

```asm
LI r0, 0
LI r2, 3
LI r3, 82
LI r5, 3664
SYS 13
LI r5, 3665
SYS 13
LI r2, -1
LI r5, 3663
SYS 13
HALT
```

## Acceptance and scope

Eleven regression test methods exercise image serialization/reparse,
register preservation, single-step budget/resume, real guest UTF-9T
construction and array lifecycle, duplicate edges, alias parent
retention, load/pop ownership, scalar operations with arrays enabled,
empty objects, gates, full-width selector/tag/index/mode validation,
logical exhaustion, wrong/stale kinds, overflow, raw-service denial,
and aggregate final-release fault atomicity. The complete guest
lifecycle is expected to halt with Unicode scalar U+1F600 and zero
live heap words under both growth-profiling modes. Scratch peak
should be one distinct child. These are test expectations, not
execution evidence until the .NET tests pass.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmStringArrayServiceTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArrayTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

[C4J-D4C](ternary-vm-v5-managed-string-array-growth.md) added heap-only
adaptive relocation. D4D exposes that unchanged transaction to guests.
Existing HSAAPPEND retains its spare-only meaning, and no default flags
change. Selector 3672 was invalid at D4D, then assigned in D5B.

Five additional test methods extend the D4B suite (now sixteen methods).
They check independent profile gates, fixed-capacity no-op reserve and
spare push, exact reserve with duplicate child edges and parent aliases,
all three growth factors and terminal exhaustion, full-width operands,
wrong/stale references, retain overflow before relocation, counter
reconciliation and a guest-constructed UTF-9T lifecycle ending with a
transferred pop surviving parent reclamation. With one 729-word heap
page and an ASCII child, capacity 175/180/240/290 should select
525/360/360/fail respectively, preserving parent identity. With ample
resources the guest lifecycle should halt with U+1F600 and zero live heap
words with profiling on or off. These are predicted test outcomes.

When opted in, GrowthMetrics.Requests and Failures now count raw HRESERVE
and managed HSARESERVE/HIARESERVE guest calls. NoOps, Relocations and copy
work use the existing explicit-reserve counters; metrics reconcile as
requests = failures + no-ops + relocations for guest-only reserve
workloads. Adaptive calls remain separately measured by the host-only
ManagedStringArrayAdaptiveMetrics instance (attached independently of
profileGrowth). Primitive HIARESERVE calls are excluded from this legacy
counter schema. No historical raw-only data or counter schema changes.
Disabled and unknown selectors do not enter these transactions.

D5B added shallow construction. D6B adds deep-copy dispatch without
changes to heap algorithms or profiling schemas. Six new guest test
methods check independent identities and duplicate edge counts, fixed
and growable policy, empty results, full-width ignored operands,
profile-independent execution, bad later child encoding or stale
identity, partial logical exhaustion and physical exhaustion after the
parent would fit, and a guest-built Unicode string surviving release
of both original and copied parents through an owning load. Existing
gate/selector and parent-validation tests now include selector 3675;
3676 remained invalid in that increment (now gated separately by
D7C-2B-2B). The lifecycle should halt at U+1F600 with zero
live heap words, including under single-step budget/resume. The D6B
test expectations require .NET execution before this increment can be
called verified.

Compiler ownership and source mutability/parameter modes remain later
increments. The research toggles are deliberately not defaults here;
a future verified target profile can select the supported features
as a coherent set while retaining the individual controls for
comparative experiments.


## Atomic bulk mutation extension (D7C-2B-2B)

The approved and heap-tested [bulk transaction contract](ternary-vm-v5-managed-string-array-bulk-mutation.md)
is exposed with a separate opt-in runtime capability:

```csharp
var machine = new ExpandedVmMachine(image,
    enableStringServices: true, enableStringOwnership: true,
    enableStringArrays: true, enableStringArrayBulkMutation: true,
    enableAdaptivePush: true);
```

HSAPUSHMANY borrows both inputs and preserves all registers except r1.
The full signed policy is -1 adaptive, 0 spare-only, +1 ceil(1.5x),
+2 double, +3 triple. Adaptive requires its flag even for spare or
empty appends. HSAPOPMANY borrows its source and returns a new owning
suffix in r3, preserving every other register except r1.
A zero-count pop produces a distinct empty parent; release it with
HREF like any other owning result. All mode/count validations use full
words. Trap and resume follow the existing SYS 13 transaction convention.
Selectors 3676 and 3677 are still invalid without the bulk flag; 3678
is unassigned. No compiler lowering or image change in this increment.
