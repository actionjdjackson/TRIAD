# M1F-B2 · Protected stack, moving guard and image activation

December 27, 2026. The author reported
[M1F-B1](ternary-vm-m1f-b1.md) passing on macOS. This checkpoint
completes the isolated host-reference P1 memory/activation foundation
of the [frozen M1A contract](ternary-vm-m1a/contract.md). It does not
implement the M1 instruction executor, privilege transitions, CLI or a
guest selector ABI. No existing v1–v6 executor, compiler, TIR, source
behavior, selector or trap number is changed. The new enum values
are internal host statuses only.

## Strict M1-only image activation

The new M1 core loader accepts exactly the separately profiled format:

```text
TRIADVM 5
profile M1
entry 0
result tf<18,9>
words 1
00000000000000000000000000+
```

The result line is optional; raw output is default. The two frozen
scalar float metadata forms are `tf<21,6>` and `tf<18,9>`. Expanded-v6
complex result metadata is not automatically imported into M1. Entry
and count must be unsigned decimal digits with no sign or whitespace
suffix; entry must be within code. The maximum code length leaves
one whole 729-word guard page at the top. Check page-rounded global
capacity before allocating the staging array from the declared count,
and reject implausibly short text. Require exactly 27 characters from
`-0+` on each word line, most significant first. Reject missing or
extra payload lines. Accept LF and CRLF and a final line without a
terminating newline. A malformed header/entry/layout reports
`InvalidImage`; an image whose declared footprint exceeds available
commitment reports `MemoryLimitExceeded` before payload staging.
No legacy fallback or legacy decoder dependency exists.

Only after validation does the trusted loader stage a fresh private
context, commit and materialize its code, install entry/result
metadata and the initial guard/empty SP, and publish the new
incarnation in the directory. If a code rental fails, remove all
staged code mappings and frames, and do not publish the PID. A live
numeric PID cannot be replaced; another process's memory is unchanged.
Code starts at address zero, read-only/executable, with zero-readable
padding outside the fetch extent. This is loader and fetch-boundary
validation, not instruction decoding or execution. Malformed opcodes
and branch/continuation behavior remain for the instruction executor.
The host constructor validates installed-memory options; parsing
the M1-only CLI option remains separate.

The earlier trusted raw/data-only fixtures can still map the final
logical page without a stack, and the M1F-A code-install hook remains
available for those independent fixtures. Neither constitutes an
activated executable context. Activation is M1-only and does not
change the old image codecs.

## Stack and guard

The exclusive empty SP is 387,420,489. For an active context the
stack's word interval is [SP, top), its mapped-page interval is
[floor(SP/729), 531441), and the one-page guard is immediately
below that interval. The guard has no page mapping, commitment or
resident payload. Any partial lowest stack page has inaccessible
slack below SP. Raw reads/writes and nonempty copies through the
guard or slack fail with `StackBounds`; the trusted observation
hook may still inspect mapping presence. Stack-relative operations
validate nonnegative offsets and full lengths within the active span
before forming an absolute address. An empty stack copy may use the
one-past endpoint with stack authority; generic zero-length raw
copies still require explicit live extent receipts.

Growth validates the new guard and every newly covered page for
collisions, then checks global commitment for all additional pages.
Existing code, raw mappings, automatic managed pages (including
pinned orphans), and manual managed reservations cannot be consumed.
Raw placement over the current guard fails with `StackBounds`;
the existing managed arena placement interface reports
`MemoryLimitExceeded` on guard collision. The old guard becomes
ordinary stack space only as part of a committed growth. Each stack
page has a protected one-page extent and shares the same commitment
ledger as raw, code and managed pages. No stack page is executable
or releasable via a raw extent receipt.

Growth acquires commitments without renting frames. A first write,
including zero, or a copy destination materializes demand-zero
pages. Reads do not rent. Nonzero copies validate the complete source
before the destination, stage overlap and every missing destination
frame, and do not change SP, guard, payload or tags on denial. Stack
shrink clears the released words in the partial retained page, drops
whole unused pages and their scrubbed frames, clears released borrow
tags and moves the guard back. A later growth cannot recover removed
values or provenance. Context exit destroys the complete stack.

