# M1J-C3 protected execution state

Select `--metadata modeled` to keep the execution state of each process
incarnation in a separate sparse [J-A store](ternary-vm-m1j-a.md).
The host reference remains the default. Guest instructions, selector
bindings, register conventions and payload limits are unchanged.

## Word layout

| Offset | Words | Meaning |
|---:|---:|---|
| 0 | 1 | Stack depth in words, so zero denotes SP at the top |
| 1 | 2 | Caller mode and account |
| 3 | 1 | PC |
| 4 | 4 | Step limit and attempts charged, low then high for each |
| 8 | 2 | Halt flag and scheduler state (0 inactive, 1 caller, 2 kernel service) |
| 10 | 3 | Fault status, fault PC and continuation (-1 if absent) |
| 13 | 18 | Nine registers, each a value and provenance kind |
| 31 | 35 | One non-nested service snapshot |
| 66 | 3^18 | One stack provenance kind per absolute logical address |

Every field occupies whole 27-trit words. Unwritten words read as zero.
The 387,420,555 reserved positions are logical. The store allocates
729-word blocks on demand outside the guest frame budget. Each budget
and step count uses the remainder and quotient upon division by 3^26,
preserving the full nonnegative Int64 domain. The admission gate checks
the limit before fetch. A budget fault leaves steps unchanged. Recovery
validates the target before clearing the fault.

Provenance kind 0 means numeric, 1 borrowed, 2 owned. A modeled register
reads its value and kind from the store. Stack values stay in payload
memory. Opaque host tags and owner tokens authenticate references.
A stale borrow can remain tagged until overwritten. A consumer still
has to validate its lifetime. Numeric writes and copies discard destination
borrows. Shrink rejects live owners and clears discarded tags. Exit clears
the fixed area and remaining tag entries before PID reuse.

## Service boundary

The frame starts with PID, caller mode, account, fault PC, continuation,
SP, two budget words, two step words and request kind. Three signed
remainder/quotient pairs preserve the trusted harness arguments, including
out-of-range addresses. The last 18 words capture the register bank.

Return requires agreement between all 35 protected words and the trusted
snapshot, the matching one-use ticket, current incarnation, frozen caller
and executable continuation. A failed comparison prevents output and
service effects. The caller recovers using the trusted continuation.
Normal return, denial, bad return and caller exit discard the frame.

The host still selects contexts, indexes live tags, maintains the kernel
stack and retains the snapshot for comparison. Host objects authenticate
tickets, roots and capability identities. The execution counters exclude
these host costs. This is a serialized model. It makes no hardware timing
or allocation claim.

## Verification

Run from the root using .NET 10 and Python 3.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~M1'
python3 -B verification/m1j-c1/check_guest.py
python3 -B verification/m1j-c2/check_guest.py
python3 -B verification/m1j-c3/check_guest.py
dotnet test TRIAD.slnx -c Release
```

The C3 probe independently encodes a load of -42 into r0 followed by
HALT. It compares the host, modeled and profiled modeled runs. With
a one-step limit the second attempt must trap at PC 1 before fetching
HALT. The runner samples after observation and before exit.

| Outcome | Steps | Execution reads | Writes | Peak active words |
|---|---:|---:|---:|---:|
| HALT -42 | 2 | 69 | 14 | 11 |
| VmInstructionLimit | 1 | 66 | 14 | 13 |

Observation itself reads 30 words. The second attempt either updates
the two step words and halt flag or records the three fault words.
Explicit zero writes count as active. The counters describe this
implementation and include diagnostics. [J-D](ternary-vm-m1j-d.md) excludes
these diagnostics from its execution interval.
