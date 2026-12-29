# M1 resumption · M1E-A protected local slots

December 27, 2026. Start of the full M1E–M1J closure track after the
author reported passing CX6F on macOS. This checkpoint is a host-reference
metadata foundation, not a new VM image version, guest ABI, privilege
mechanism or completed M1 OS. The authoritative contract is
[M1A v1](ternary-vm-m1a/contract.md). The [M1D Phase 4 report](../verification/m1d-completion/REPORT.md)
remains a historical snapshot, not a current status report.

## Reconciled acceptance boundaries

| Frozen requirement or probe | Current implementation/evidence | Remaining work |
|---|---|---|
| P1 / B–C | M1B legacy refactor and M1C/E expanded address, sparse pages, fixed frame pool; M1D single-address-space execution and heap checks | Global commitment versus residency, configurable installed capacity, moving guard, complete rights and multiple address spaces; repeat C at both specified capacities |
| P2 / D–E | v5/v6 local handle allocator, relocation, protected array/string ownership; CX6 pair arrays and COW. M1E-A adds the new reserved-zero codec, incarnation-bound local slots, owners, borrows and full-width non-wrapping retirement | Backing registry, pins, object placement, owning stores and acyclic graphs, per-object rights and typed tag propagation; guest integration |
| P3 / E–G | Existing v5/v6 checked single-machine SYS 13, access diagnostics, rejection/rollback. M1E-A rejects foreign provenance even for equal numeric IDs | Cross-context page permissions and atomic copy, trusted User/Supervisor/Kernel entry/return, credentials, saved frames, separate kernel stack, deterministic faults, scheduler and recovery |
| P4 / H–I | Local heap/frame counters and allocator fragmentation tests, protected identity sharing within a single machine (not shared process grants) | Four distinct ledgers, delegation ceilings, quota assignment, mapping rights, grants/revocation, teardown, one-writer publish/acquire |
| P4 / J | Existing packed allocator and isolated protection metadata research | New reviewed full-M1 modeled-memory codec and identical host/model traces, limits and vector workload |
| P5 | Existing legacy and expanded image/execution gates and regression tests. M1E-A project has no dependency on the legacy VM assembly | Separate complete executables, structural and trace comparison, legacy all-version behavior and paired timing/distribution evidence |
| Above-heap M1D V1 / CX6 | M1D V1 generated Sys13/source/string comparisons and CX6F independent complex source/guest/budget verification passed on author's Mac | Do not rerun as unfinished implementation; keep regressions passing |
| External simulator | Strict existing compatibility test, no simulator execution in this environment | Run with the authorized simulator installed/configured using the existing test; record result |

### Why an isolated core?

The current experimental `ExpandedVmHandle` accepts ID 0 with nonzero
generation and the existing v5/v6 machine validates packed numeric handle
values. The M1A contract expressly reserves any non-null encoding with a
zero field and requires protected provenance. Changing existing IDs or
silently treating old numeric values as tagged references would violate
previously verified image/heap behavior. Instead, add
`tools/TernaryVm.M1.Core`, a separate reference foundation with only a
build dependency on `TRIAD.Architecture`. No existing executable loads or
calls the new foundation, no existing VM core depends on it, and existing
v1–v6 behavior, tags and selectors are unchanged. This begins the
structural separation for P5 but does not establish its final acceptance.

## Implemented P2 subset

The kernel-local table exposes trusted host methods only, internal to the
new assembly (with a test friend assembly). Host C# is trusted; this is
not a defense against malicious host reflection or code. Guest instructions
and the scheduler are not connected to this implementation.

- Encode/decode the approved balanced 12-trit local slot and 15-trit
  generation fields in a 27-trit integer word. ID and generation are both
  nonzero except canonical null; 531,440 usable slots and 14,348,906 maximum
  generation. The full word range is checked before narrowing.
- Create one distinct protected incarnation per context creation. A numeric
  PID can be reused after teardown, but cannot recreate incarnation
  identity. Tags bind the exact incarnation, local slot and generation;
  validate the tag and its encoded word against the current live slot before
  exposing a descriptor. Numeric construction clears provenance; identical
  numbers in another context do not authorize access.
- A trusted installation returns an owner. Plain authorized borrow does
  not increment ownership. Retain issues a counted owner capability;
  validate issued-token membership as well as its tag. Move transfers
  ownership without increasing the count, invalidates the old token and
  clears the source. A duplicate host token cannot create another owner.
  Release consumes a valid owner; borrowed values cannot release it.
  Check the architectural positive 27-trit ownership limit before retain.
- Last local release invalidates every borrow through that slot and yields
  its local-release descriptor exactly once. Choose the lowest available
  slot and advance generation on reuse; free the last generation by
  retiring the slot permanently in its incarnation. A rejected
  installation or retain does not consume a generation/token.
- Trusted process exit invalidates every tag and yields one local-release
  descriptor per live slot in slot order. Close is idempotent. Reusing a
  numeric PID cannot authorize stale values.
