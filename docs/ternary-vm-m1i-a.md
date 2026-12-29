# M1I-A · Dedicated shared buffers

Hypothesis for the P4 host reference implementation — a recipient-local
receipt and a shared page identity should reproduce the two-page ledger
in the M1A contract, even at global capacity. Revoking one mapping should
invalidate its borrows without copying payload or disturbing siblings.

## Kernel interface

Use a live context's TryCreateShared with an aligned word address, page
count and ReadOnly or ReadWrite rights. TryGrantShared maps the complete
buffer at an aligned address in a different live context of the same
kernel. A grant can narrow rights. Ordinary raw reservations, code,
managed data and stack pages cannot become grant sources. Each mapping
consumes one local handle slot and its full page count. Only initial
creation consumes global commitment. Multiple mappings in a single
recipient are charged separately, while borrows consume no new mapping.

The mapping record holds the sole owner. The trusted harness receives
a tagged local borrow for identification and an opaque grantor token
for each grant. TryReleaseShared closes a local mapping. For revocation
call TryRevokeShared on the recipient with the exact token and original
live grantor. Only trusted kernel code may pass null for kernel override.
The harness serializes operations at instruction boundaries and blocks
changes during an active service. No SYS number, register convention,
image field or privilege transition is added. Guest loads, stores and
CopyWords obey existing checks on the resulting mappings.

Releasing the source or exiting leaves other mappings intact. A token
identifies one mapping and issuer incarnation, without retaining the
source context. A new incarnation with the same PID cannot revoke it.
Withdrawal consumes the local owner, retires its slot generation and
unmaps the entire extent. Existing borrows then fail local resolution.
No translation cache exists. Other mappings and copied values survive.
Recipients cannot grant onward. The last unmap scrubs and returns all
resident frames and drops commitment.

## Accounting and checks

A shared page cell holds the single nullable frame pointer. Reads of
untouched words return zero. Copy stages source words and rents at most
one frame per unique missing destination cell. Denial returns staged
frames before publication. Writes proceed in ascending destination
order, including when two destination addresses alias the same word.
Local resident counts include each mapping. The kernel reconciles
unique commitments and frames independently of local multiplicity.

This host reference uses one buffer record per allocation, one cell per
page, one mapping record and slot per extent and one token per recipient
mapping. Temporary copy bookkeeping is bounded by destination pages.
Metadata allocation, scans and host time are not modeled hardware costs.
[M1I-B](ternary-vm-m1i-b.md) adds guest grant services. Supervisor
revocation delegation and modeled metadata remain open. The standalone
User runner has no provisioned peers.

## Reproduction

Run from the repository root with .NET 10.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~M1'
dotnet test TRIAD.slnx -c Release
```

M1SharedBufferTests replays the P4 worked example, checks allocation
failure and two mappings onto one destination, and compares 1,000 seeded
operations against a flat word array and a set of touched pages.
M1InstructionExecutionTests checks that revocation faults the next
encoded load at its original PC while preserving the earlier result.

On the Linux .NET 10 reference build, the eight new tests passed.
The broader M1 name filter passed 98 tests and skipped one NativeAOT
test. These counts overlap. The two-page example reached both local
charges at global capacity with one resident frame. Final release
returned both global counts to zero.
