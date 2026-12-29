# M1E-B · Backing lifetimes, kernel pins and relocation

December 27, 2026. M1E-A was reported passing on the author's Mac.
[M1E-A](ternary-vm-m1e-a.md) established protected local handles and owner
tokens under the approved [M1A P2 contract](ternary-vm-m1a/contract.md).
M1E-B joins those slots to a private backing arena in the isolated M1
host-reference core. The existing legacy and expanded-v5/v6 executors,
image formats, selector bindings, source semantics and compiler are unchanged.

## Implemented contract

- A trusted installation validates the descriptor, checks its extent within
  the private logical arena, checks the next available local slot, and
  reserves a disjoint backing before publishing the slot. A rejected
  placement does not consume a slot/generation. Each committed backing
  has an authoritative descriptor, local-slot lifetime hold, and zero
  initialized contents. The reference arena stores nonzero 27-trit values
  sparsely at their logical word addresses.
- The backed default table is used by the trusted process directory.
  Each process incarnation has its own arena; the M1E-A reduced-capacity
  metadata-only constructor remains for its established standalone replay.
  Backing-aware tests use a separate bounded constructor.
- Retaining/borrowing a valid tagged reference increases or preserves
  its existing local ownership as specified in M1E-A. All live aliases
  resolve the same *current* descriptor, not copied base/extent snapshots.
  Controlled relocation validates the destination extent, denies moves
  while pinned (including identical-base requests), denies overlap with
  unrelated extents, and allows overlap with the source itself. Stage its
  nonzero payload, clear the previous addresses, write the translated values
  and change the descriptor once. The local handle word, slot, generation,
  provenance, owner count, type, extent and logical length remain unchanged.
  An unpinned same-base move is a no-op.
- A kernel pin is a distinct capability registered by the trusted arena,
  not an owning local handle, not a numeric word, and not a guest
  register. Pinning a live reference creates a lifetime hold without
  incrementing the local owner count. Validate membership, active state
  and backing identity on every pin operation; forged, foreign, consumed
  and cancelled pin capabilities reject. The reference arena admits at most
  the configured pin limit (default positive 27-trit maximum).
- Last ordinary release immediately invalidates the local slot and its
  borrows. Return the final **local** descriptor notification as in
  M1E-A; this notification is not permission to reclaim the backing.
  If any pins remain, the backing, logical extent and values survive and
  can be accessed only using an authorized pin. A new local allocation
  may advance/reuse the slot but cannot overlap the pinned backing.
  Releasing any nonfinal pin preserves the other pins. Reclaim exactly
  once after the local hold and all pins disappear; clear the extent's
  nonzero words before reusing its addresses. Retiring a last-generation
  local slot does not prevent final backing reclamation.
- Process teardown invalidates all local tokens, removes their local holds,
  cancels every remaining registered pin including orphaned pinned backings,
  and reclaims all private extents. Exit is incarnation-checked and close
  is idempotent. Equal numeric PIDs, handle words and logical addresses
  in a replacement or another context do not confer access to old
  backings or pins.

### Host-reference rejection boundary

For backed ordinary operations, resolve the complete M1E-A local capability
before inspecting its backing. For pin operations, resolve membership and
active state first. Check word offset or destination geometry before the
lifetime or placement check. Return `ObjectBounds` for a valid reference
with an invalid offset/destination inside this private-arena API;
`ObjectBusy` for a valid relocation blocked by pins;
`MemoryLimitExceeded` for occupied placement; `HandleLimitExceeded`
for an otherwise valid allocation with no local slot; and
`ReferenceOverflow` for pin/owner-limit rejection. A descriptor malformed
at the architectural level or a non-27-trit value supplied by trusted host
code throws an argument exception; no guest trap ABI is assigned here.
Modeled denials preserve payload, owner/pin counts, slot generation state,
descriptor, and reclamation count.

### Important scope limitations

This is a **private sparse logical-word arena**, not a physical frame
allocator, modeled protected-metadata engine, complete kernel or native
ternary hardware. It uses host data structures, including an absolute-word
dictionary and protected host capability objects. The bounds are logical,
not installed-word commitments; host allocation exceptions remain outside
the simulated guest-fault model. There is one local slot per backing in the
current private-arena implementation (many ordinary owner tokens and
borrows can alias it). Shared backings across slots/contexts and grants
remain deferred to their reviewed kernel stages. No raw guest managed
memory access is granted: word access methods are trusted host probes over
the complete allocated extent, not typed object/array APIs. Reference-tag
storage, child graphs, retaining stores, interprocess mapping permissions,
privilege transitions, actual page-copy work and physical residency are
still open. This checkpoint does not claim P2, P4 or P5 completed as a
whole.

