# M1E-C · Transactional object-graph ownership

December 27, 2026. The author reported that M1E-B passed on macOS.
[M1E-A](ternary-vm-m1e-a.md) introduced protected local slots, and
[M1E-B](ternary-vm-m1e-b.md) made backing lifetimes independent of local
slots while pinned. M1E-C implements the next retaining-store and acyclic
ownership checkpoint in the isolated M1 host-reference core, following the
[frozen P2 contract](ternary-vm-m1a/contract.md). It does not modify the
existing legacy or expanded-v5/v6 executors, their image formats, compiler,
TIR, source syntax or selector bindings.

## Implemented contract

A trusted installation request can declare distinct, in-bounds owning field
offsets in its logical extent. The ordinary installation overload still
creates a scalar-only extent; null-valued reference fields begin empty but
remain protected. A malformed layout is rejected before any local slot or
backing is published. Owning field contents are protected host reference
metadata indexed by backing identity and relative word offset. They do not
share the raw-word dictionary.

- A typed owning load returns null or a **borrow**, never an existing owner
  token. The incoming reference for a store must be canonical null or a
  valid tagged local capability. An untagged nonzero number, a consumed
  owner, or a foreign, stale or forged capability cannot be stored.
- Raw numeric reads and writes to declared owning fields are denied,
  including through a pin and when the field contains null. Typed loads and
  stores to scalar offsets are also denied. No dynamic retyping or guest
  layout service is introduced. Layout validation itself does not impose a
  source-language type or assign a new registered object tag.
- Each nonnull field owns one distinct registered child token. Two fields
  may reference the same child and count as two owners; a shared descendant
  can have multiple parents. A valid same-child replacement preserves its
  existing token and counts, even at the ownership limit.
- A single-parent batch of distinct offsets is preflighted in request order.
  Check parent provenance, field bounds/layout and duplicate destination,
  incoming provenance, cycle formation and cumulative incoming retain
  headroom. Null is a valid clearing value. No modeled rejection publishes
  an owner, changes a field, frees backing, or consumes a generation.
  All changed nonnull incoming edges are retained before publishing field
  replacements; only then are displaced edges released. Include duplicate
  child multiplicity when bounding new owner counts. Even if final counts
  would fit, reject a transaction that cannot fit the intermediate retain
  phase. No change in counts is required for unchanged fields.
- A new edge that would make a strong ownership cycle is rejected, including
  self-edges. With an existing DAG and only one parent being modified,
  checking reachability from each new child to that parent is sufficient:
  a path witnessing a cycle cannot require the parent's outgoing edges
  before it first reaches the parent.
- When the last ordinary owner of a slot disappears, release the local
  authority immediately as in M1E-B. Outgoing edges belong to the backing,
  not the local slot. A pin-held orphan keeps all children alive and a
  trusted pin can load those fields as borrows. The pin is not authorization
  to mutate the owning layout. When the final hold disappears, reclaim
  the parent and release each outgoing edge once. Descendant reclamation
  runs through an iterative work queue; do not recursively traverse the
  host stack. The same lifetime rule applies when a child itself is pinned.
- A move preserves the owning field layout and every edge because they
  are relative to the protected backing identity. Process teardown consumes
  all local tokens (including edge owners) and cancels all pins, including
  orphaned parents. Whole-context teardown invalidates all authority at
  once; it does not double-release each outgoing edge.

### Rejection and accounting boundary

The host result status is unchanged from M1E-B: invalid reference or
foreign/stale pin is `InvalidHandle`; out-of-extent offset is
`ObjectBounds`; wrong field kind, repeated offset or a cycle-forming
store is `OwnershipViolation`; insufficient incoming retain headroom is
`ReferenceOverflow`. The trusted descriptor's architectural validation
continues to throw on malformed values, and host allocation exceptions
are outside the modeled fault boundary. No guest trap numbers are assigned.

The existing `TotalOwners` includes both external owner tokens and
non-null edge tokens. `OwningFieldCount` counts declared fields including
null; `OwningEdgeCount` counts nonnull fields including duplicates.
`NonzeroWords` still counts only raw scalar words; field metadata is not
charged as a measured physical word transfer. The invariant checker
reconciles local slots and backings, unique valid edge tokens, layout/raw
exclusion, and acyclicity via an iterative topological check of **all**
live backings, including pinned orphans. Counts are not performance
or physical-memory metrics.