- The reference table tracks live, available and retired slots plus owner
  counts, and exposes a host invariant checker. Seeds and reduced capacity
  or owner ceilings exist solely in the friend-test constructor for exact
  retirement/overflow probes; the default uses the frozen limits.

**Boundary:** an installed descriptor is already validated by trusted host
geometric checks (positive type and in-range extent/length), not created
by a guest. The future kernel arena must check authority, registered
type/layout, placement, nonoverlap and resource reservations before
installation. Host-side owner capability sets model counted ownership;
they do not allocate 27-trit protected metadata words or imply enough
host RAM to reach the mathematical owner ceiling. A final **local**
release notification does not yet free backing memory, since pins,
grants, backing lifetime and payload allocation are separate. Host
allocation failures in these reference collections are not translated
into modeled guest capacity faults. No reference-tag storage, guest
register/stack move integration, typed store/child replacement, pin,
relocation or graph operations are added here.

## Verification

The [independent Python oracle](../verification/m1e-a/generate.py) uses
small linear slot tables and sets of owning tokens, not the C# implementation
or the older v5/v6 allocator. It encodes balanced fields by centered
residues. Fixed seed 20261227 generates 8 scenarios with 300 operations
each, two contexts per scenario (5 slots each, ownership limit 3 to drive
overflow), alternating ordinary and near-retirement slot generations. The
mandatory prefix creates equal numeric handles in two contexts and attempts
foreign access. Randomized steps mix install, borrow, retain, release,
move, inspect, raw numeric copies and duplicate host capabilities; failure
states are checked after every operation.

| Independent replay outcome | Count |
|---|---:|
| Successful operations | 1,268 |
| Invalid/foreign/stale handle | 411 |
| No local slot | 406 |
| Ownership violation | 221 |
| Reference overflow | 94 |
| Total | 2,400 |

Every C# replay row compares outcome, returned word, inspected owner count
or final-local-release flag, as applicable, plus live/retired/free-slot
and owner-count ledgers for both contexts; rejected operations preserve
inputs and publish no result. Separate focused tests check all four packed
example values, both symmetric field boundaries, reserved fields, forged
tags/tokens, actual PID reuse, move/retain/release, exact maximum
generation, lowest available slot, teardown, and the new foundation's
lack of a legacy VM dependency. No external simulator or guest instruction
execution occurs in this replay.

```sh
python3 -B verification/m1e-a/generate.py |
  diff -u verification/m1e-a/vectors.tsv -
python3 -B -m unittest discover -s verification/m1e-a -p 'test_*.py' -v
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~M1LocalHandle|FullyQualifiedName~ExpandedVmHandleTests'
dotnet test TRIAD.slnx -c Release
git diff --check
```

## Observed validation

The focused suite passed all 11 tests (seven new M1 local-handle tests
and four existing expanded-VM handle regressions). The Python fixture
reproduced byte-for-byte and its model test passed. Earlier Python model
regressions also passed (five M1D V1, 36 D7E-4E4CD, 12 CX6). The isolated
M1 project built standalone with zero warnings/errors; its dependency
manifest lists only itself and TRIAD.Architecture.

Full Release regression on the Linux .NET 10 validation host:

| Project | Passed | Failed | Skipped |
|---|---:|---:|---:|
| TernaryAlu.Tests | 30 | 0 | 0 |
| TernaryVm.Tests | 987 | 0 | 1 |
| TIR.Tests | 1,074 | 0 | 7 |
| TRIAD.Float.Tests | 55 | 0 | 0 |
| TRIAD.Text.Tests | 13 | 0 | 0 |
| **Total** | **2,159** | **0** | **8** |

Seven platform-dependent executable/NativeAOT tests and the unconfigured
external simulator test were skipped. The Mac-side full run remains the
author acceptance gate for this checkpoint. The author subsequently reported
that M1E-A passed on macOS (individual Mac counts not provided);
[M1E-B](ternary-vm-m1e-b.md) adds backing lifetime and pin semantics.

## Sequencing after M1E-A

1. M1E-B: protected backing ownership/lifetime, pins and validated relocation.
   Local release and backing release are distinct; prove that a pinned
   object loses local user authority yet survives until its last pin ends.
2. M1E-C: transactional retaining stores/rerooting and acyclic graph checks,
   then hook up authoritative tag storage within a reviewed new kernel path.
3. M1F: context-local rights/translation and cross-page copy with denial on
   the final word, global unique page commitment and configurable backing
   geometry. Preserve v5/v6 image and execution paths.
4. M1G: protected context credentials, User/Supervisor/Kernel transitions,
   separate kernel stack, saved continuation validation, precise faults and
   trusted recovery. Before M1H, review the proposed service binding and
   collision audit (no selector, register or guest ABI changes yet).
5. M1H/M1I: quota/delegation and grant lifecycle including surviving
   recipients, revocation, publish/acquire and four-ledger checks.
6. M1J: reviewed modeled metadata codec and cross-region three-vector
   workload; complete P5 distribution and measurement gates alongside this
   track. External simulator verification may run in parallel when available.

These are bounded engineering checkpoints within the already approved
architecture, not a claim that the new M1 executor, operating system or
hardware exists.
