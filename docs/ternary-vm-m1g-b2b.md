# M1G-B2B · Owned raw extents and reference-free word objects

December 27, 2026. After acceptance of [M1G-B2A](ternary-vm-m1g-b2a.md),
the author approved all eight family-6 bindings below. This is the
next isolated M1 processor execution checkpoint of the
[frozen P1–P4 contract](ternary-vm-m1a/contract.md).

**Hypothesis:** the existing protected page and managed-lifetime
transactions can be reached by actual guest instructions through the
non-nested service frame, with no new raw-address bridge, unchanged
denial precision and no import of the classic or expanded VM executor.

## Bound guest ABI

All requests use SYS 13, selector in r5. Every admitted attempt costs
one guest step. Success changes only the declared output registers.
Denial is a precise trap at the SYS instruction, not an r1 status.
The caller's root and credentials are selected by the kernel, not
by an input register.

| Selector | Service | Inputs | Outputs on success |
|---:|---|---|---|
| 4375 | CopyWords (B1) | r0 raw source, r2 raw destination, r3 positive word count | None |
| 4376 | RequestPages | r0 positive page count, r2 data rights (-1, 0, +1) | r0 owned extent receipt; r2 page-aligned base |
| 4377 | ReleasePages | r0 owning raw extent receipt | r0 cleared |
| 4378 | CreateObject | r0 type 27, r2 positive word length, r3 placement word address | r0 owned object handle |
| 4379 | RetainObject | r0 live object reference (borrow or owner) | r2 additional owner |
| 4380 | ReleaseObject | r0 owning object reference | r0 cleared |
| 4381 | MoveOwner | r3 source register index, r4 destination register index | source cleared; destination owns source token |
| 4382 | ObjectLoad | r0 live type-27 object reference, r3 word offset | r2 scalar word |
| 4383 | ObjectStore | r0 live type-27 object reference, r3 word offset, r2 scalar word | None |

MoveOwner accepts only r0, r1, r2, r6, r7 and r8 as source or
destination; the two index registers and the selector cannot be
consumed by the request. A valid owning self-move is a no-op.
An ordinary MOVE copies a validated borrow and cannot duplicate an
owner (the established self-MOVE preserves ownership).

The existing frame checks the continuation before any mutation,
captures the caller bank including protected tags, and validates
its return against the exact saved context. Only the decoder can
select these eight new request kinds; the synthetic host harness
continues to admit only Probe and Copy. No arbitrary return callback,
output mask, foreign root, or guest-selected privilege is added.

## One checked local identity namespace

Implementation choice: both extent and object receipts use the existing
12-trit slot and 15-trit generation fields and the same deterministic
lowest-free-slot table. A protected slot discriminator identifies an
extent by its exact private mapping receipt rather than a managed
backing. An extent has exactly one owning token: it may move, be
borrowed or be released by its owner, but cannot be retained, inserted
into a managed graph, or used as an object. Numeric equality grants no
authority. Releasing an extent invalidates all borrows immediately,
advances/retire-checks the slot on reuse, and removes the entire raw
mapping. Extent allocation does not consume a slot on failure.
Correlated register and raw extent ownership is checked by the
existing protected invariant checks, and an extent cannot have two
live slot receipts.

Managed objects preserve the existing independent backing and pin
lifetime: multiple retained tokens can own a single slot, and final
local release invalidates borrows while a kernel pin can hold the
backing. A consuming move replaces the token without changing the
count, and stale copies of that token cannot release anything.

RequestPages searches for the lowest contiguous private page range;
existing code, raw mappings, managed pages, stack and guard are
excluded. Global installed commitments are charged for the complete
extent, but frames are rented only on writes. Data rights retain
their existing meanings and no requested page is executable.
Release scrubs any attached frame and does not materialize untouched
pages. Code, stack and manually reserved/managed pages cannot be
released through this service.

CreateObject accepts only the reference-free type-27 single-word
element layout (no headers, logical length equals extent words).
The caller proposes the exact placement; the checked arena rejects
overlapping live objects and any incompatible raw/code/guard page.
Compatible adjacent managed objects can share a page commitment.
The raw address is not an alternative object reference. Scalar
ObjectLoad/ObjectStore resolve live protected provenance, check the
type and logical word offset, then use existing page-backed word
operations. Loads from untouched payload return zero; a denied
first write leaves the previous demand-zero state and all owners intact.

