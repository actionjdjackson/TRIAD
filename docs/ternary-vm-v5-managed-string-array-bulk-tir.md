# C4J-D7C-2B-2C1 — typed bulk TIR and expanded lowering

Baseline: author-verified D7C-2B-2B. The author reported all guest
verification gates passed. This increment connects the approved bulk
transactions to validated TIR and the reference interpreter only.
The source compiler retains its copy-based bulk lowering until C2.

## Hypothesis

A typed bulk effect and fresh owning suffix definition can route to
the verified SYS transactions with no extra child retains and with
the existing conservative counted-home replacement on loop revisits.
A source-independent direct-TIR differential should preserve aliases,
capacity, suffix contents, checked bounds, and normal-exit reclamation.
The reference host-cell model has independent resource budgets, so
only compare exhaustion with equivalent constraints. These are
predictions pending Release execution.

## TIR contract

```tir
mem.push.many %destination,%incoming,-1
%suffix: buf<string> = mem.pop.many %destination,%count
```

Both operands of push are exactly buf<string>; effect has no result.
The signed policy is an immediate, validated to one of -1, 0, 1, 2, 3
(approved ABI order). Pop accepts exactly a string buffer and integer
count, with buf<string> result; result is a fresh parent with transferred
child edges, not a transferred parent alias. All SSA operands dominate
their uses, including push source/count. No new type or value syntax.
Both operations count as one TIR instruction; TIR aliasing deliberately
observes in-place mutation. No general raw-array bulk mutation.

The interpreter separately implements the approved candidate policy
and stages the replacement against its host-cell budget using the
existing reserve contract, without counting a second allocation.
Self-append captures incoming length before mutation and copies the
old prefix; pop validates count and allocates exact-length suffix before
moving values and clearing inactive string cells. A zero count creates
an empty parent and consumes an allocation budget entry. Fixed bounds
and failure traps are unchanged. Host budgets do not model guest
reference counts, headers, physical residency or extent fragmentation.

## Expanded lowering

The appended enableStringArrayBulkMutation flag on both Compile
overloads defaults false, requires enableStringArrays (and existing
string ownership/services), and must match the machine flag. For
policy -1 it independently requires enableAdaptivePush. Non-expanded
VM and existing native/RV32 targets explicitly reject these operations,
including when a bulk opcode is in an unexecuted block. No CLI or image
format change. Wide counts remain subject to existing proven-word
bookkeeping restrictions.

| TIR | Selector | Ownership |
| --- | --- | --- |
| mem.push.many | 3676, r0 destination/r2 incoming/r3 immediate policy | borrow both parents, guest acquires new edges |
| mem.pop.many | 3677, r0 source/r2 count, r3 suffix | fresh owning parent, install directly and release prior home |

Suffix is classified FreshAllocation in SSA ownership analysis; both
push and pop uses are included. Managed last-use remains disabled;
protected raw-array reclamation still excludes string buffers.
No retain on the fresh result, no child release from the caller for
moved edges. Terminal trap unwinding remains unchanged.

## Acceptance

Six TIR tests cover typed parsing and round-trip, exact types and
policy diagnostics, host-cell candidate fallback, self-copy and
inactive-slot clearing, failure preserving allocations and storage,
and explicit unsupported-target rejection.

Six expanded VM tests cover all five policies, alias-visible mutation,
duplicate Unicode strings, independent suffix contents, recurring
suffix-home replacement in a 100-iteration one-page loop, compiler
and runtime capability gates, full signed invalid counts, and
TIR-step limits/single-instruction resume. Predicted properties:
loop returns 100 and leaves zero live heap words, profile-on/off
machine steps match, conservative logical high-water <= 100 words.
No exact measured peak or physical hardware claim.

```sh
dotnet test tests/TIR.Tests -c Release --filter FullyQualifiedName~StringArrayBulkMutationTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArrayBulkTirTests
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~ExpandedVmManagedStringArray|FullyQualifiedName~ExpandedVmStringArrayServiceTests'
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

No .NET SDK in the patch workspace. Static inspection and applicability
are not execution evidence.

### Subsequent source increment

[C4J-D7C-2B-2C2](ternary-vm-v5-managed-string-array-bulk-source.md)
adds explicit opt-in source lowering for the existing fixed/adaptive
growth modes. Both ordinary and earlier experimental source paths are
preserved as research controls.
