# M1J-F delegated private placement

The [M1A P3 contract](ternary-vm-m1a/contract.md) allows a supervisor to
request memory for a subordinate. The kernel uses an existing
[M1H-B delegation](ternary-vm-m1h-b.md). The two approved operations
use SYS 13 and r5. All registers outside the stated outputs are preserved.

| Selector | Caller | Inputs | Successful outputs |
|---|---|---|---|
| 4392 PlacePages | Supervisor | r0 positive local delegation ID, r2 positive page count, r3 rights | r4 untagged audit receipt |
| 4393 CollectPlacement | Target | None | r0 owning extent, r2 base, r3 pages, r4 rights |

For example, with one code page in the target, a two-page placement
with rights +1 can start at word 729. The first successful placement
returns −1 in the issuer's r4. Collection returns a tagged owner and
729, 2, 1 in the target's r2, r3 and r4. The target later uses the
existing [4377 ReleasePages](ternary-vm-m1g-b2b.md) with its owner in r0.

## Authority and lifetime

The issuer must be in Supervisor mode. User requests fail with
AccessDenied before operand validation. The supervisor cannot specify
a PID, address, payload value or destination register in the target.
The validated kernel frame identifies the issuer. Its local delegation
must still name the same live incarnation. The rights are −1 none,
0 read-only and +1 read/write. No execute permission is granted.

The kernel reserves the lowest available contiguous range in the target
using the private allocator. Code, guard, stack, managed pages and other
mappings are excluded. Successful placement charges the target's quota
and global commitment immediately. The target can access the range
according to its rights even before collecting. Untouched pages stay
demand-zero. This is private allocation, with no alias in the issuer.
A delegated supervisor can consume available target headroom. The kernel
can stop future placements by withdrawing the delegation.

The audit sequence is local to a supervisor incarnation. It runs from
−1 down to the minimum 27-trit word and never wraps. Negative values
avoid valid addresses and positive management IDs. The receipt grants
no access, release, cancellation or revocation power. An equal integer
in another context has no relationship to this placement.

Exactly one uncollected extent can exist per target across all issuers.
A second authorized placement returns ObjectBusy. The target collects
the existing linear owner exactly once. Collection moves the token
without an additional handle or quota charge. An empty collection
returns InvalidHandle. Occupied owning outputs cause OwnershipViolation
before either service publishes anything. Denial preserves registers,
quota, payload and pending state, subject to ordinary fault accounting.
The kernel can retry explicitly after the cause is removed.

Withdrawal and issuer exit terminate authority to make further requests
through the old delegation. They preserve target mappings and pending
owners. Target exit consumes any remaining owners and releases the
pages. Reusing a PID never restores an old delegation or pending slot.

## Measurement and verification

The [C2 control store](ternary-vm-m1j-c2.md) appends five logical words
per context. The first holds the count of successful placements issued.
The other four hold the signed local owner word, base, count and rights
of the placement received. Collection clears those four. The protected
record must agree with the local token and extent. A mismatch is an
internal invariant failure. Exit clears all five.

The reservation grows from 10,741,138,329 to 10,741,138,334 control
words. Sparse records allocate storage on write. The C2 and J-D checks
change only that reservation expectation. The old G-B2B unknown-selector
fixture used 4394 at this checkpoint. M2B2 moves it to 4397. All other replay fields are unchanged.

Run from the repository root with .NET 10 and Python 3.9 or newer.

```sh
dotnet test TRIAD.slnx -c Release &&
python3 -B verification/m1j-f/check_guest.py &&
python3 -B verification/m1j-d/measure.py --out ../M1J-F-measurements &&
python3 -B verification/m1j-e/run.py --out ../M1J-F-compatibility &&
python3 -B verification/m1j-e/supplement.py --results ../M1J-F-compatibility
```

Use fresh directories. The CLI probe checks user denials, missing
placements and an unknown selector. [M1PlacementTests](../tests/TernaryVm.Tests/M1PlacementTests.cs)
runs the multi-context success and failure cases. It uses host and
modeled metadata, competing issuers, both exit directions, exhausted
budgets for memory and receipts, read restrictions, owner conflicts,
invalid continuations and corruption of protected records.
