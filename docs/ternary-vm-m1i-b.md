# M1I-B · Guest shared memory

Hypothesis — separating offer and acceptance should let the recipient
control placement and quota use. Publication on the shared backing should
survive writer exit without taking a snapshot or copying any payload.

## Approved SYS 13 interface

The author reported M1I-A passing and approved these seven selectors,
the register assignments and one pending offer per directed peer link.
The selector is in r5. B1 covers the first five calls and B2 the last two.

| r5 | Operation | Inputs | Success outputs |
|---:|---|---|---|
| 4385 | CreateShared | r0 page count, r2 aligned local word address | r0 tagged writer receipt |
| 4386 | Grant | r0 source receipt, r2 outgoing peer ID | r3 sender-local revocation ID |
| 4387 | AcceptGrant | r0 incoming peer ID, r2 aligned local word address | r0 tagged reader receipt, r3 page count |
| 4388 | ReleaseShared | r0 local receipt | r0 cleared |
| 4389 | Revoke | r0 revocation ID | r0 cleared |
| 4390 | Publish | r0 writer receipt | r2 new sequence |
| 4391 | Acquire | r0 local receipt, r2 requested sequence | r3 ready (1) or pending (0) |

Use positive counts, IDs and requested sequences. A page spans 729 words.
A request consumes one admitted instruction. As in H-B, a validated
synchronous service frame binds the caller and executable continuation.
Failure faults at SYS and preserves registers and shared state. Occupied
owning output registers block publication. Numeric inputs follow the
existing scalar read rules. A numeric copy of a receipt cannot access
its mapping through a receipt service. The mapping holds the owner and
registers carry borrows. Save a receipt with MOV before reusing r0.
Overwriting every copy leaves the mapping charged until revocation or exit.

## Example and lifetime

The scheduler calls writer.TryConnectShared(reader, out send, out receive).
It passes the two local names to the corresponding programs through
trusted provisioning, for example as constants in test images. Repeated
provisioning returns the same pair for those live endpoints. No guest
can select a PID, create a link or inspect the other root. The single
User CLI has no peer by default.

1. Writer requests one page at word 729 and keeps the returned receipt
   in r0. Grant with r2 = send creates an offer and returns its revocation
   ID in r3. Save that ID. The reader has no new mapping or quota charge.
2. Reader requests acceptance with r0 = receive and r2 = 2187. The
   kernel checks placement, local slots and quota before installing a
   read-only mapping. A failed acceptance leaves the offer available.
3. Writer stores 42 at 729 and publishes. The first sequence is 1.
   Reader acquires sequence 1 and reads 42 at 2187. A request for 2
   returns pending until another publication. Acquire does not block.
4. Writer can revoke the named mapping or reader can release it. Both
   retire the revocation ID and invalidate all local receipt aliases.
   Releasing the source cancels pending offers and leaves accepted
   mappings revocable. Writer exit cancels pending offers and preserves
   accepted mappings and the last sequence under kernel authority.

A second pending offer returns ObjectBusy. Acceptance frees that pending
slot. No pending offer returns InvalidHandle. The sender can cancel an
offer with Revoke. A recipient cannot forward the mapping. Sender-local
IDs never wrap or recycle within an incarnation. Either endpoint exiting
removes the link. Reusing the PID cannot restore it. The trusted kernel
can enumerate ActiveGrants and revoke by exact token even after writer exit.

## Ordering and scope

The serialized reference processor orders completed writes before Publish
and subsequent reads after a ready Acquire. The sequence belongs to the
backing, starts at zero and never wraps. Publishing at the maximum positive
27-trit word faults with ArithmeticOverflow. These calls do not snapshot
the payload or prevent early reads. Coordinate reuse separately. Only the
creator writes through this guest interface. The earlier trusted M1I-A
test harness retains its separate read-write grant capability.

Host metadata includes one record per directed link, two local peer names,
at most one pending offer per link, one sender record per live accepted
grant while the sender lives, and one sequence per buffer. Accepted
mappings use the existing recipient slots and page charges. Cleanup scans
live links and offers. M1J modeled metadata, hardware synchronization
costs and parallel execution remain unmeasured.

## Reproduction

The old unknown-selector probe moved from 4385 to 4392. Only the probe
value changed in the generated replay. Run from the repository root.

```sh
python3 -B verification/m1g-b2b/generate.py | diff -u verification/m1g-b2b/vectors.tsv -
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~M1SharedService'
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~M1'
dotnet test TRIAD.slnx -c Release
```
