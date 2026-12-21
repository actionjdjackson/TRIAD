# C4J-D1B — protected scalar string ownership and copy

Baseline: C4J-B2 plus C4J-D1A (including the analyzer fix to its tests).
The author approved the reference-count decision and the proposed
HSTRCOPY/HREF selectors and register convention on 2026-12-20.
This is the scalar-string subset of TMOM v0.5. Managed arrays, general
object graphs, compiler ownership and source copy assignment are deferred.

## Opt-in profile

Construct ExpandedVmMachine with enableStringServices: true and
enableStringOwnership: true. The latter requires the former. Tests
can also explicitly opt in with ExpandedVmHeap(enableStringOwnership: true).
No image format or compiler changes; the B2 compiler does not yet
generate retain/release or copy operations. Existing images and the
default execution-lifetime string profile keep their previous layout
and service gates. Raw arrays and untyped allocations are unchanged.

| Physical word offset | Managed string |
| --- | --- |
| 0 | Positive 27-trit ownership count |
| 1 | Unicode scalar count |
| 2 | UTF-9T unit count |
| 3 | String marker 83 |
| 4 onward | Canonically packed UTF-9T payload |

All nonempty creations (literal construction, concat, slice, copy)
start at count 1. Empty is still the canonical zero handle, with no
extent or metadata. Count 1 is an owning obligation, not necessarily
the number of source aliases (borrowers are not counted).

The modeled count word is authoritative. A sparse host HashSet
records only trusted managed-string allocation kind keyed by the
complete handle, including generation; there is no host reference-count
mirror. The set is not allocated in the old profile. Physical placement
of trusted kind metadata in a protected ternary table is deferred.
Trusted host diagnostics still inspect physical offsets; guest string
operations use checked typed offsets. LiveWords includes the extra
count word, and physical preflight includes the extra header cell.
Guest raw HFREE, HLOAD, HSTORE, HRESERVE and adaptive push reject a
managed string, and a raw allocation cannot become managed by imitating
its header. Raw operations on raw objects remain legal.

## ABI

SYS 13 selector in r5. Both new selectors require the opt-in ownership
profile; with only string services enabled they remain invalid.

| r5 | Service | Inputs | Output |
| --- | --- | --- | --- |
| 3662 | HSTRCOPY | r0 source reference | r0 independent reference |
| 3663 | HREF | r0 reference, r2 signed operation (-1, 0, +1) | none |

Each success clears r1 and advances PC once; every other register is
preserved except the documented copy output. HSTRCOPY validates the
entire source and creates an independent nonempty managed extent with
count 1; the source count is unchanged. Copy of zero returns zero.
It uses the existing streaming/preflight allocation path without
guest-sized host arrays or temporary stack staging.

HREF checks the complete signed mode before inspecting the reference.
For valid modes, zero is a no-op. Nonzero handles must be live and
classified as managed, with valid count and structurally valid string
descriptor. HREF intentionally does not scan UTF-9T payload; HSTRCHECK
still performs full text validation. The D1A checked ternary ALU plan
then performs:

- +1: retain one owning obligation; maximum count traps ArithmeticOverflow.
- 0: validate only, no count store.
- -1: subtract one when count > 1; when count == 1, destroy the entire
  extent (including its count word) without writing a live zero count.
  The original register value is preserved and is now a stale handle.

A stale handle traps MemoryBounds, raw/wrong kind traps
BufferTypeMismatch, invalid live managed metadata traps InvalidEncoding,
and invalid operations trap InvalidSystemCall. Resource/encoding/mode
failures occur before publication or mutation. A positive count is in
a resident frame, so a replacement count cannot require new backing.
Final release uses the existing extent/page reclamation path; strings
are leaves, so no child obligations require preflight. Generation reuse
and retirement remain the existing handle allocator's responsibility.

No unforgeable owner-token or capability model is introduced: a malicious
guest holding a valid reference could still release an obligation it
does not actually own. Correct compiler ownership will be the next
checkpoint. This runtime profile alone does not automatically remove
cache roots or temporary owners from previously compiled programs.

## Research hypothesis and test gates

The one-word count adds exactly one modeled logical word per live
nonempty managed string, and may introduce an additional resident page
when a string header crosses a boundary. A bounded acyclic leaf
ownership trace should reuse its logical extent, physical frame and
identifier while invalidating stale generations. No new performance
metric or physical-hardware cost is claimed; the existing modeled
logical/resident accounting is tested and trusted host-kind costs
remain separate from modeled storage.

Tests cover the managed physical layout, all existing typed operations,
independent copies, shared obligations, null, stale generations, malformed
mode/count/kind/payload, arithmetic overflow, copy failure, extra-header
physical preflight and raw service bypass. A 128-generation leaf trace
is constrained to one logical page and one identifier; it checks
reclamation after every iteration. Guest tests check preserved registers,
fault atomicity and legacy selector/layout gates.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmOwnershipWordTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

C4J-D2A adds [compiler ownership slots/cache roots](ternary-vm-v5-string-ownership-compiler.md),
retain/release, and optional last-use reclamation. D1B alone remains
a runtime-only profile; explicit copy syntax and string-array edge
ownership are subsequent checkpoints.
[C4J-D4A](ternary-vm-v5-managed-string-arrays.md) implements the
heap-only managed string-array edge model.
[C4J-D4B](ternary-vm-v5-string-array-services.md) exposes typed array
services and extends HREF under an additional opt-in flag.
