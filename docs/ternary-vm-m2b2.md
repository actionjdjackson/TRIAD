# M2B2 · Block-local reclamation

Can a compiled TRIAD loop repeatedly allocate working arrays on one
payload page? The test in verification/m2b2/reuse.triad accumulates the
integers 1 through 128. Each iteration creates a seven-word literal and
an independent binding copy. The two objects must coexist during the copy.
The expected sum is 8,256. The two objects occupy 14 words at their peak.
Across 128 iterations their cumulative payload is 1,792 words.

## Compiler scope

Use compile with --m1 --last-use-reclamation. Without the second flag,
the M2B1 path and scalar replay remain unchanged. For this opt-in profile,
the compiler accepts local constant counts and independently copied
one-word buffers. A buffer's entire lifetime must stay in one basic
block. Scalar values can cross edges. The compiler rejects incoming
buffer parameters, cross-block uses, dynamic allocation lengths and
unsupported reference operations. The existing shared code
and frame limit still applies.

The compiler computes the last use of each SSA buffer before emission.
It places live objects in the first available word range from address
4,374 and holds the first two owners in r7 and r6. Additional owners
use protected spill slots above the numeric stack frame. It borrows for indexed access
and moves the token back to r0 for final release. The last-use operation
must succeed and store its result before release. An unused allocation
still executes and can still trap. Empty buffers need no token. A trap
leaves surviving owners with the faulting process until exit. The compiler reserves enough extra slots for the maximum simultaneous
spill count across blocks. Released slots can be used again.

## Approved SYS 13 bindings

The caller supplies a stack-relative word offset in r3 and a selector
in r5. Existing object and stack validation apply. The only register
output is r0. Numeric reads and writes cannot access an owning slot.

| Selector | Operation |
|---|---|
| 4394 | Move the object owner from r0 to the slot and clear r0. |
| 4395 | Return a validated borrow in r0 while retaining the slot owner. |
| 4396 | Transfer the slot owner into r0 and clear the slot. |

An existing owner cannot be overwritten. A failed transfer leaves both
owners unchanged. These services do not retain an extra owner. A missing
reference cannot be borrowed or taken. The CLI example spill.triad
keeps three named buffers and a temporary copy live during construction.
The earlier unknown-selector fixture now probes 4397.

## Replay

Run after building both Release CLIs with the M2 tests.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~M2' &&
python3 -B verification/m2a/check_guest.py &&
python3 -B verification/m2b1/check_guest.py &&
python3 -B verification/m2b2/check_guest.py
```

The 349-word image uses one code page and one stack page. With 2,187
installed words the remaining page holds the array data. Expect 39,443
guest steps. With 1,458 words the first allocation traps at PC 58 after
48 steps. Run both configurations in all three CLI modes. The .NET tests
count successful handle creations, compare results with the interpreter,
verify page and handle cleanup, and exercise full-page reuse, zeroing,
copy independence and placement beside an existing live object.

The two-page run tests capacity denial. It does not measure the effect
of disabling reclamation with an otherwise identical three-page setup.
The workload is separate from the historical expanded VM experiment.