Request shape and numeric owner restrictions are checked before
publication; reference operations check live identity and type before
performing an operation. A numeric operand cannot consume or expose
an owner. Unbound selectors, reserved transfer registers, invalid
counts/rights, type/offset mismatch, invalid/stale/foreign references,
borrow-only release, owner-overwriting outputs and resource denials
do not publish a prefix of their operation. Internal diagnostics
HandleLimitExceeded, ReferenceOverflow, ObjectBounds and
ObjectTypeMismatch are named host-reference statuses, not new
numerical TRAP immediates. Existing M1F-B1 placement conflicts
retain MemoryLimitExceeded. Host metadata allocations remain outside
the modeled frame provider and physical ALU/metadata work is unmeasured.

All other family-6 selector assignments remain unbound. Quota
delegation, sharing grants/revocation, graph layouts in guest code,
guest ownership spills, typed entry and source-to-M1 lowering are
separate gates. No compatibility/legacy executor modifications or
new image version are introduced.

## Runnable example

```sh
dotnet run --project tools/TernaryVm.M1 -c Release -- \
  run examples/ternary-vm/m1-owned-object.tvm \
  --memory-words 1458 --max-steps 15
```

The 15 encoded instructions create a two-word managed object at
word 729, store and load 42 at offset one, release the owner,
move the scalar result into r0 and halt. Expected diagnostic:
`HALT result=42 steps=15`. Two installed pages suffice
(code plus one managed page); no heap owner remains on HALT.

## Verification

The independent standard-library Python reference uses abstract
register tuples, a flat set of committed pages, explicit relative
object payload dictionaries and independently derived generation/owner
state. Eight traces with seed 20261227 execute 3,440 actual encoded
instructions in the C# replay. Every row compares status, PC, attempted-step
accounting, all register words and provenance/owner flags, protected
frame balance, committed and resident pages, live slot/owner/backing
counts and nonzero managed payload count. Denials are recovered only
by the trusted continuation. Each trace ends with full context
teardown and zero remaining commitments/residency.

| Attempt result | Count |
|---|---:|
| Success | 2,332 |
| AccessDenied | 258 |
| InvalidHandle | 171 |
| InvalidSystemCall | 97 |
| MemoryLimitExceeded | 10 |
| ObjectBounds | 26 |
| ObjectTypeMismatch | 115 |
| OwnershipViolation | 431 |
| Total | 3,440 |

Dedicated tests exercise lowest-fit allocation around unrelated
raw/managed pages, read-only access, materialized frame scrubbing,
generation-checked reuse, consuming token replacement, private-root
isolation and PID reuse, pin-held orphans, injected frame rental
failure and successful retry, and invalid continuation before
allocation. The unknown-selector control moved from 4384 to 4385 in M1H-B.

```sh
python3 -B verification/m1g-b2b/generate.py |
  diff -u verification/m1g-b2b/vectors.tsv -
python3 -B -m unittest discover -s verification/m1g-b2b -p 'test_*.py' -v
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~M1OwnershipService|FullyQualifiedName~M1InstructionExecution'
dotnet test TRIAD.slnx -c Release
git diff --check
```

## Acceptance record

Linux x64, .NET 10.0.100. Isolated M1 build: zero warnings/errors.
All ten independent M1E-A/B/C, M1F-A/B1/B2, M1G-A/B1/B2A/B2B
fixtures reproduced byte-for-byte and all 17 Python model tests
passed.

The unfiltered Release solution run passed 2,225 tests with zero
failures and eight environment-dependent skips. Two additional
targeted tests and receipt-authority invariant checks were then added.
The final focused Release run passed all 16 tests (including the
nine preexisting integer execution tests) and the unfiltered final
TernaryVm.Tests run passed 1,055 with zero failures and one skip.
Aggregate final project coverage across the full solution and final
VM rerun: 2,227 passed, zero failed, eight skipped (TernaryAlu 30,
TernaryVm 1,055 + 1 skip, TIR 1,074 + 7 skips, TRIAD.Float 55,
TRIAD.Text 13). The skips are seven platform-dependent native/AOT
cases and the unconfigured external simulator. This is aggregate
coverage, not a claim that the earlier full solution command included
the two subsequently added tests.

The standalone example returned `HALT result=42 steps=15` with two
pages; with one page it precisely stopped at `TRAP MemoryLimitExceeded
at pc=4 steps=5`. The initial parallel no-restore build gave a
nondiagnostic build failure; a serialized restore/build succeeded.
The author reported B2B passing. No commit, tag or publication was made here.

[M1H-A](ternary-vm-m1h-a.md) adds local quota enforcement and trusted delegation,
followed by M1I (grant lifecycle) and M1J (modeled metadata/P5
compatibility gates). This checkpoint is not M1 completion.
