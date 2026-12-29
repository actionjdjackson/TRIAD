# M1J-C2 · Quotas, grants and publication sequences

A reader can acquire an earlier publication after the writer exits.
An unaccepted offer must expire on exit. C2 separates those lifetimes
using a sender link record, a recipient mapping record and one shared
publication counter. It keeps the M1H and M1I guest ABI and the host
reference default. Select protected storage with `--metadata modeled`.

## Local records

Each context owns one sparse [J-A store](ternary-vm-m1j-a.md). Fields
are whole 27-trit words. Ranges follow one another in this order.

| Index | Words per entry | Contents |
|---|---:|---|
| Context header | 7 | Local page limit, mapped pages, ceiling low and high, last delegation ID, last peer ID, last offer ID |
| Target PID minus one | 1 | Supervisor-local delegation ID |
| Destination PID minus one | 4 | Send ID, receive ID, pending offer ID, signed source receipt |
| First logical page | 7 | Local receipt, first backing ID, page count, rights, issuer PID, guest revocation ID, marker 1 |

Each PID range has 2,147,483,647 positions. The mapping range has
531,441. The logical reservation of 10,741,138,329 words per context
costs no guest frames. Only touched 729-word blocks occupy host storage.
Active words are seven plus one per delegation, four per outgoing
directed peer link and seven per local shared mapping. The high cost
of sparse blocks for scattered PIDs is visible in the store's block
statistics. This design prioritizes direct indexing over density.

The trusted supervisor ceiling accepts nonnegative Int64 values. Store
the remainder and quotient under division by 3^26 to preserve that
domain. Kernel and guest quota changes check every applicable ceiling
and current mapping use before writing. Withdrawing a delegation clears
its entry and keeps the ID high-water mark. Context exit removes incoming
and outgoing records before PID reuse. A numeric PID alone conveys no
authority.

## Grant lifecycle

A directed link has one pending position. Zero in both pending words
means empty. A valid source receipt can be negative. A failed acceptance
keeps the offer and leaves the control and sequence write counts unchanged.
Successful acceptance installs the revocation ID at the recipient and
clears the pending position. A direct trusted grant uses revocation ID
zero. The original mapping has issuer PID zero.

Shared translation verifies the protected mapping against the local
receipt and backing. The final unmap checks the mapping before consuming
its receipt. Revocation affects only the named mapping. After issuer
exit, accepted mappings keep their issuer information but a replacement
process with that PID cannot use the old revocation authority.

A global sparse store reserves one sequence position per installed page.
Index a shared buffer by its first backing ID minus one. Aliases share
all pages of that buffer. Creation writes zero, Publish increments with
overflow checking, and Acquire reads without changing the counter.
Only the last unmap clears it. A publish at the maximum traps without
a sequence write. The ordering model remains serialized execution.

## Measurement boundaries

The runner adds control and sequence Reads, Writes, Peak and Reserved
fields to the existing profile line. Control statistics cover the
admitted context and sequence statistics cover the kernel. The runner
samples before teardown. Peak counts active words, including explicit
zeroes. Harness invariant checks can themselves add reads.

Host dictionaries still enumerate live records and resolve local IDs.
Host identities and tokens distinguish incarnations and authenticate
capabilities. Protected records and witness objects must agree. The
store does not account for host indexes, saved processor frames, register
and stack tags or scheduler state. This is a partial metadata model.
The remaining state and the full J-D comparison are separate work.

## Reproduction

Run from the TRIAD root with .NET 10 and Python 3.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~M1'
python3 -B verification/m1j-c1/check_guest.py
python3 -B verification/m1j-c2/check_guest.py
dotnet test TRIAD.slnx -c Release
```

The Python probe encodes a 12-instruction guest that creates a shared
page, publishes once, acquires the returned sequence, releases the
mapping and returns the ready bit. All three runs must halt with 1.
The two reservations each read three control words, stack activation
and release read one each, and four mapping checks read seven each.
The 24 control writes comprise the seven-word header, three updates
to mapped pages and the seven-word mapping install and clear. Sequence
traffic is two reads and three writes. Peak active counts are 14 local
control words and one global sequence word for this guest.

The multi-context tests separately exercise 1,400 quota assignments and
1,000 randomized sharing operations per configuration, plus failed
acceptance, explicit recovery, revocation, PID reuse, signed receipts,
cross-page rollback and surviving-reader sequence checks.
