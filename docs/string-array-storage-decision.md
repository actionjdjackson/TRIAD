# D7E-3 storage decision

For subsequent guest and source compilation integration, see [D7E-4B2](ternary-vm-v5-string-array-identity-compiler.md). This document records the D7E-3 heap-only checkpoint.

The [D7E-2 model](string-array-ownership-model.md) distinguishes an alias
from a snapshot. The existing heap has one count per parent. Retaining a
second name for the same parent keeps it alive but does not allocate another
set of child edges. A shallow copy creates a second parent and retains
every nonempty edge. Neither count distinguishes a snapshot from an alias.

## Baseline before changing the heap

The SharingBaseline tests use the existing managed heap API directly.
One grows an array with a retained alias, replaces an element, appends the
array to itself through the alias, pops a child and rebinds one name.
An eager copy supplies the expected snapshot. The other verifies the
one-page limit. A 725-slot array fills 729 words, leaving room for an
extra retain but no room for a second parent. Both tests require full
cleanup. They exercise no new source operator or lazy snapshot mechanism.

## Options for the protected heap

1. Add a separate two-word identity containing a reference count and a
   packed storage handle. Reuse the existing four-word array header and
   payload as storage. A trusted handle-kind check distinguishes identities.
   A mutable alias retains the identity. A snapshot gets its own identity
   with a retained storage reference. A mutation through a shared backing
   must publish to the writer's identity only after successful preflight.
   This preserves the old storage layout and costs an extra handle lookup.
2. Keep length, capacity and policy on the parent and move slots into a
   separately counted payload. This allows direct parent shape reads but
   requires new storage validation, relocation, edge release and accounting.
   The current contiguous header and slot algorithms would need revision.

For option 1, compare two independent values with capacity C and unchanged
children. Count live logical heap words only, excluding immutable children,
identifier tables, kind metadata and physical page effects.

| State | Existing eager copy | Two-word identities |
| --- | ---: | ---: |
| Original alone | C + 4 | C + 6 |
| Original and snapshot before a write | 2C + 8 | C + 8 |
| After detaching at the same capacity | 2C + 8 | 2C + 12 |

A snapshot saves C logical words before mutation relative to eager copying.
It costs four extra words after detachment. At C = 725 the original plus
one identity already exceeds a single page. Keep the old profile available.
These are predictions, not measured performance or an approved ABI.

## Implementation constraints

Keep backing handles private to the new path. Direct mutation through an
exposed backing handle would bypass detachment. Prevent raw access and stale
handle reuse. Validate destination allocation, child counts and frame demand
before publication. Do not copy then mutate in two independently failing
guest calls. Cover the last snapshot disappearing, aliases across growth,
failure on the first write, duplicate children, self-append and normal teardown.

## D7E-3 decision and implementation

The author selected option 1 after the baseline passed. The protected heap
now offers internal identity operations alongside the eager array control.
The compiler, interpreter, image format and guest selectors are unchanged.
The [source forms](string-array-ownership-model.md) remain proposed.

### Ownership

| Protected object | Word 0 | Word 1 | Remaining words |
| --- | --- | --- | --- |
| Identity | Count of owning references to this identity | Packed backing handle | None |
| Backing | Count of identities pointing here | Length | Capacity, signed tag, slots |

Ordinary aliasing retains the identity. A snapshot allocates another
identity and increments the backing count once. Neither operation retains
individual children. Shallow and deep copies get independent storage.
Duplicate nonempty children in a deep copy map to one clone per original.
The last identity release drops exactly one backing reference. Final backing
release validates child multiplicities before freeing any child or parent.

Two lazy host sets track trusted kinds by handle and generation, bounded
by the live identifier count. Neither stores a mirrored link or count.
The invariant checker reconstructs counts from identity words. Raw guest
access and legacy array services reject both new kinds. Low-level host
heap inspection remains available for diagnostics.

### Mutation and failures

A single backing owner permits in-place operations even with many aliases.
Reserve and growth can relocate that backing while preserving its handle.
When several identities share storage, writes project the final live
slots and preflight the entire replacement. A write of the identical
handle, a satisfied reserve, an empty append and a zero-count suffix
do not detach. The suffix operation still returns a new empty identity.

Self-append reads the original slots before publication. Shared scalar pop
retains an owning result. Shared bulk pop plans the shortened backing,
suffix backing and suffix identity together. An exclusive bulk pop moves
the suffix edges without retaining them. Fixed capacity still forbids
growth. A failed allocation leaves the link, old contents and counts intact.

The synchronous batch planner replays sparse slots without a capacity-sized
copy. Temporary state includes distinct nonempty child multiplicities,
the allocator's first-fit shadow and the union of required cold pages.
The cold set stops at the free-frame budget plus one. Deep copies also
use the existing distinct-child plan. Host scratch and lookup time are
outside the logical word figures. Legacy operation counters do not
measure every identity operation.

### Checks

The 100-slot regression measures 106 live logical words for one identity,
108 with a snapshot and 212 after changing one slot, excluding the separately
allocated string. It checks profiling both off and on. A seeded 2,000-step
test compares five heap bindings with eager lists after each operation.
Additional cases cover exhausted frames and identifiers, failed publication,
count overflow, stale handles, growth, transfers and reclamation.

```sh
python3 -B scripts/check_string_array_ownership.py
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArray
dotnet test -c Release
```

The Python model and C# tests can run independently. The heap cannot
enforce source-level immutability or distinguish a temporary compiler
owner from a source alias. The compiler must select retain, snapshot
or explicit copy at each boundary. Guest ABI and source integration
require a separate decision before enabling the proposed semantics.

A separate temporary integration harness replayed the D7E-2 seed 71202
(1,000 traces of 100 steps) against the C# heap. It compared all five
bindings and operation outcomes with the eager oracle after each step.
All 100,000 matched and final live words were zero. The harness enforced
immutable binding checks, implemented rebinding and converted each
string result to a value before comparison. It used one pooled child
per distinct nonempty text. This check covers value behavior. The
dedicated C# tests check handle topology and counts. The temporary
harness is outside the patch and the commands above run the independent
suites only.