### Deliberate scope limits

This is a single private context and trusted host-reference layout; it
is not a packed/tagged physical metadata implementation, a guest
instruction, a language class type or a general garbage collector.
The public guest contract for tag storage, typed layout assignment, field
types, cross-context grants and fault delivery is still separate.
Only a single-parent batch is transactional here; multi-parent
transactions, weak references and cycle collection need separately reviewed
semantics. The current reference arena is serialized and uses host
collections for traversal, staging and authoritative host state;
no physical space, cycle latency or energy claims follow from this work.
Existing source value-copy rules and the opt-in array profile are unchanged.

## Independent verification

The [model](../verification/m1e-c/generate.py) uses ordinary root references,
explicit graph adjacency, recomputed incoming-degree/owner counts and a
fixed-point reclamation sweep. It does not use per-edge tokens, the
implementation's iterative release queue, or the M1E-A/B oracle.
Twelve deterministic scenarios of 300 operations use seed 20261227, a
21-word private arena, five local slots, a four-owner limit, a three-pin
limit, and objects with two owning fields and one scalar word.

| Outcome | Count |
|---|---:|
| Success | 1,436 |
| InvalidHandle | 581 |
| ObjectBounds | 443 |
| MemoryLimitExceeded | 169 |
| HandleLimitExceeded | 231 |
| ReferenceOverflow | 86 |
| ObjectBusy | 27 |
| OwnershipViolation | 627 |
| Total | 3,600 |

Every denial preserves the modeled state. The live C# replay compares
status, returned words, complete backing/slot/pin/count ledgers, every
field (including null), all scalar contents and cascading reclamation
after every operation. The replay discovers descendants through checked
borrows or pins; it cannot read the protected dictionaries directly.
Each scenario closes the context and reconciles zero remaining authority.
The deterministic prefix covers duplicate edges, transactional late-cycle
denial, self-replacement at capacity, raw overwrite rejection, relocation,
orphan pin loads and cascading final unpin.

Seven targeted tests additionally cover a shared diamond, transient
multiplicity overflow despite a net-neutral replacement, foreign and
consumed capabilities, two-pin lifetime and slot reuse, rerooting a
descendant before releasing an ancestor, denied layout publication,
teardown and iterative reclamation of a 4,096-object chain.

```sh
python3 -B verification/m1e-c/generate.py |
  diff -u verification/m1e-c/vectors.tsv -
python3 -B -m unittest discover -s verification/m1e-c -p 'test_*.py' -v
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~M1Ownership|FullyQualifiedName~M1Backing|FullyQualifiedName~M1LocalHandle|FullyQualifiedName~ExpandedVmHandleTests'
dotnet test TRIAD.slnx -c Release
git diff --check
```

## Acceptance evidence

Linux x64, .NET 10: the standalone M1 core Release build passed with
zero warnings/errors. All three M1E Python fixture generators reproduced
byte-for-byte and their model tests passed. The focused .NET suite passed
25 tests (eight new ownership tests and 17 existing local-handle/backing
and expanded-VM handle regressions). The full Release suite passed:

| Suite | Passed | Failed | Skipped |
|---|---:|---:|---:|
| TernaryAlu | 30 | 0 | 0 |
| TernaryVm | 1,001 | 0 | 1 |
| TIR | 1,074 | 0 | 7 |
| TRIAD.Float | 55 | 0 | 0 |
| TRIAD.Text | 13 | 0 | 0 |
| Total | 2,173 | 0 | 8 |

The eight skips are seven platform-dependent native-build/AOT tests
and the external simulator test. An initial parallel MSBuild invocation
was blocked by the validation host's named-pipe/socket permissions; the
subsequent serialized runs (`-m:1 -nodeReuse:false -p:UseSharedCompilation=false`)
completed successfully. The author-side Mac acceptance gate remains open.
No milestone commit or tag has been created.

## Next checkpoint

[M1F-A](ternary-vm-m1f-a.md) implements context-local memory rights, checked
logical-address translation, cross-page copy preflight and configurable
private commitment/accounting. M1F-B is the integrated managed-memory and
stack/guard checkpoint.
The full M1E-A sequencing remains in force, including reviewed guest/tag
service binding and modeled metadata. The [OOP research track](oop-roadmap.md)
builds on this ownership foundation but is deliberately separate from
initial M1/OS closure.