## Independent verification

[The dense-memory oracle](../verification/m1e-b/generate.py) uses bounded
Python lists of words, explicit local slots and independent backing/
pin identities. It does not import the M1E-A implementation or C# code.
Seed 20261228 generates eight 300-operation scenarios with two contexts
per scenario: 24 logical words, four slots and three pin/owner capacity
limits. Alternating scenarios seed the first slot immediately before
its final generations. The mandatory prefix exercises successful moves
with overlapping extents, pinned-move denial, last-owner invalidation,
foreign pin denial, blocked orphan placement, final reclamation and
zeroed reuse. Random operations mix allocation, reads/writes (including
zero and full signed 27-trit endpoints), relocation, borrowing, retaining,
release, pinning, unpinning, raw numeric references and pin access.

| Outcome | Count |
|---|---:|
| Success | 1,061 |
| InvalidHandle | 521 |
| ObjectBounds | 349 |
| MemoryLimitExceeded | 141 |
| HandleLimitExceeded | 130 |
| ReferenceOverflow | 76 |
| ObjectBusy | 73 |
| OwnershipViolation | 49 |
| Total | 2,400 |

For every operation, both context ledgers and every reachable backing's
base, extent, ordinary-owner count, pin count and complete contents are
compared to the dense oracle. The production replay obtains those
contents exclusively through checked live local references or pin
tokens; the protected invariant checker reconciles accessible backings,
local slots, nonzero words, live extents and pins. Invalid operations
publish no output reference or pin and leave the input unchanged.
Each scenario closes both contexts and checks complete reclamation.
Five focused tests additionally exercise two-pin survival, double
unpin/foreign/forged-pin rejection, overlapping move with multiple
retained aliases, descriptor/payload invariance on rejected moves,
actual PID reuse and teardown cancellation, pin capacity, exact
architectural retirement, failed installation without consuming a
generation, zeroing and final logical address boundaries. The M1E-A
and original expanded handle tests are retained.

```sh
python3 -B verification/m1e-b/generate.py |
  diff -u verification/m1e-b/vectors.tsv -
python3 -B -m unittest discover -s verification/m1e-b -p 'test_*.py' -v
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~M1LocalHandle|FullyQualifiedName~M1Backing|FullyQualifiedName~ExpandedVmHandleTests'
dotnet test TRIAD.slnx -c Release
git diff --check
```

## Acceptance evidence

Linux x64 host-reference verification: the standalone M1 core Release
build completed with zero warnings and errors; independent fixture
regeneration matched byte-for-byte and its Python test passed. The
previous D7E and CX6 Python regression suites passed 36 and 12 tests,
respectively. All 17 focused VM tests passed. The full Release suite
completed with these results:

| Suite | Passed | Failed | Skipped |
|---|---:|---:|---:|
| TernaryAlu | 30 | 0 | 0 |
| TernaryVm | 993 | 0 | 1 |
| TIR | 1,074 | 0 | 7 |
| TRIAD.Float | 55 | 0 | 0 |
| TRIAD.Text | 13 | 0 | 0 |
| Total | 2,165 | 0 | 8 |

The skipped tests comprise seven platform-dependent native-build/AOT
tests and the externally configured simulator test. These results do not
claim Mac-native or external-simulator acceptance. The author's local
acceptance run was pending at handoff; the author subsequently reported
that M1E-B passed on macOS. No milestone commit or tag is created here.

## Next checkpoint

[M1E-C](ternary-vm-m1e-c.md) implements transactional owning-store
replacement, incoming retain before outgoing release, self-replacement,
duplicate child multiplicity, reference-overflow and failure rollback,
and acyclic graph checks. It verifies that a pin-held parent preserves
its owning child edges until final backing reclamation, not merely until
its local slot is removed. Future tagged storage and service binding
remain subject to separate review. Later M1F–J requirements remain as sequenced in
[M1E-A](ternary-vm-m1e-a.md) and the [roadmap](roadmap.md).