## Protected stack reference slots

The host stack can spill a validated borrow, load it with live
same-incarnation provenance, explicitly move an owner into a stack
slot, or move that owner back out. The owner transfer consumes the
original token and keeps the same reference count. A frame rental
denial on move-in preserves the source token and stack. A typed load
from an owning slot grants a borrow, never exports its owner. A
numeric read/copy cannot access owning slots, and a numeric overwrite
or copy into an owning slot is denied. Borrowed slots can be read as
numbers without conveying authority; numeric overwrite and copies
discard destination borrow tags and do not propagate source tags.
Stale borrows fail typed loading. An untagged nonzero numeric
encoding cannot become a handle, while the canonical zero is null.

Shrinking across an owning stack slot is rejected with
`OwnershipViolation` before any state changes. The caller must move
the token out and explicitly release or transfer it first, preserving
the P2 no-implicit-destruction rule. This is a host implementation
choice for the future instruction lowering, not new source semantics.
Whole-context exit consumes all remaining owners through the handle
table and clears stack tags. Tags are protected sparse host metadata;
the scalar encoded word is in its page frame. The modeled ternary
tag/descriptor codec and its costs are still pending. No direct
guest tag-minting path exists.

## Verification

The independent Python oracle represents the live stack as a dense
relative list, tracks flat residency by distance from the top, and
derives rounded commitments rather than imitating the two-level
root. Eight seeded scenarios of 180 operations (seed 20261227)
use a six-page budget, two materialized code pages, a movable stack
and a conflicting raw reservation. Operations cover growth/shrink,
raw reservation and release, reads/writes, overlapping bulk copies,
and staged rental denial. Each rejection leaves its architectural
snapshot unchanged. The C# replay inspects every live word and
checks the guard, stack page rights, page residency, code integrity
and all global/context ledgers after every row.

| Outcome | Count |
|---|---:|
| Success | 810 |
| StackBounds | 470 |
| MemoryLimitExceeded | 54 |
| InvalidHandle | 53 |
| ObjectBusy | 53 |
| Total | 1,440 |

The mandatory prefix denies growth into a proposed guard collision,
injects failure on the last of two staged copy rentals, retries,
then shrinks and regrows across a partial page. Seven focused
deterministic tests additionally cover strict loader rejection,
full-range balanced word encoding, both scalar float formats,
global fit and failed second code rental, code padding rights, actual
managed/pinned guard blockers, zeroed stack reuse, stale/foreign tags,
owning transfer/denial, region crossing with 730 sparse stack pages,
exit and PID reuse. The independent replay is an eighth test.

```sh
python3 -B verification/m1f-b2/generate.py |
  diff -u verification/m1f-b2/vectors.tsv -
python3 -B -m unittest discover -s verification/m1f-b2 -p 'test_*.py' -v
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~M1Stack|FullyQualifiedName~M1ContextMemory|FullyQualifiedName~M1PagedOwnership|FullyQualifiedName~M1Ownership|FullyQualifiedName~M1Backing|FullyQualifiedName~M1LocalHandle|FullyQualifiedName~ExpandedVmHandleTests'
dotnet test TRIAD.slnx -c Release
git diff --check
```

## Acceptance record

Linux x64 .NET 10: all 48 focused tests passed. All six M1E-A/B/C,
M1F-A/B1/B2 Python fixtures reproduced byte-for-byte and their seven
model tests passed. The full serialized Release solution passed
2,196 tests with zero failures and eight environment-dependent
skips (seven native-build/AOT tests and the unconfigured external
simulator). The M1 core built without warnings or errors. The author subsequently
reported macOS acceptance of B2. No commit or tag was created.

## Remaining boundary

[M1G-A](ternary-vm-m1g-a.md) adds protected context state,
User/Supervisor/Kernel mode and precise host service-entry/fault/return
frames; M1G-B covers reviewed guest binding and execution integration. Service selector and
register binding require separate review before guest exposure.
M1H quotas/delegation, M1I grants, M1J modeled metadata and P5
executable/compatibility validation remain open. This is not yet a
working M1 OS, complete M1 executor, or physical ternary hardware.
