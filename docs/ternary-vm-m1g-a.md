# M1G-A · Protected processor contexts and non-nested service frames

December 27, 2026. The author reported
[M1F-B2](ternary-vm-m1f-b2.md) passing on macOS. This checkpoint
implements the isolated P3 control-state foundation of the
[frozen M1A contract](ternary-vm-m1a/contract.md). M1G is divided
into A (protected state machine and precise host service boundary)
and B (reviewed guest instruction/service binding and further
execution integration). No prior VM executor, image format, compiler,
TIR, source behavior, instruction encoding, selector or guest trap
number changes here.

## Protected state and scheduling

The M1 memory kernel owns a single serialized processor reference.
Only a live activated M1 image can be registered. Trusted admission
assigns a process incarnation, account, mode, entry PC and nonnegative
instruction budget. User = −1, Supervisor = 0, Kernel = +1. Account
identity is independent of processor mode; even account 1 cannot
select Kernel admission. A numeric PID, including the same PID from
another kernel, is not authority. User and Supervisor are separately
scheduled contexts. No context can directly edit a protected root,
mode or credentials. Supervisor delegation is not enabled until M1H.

Each process owns its protected bank of nine 27-trit register words,
provenance tags and owner tokens, PC, SP (the same M1F-B2 private
stack pointer), account, mode, attempted-step count and budget, and
optional fault. The private memory context is also the root identity.
Scheduling selects a live, unstopped registered incarnation; it
does not merge equal accounts or equal numeric handles. Switches
save/restore by selecting whole protected banks, rather than copying
words through untrusted memory. No translation cache exists. The
trusted observation hook returns a read-only copy of numeric values
and tag/owner presence, not actual tokens or a mutable bank.

Numeric overwrites clear borrow tags and reject overwriting owning
registers. Plain register moves validate live provenance and copy
a borrow, not another owner. An exact self-move preserves its owner.
Explicit trusted owner-in/owner-out transfers use M1E's consuming
move operation; old owner-token copies are invalidated. Numeric
encodings of handles cannot be converted into tags. In particular
the old raw bridge selector 2203 is not bound. Whole-context exit
cancels a live kernel frame, removes its processor state and consumes
register owners through the closing handle table. A reused PID
starts with an empty bank and fresh authority.

## Instruction-attempt and precise-stop gate

The synthetic decoded-event harness uses one gate for every attempted
guest operation. It checks that a runnable caller is scheduled, then
checks budget **before fetch**. Exhaustion stops without incrementing
the count. An admitted instruction increments exactly once even if
fetch or decoded operation fails. Fetch uses the M1F-B2 exact code
extent. Invalid opcode and protected-edit events are test inputs
after that fetch, not new encodings or a completed instruction
decoder. Normal advancement may put PC outside code; its next
attempt faults at fetch unless the budget is already exhausted.

On denial PC stays at the faulting instruction. Record fault status
and, when the instruction was fetched, its checked-on-recovery
successor. Fetch and budget stops have no continuation. A stopped
caller cannot accidentally execute or be scheduled. Trusted recovery
retries the saved PC or continues at the saved executable successor;
it cannot supply an arbitrary PC or skip a not-yet-attempted
instruction after a budget stop. Recovery itself costs no guest step.
A separate trusted budget extension is checked against overflow.
Neither recovery nor extension is guest-callable.

## Fixed host vector and service return

1. Admit through the same attempt/fetch gate, validate the synthetic
   service kind/request and verify its continuation is executable.
   No service has run yet.
2. Push a private frame on the separate protected host kernel stack,
   bounded to one live frame. Capture caller incarnation, root,
   mode/account, faulting and continuation PCs, SP, budget/steps,
   register words, tags and owners. Processor mode is Kernel while
   this frame is live. Caller bank and private root remain frozen;
   there is no guest kernel register bank or kernel instruction stream.
3. Return an opaque identity ticket with no saved state in it.
   Host scheduling, guest attempts, nested entry and budget or
   recovery edits are denied while the frame is live; they cannot
   consume the caller budget or displace the frame.
4. Validate exact ticket identity, current incarnation, saved mode,
   root, SP, register bank, budget/steps and executable continuation.
   Validate the entire output set before performing any service
   effects. There is no arbitrary effect callback or caller-provided
   return PC, mode, root or output mask.
5. Execute only the validated host contract, apply its declared
   outputs, consume the frame and resume the same caller at the
   continuation. On a denied service, consume the frame, restore
   caller mode and stop at the faulting PC with no destination
   register or payload effects. The bank stays frozen throughout
   except for the declared successful outputs.

A fabricated, stale, foreign or reused ticket never selects another
context. A bad return with a live frame consumes it and precisely
stops that frame's caller. A return without a frame stops the
currently scheduled runnable context; an already stopped context
keeps its original diagnostics. An idle processor denies without
creating a context. A nested entry attempt is a rejected host
boundary misuse and preserves the existing frame. No successful
return is replayable.

The separate kernel stack is currently a protected host stack of
service frames, not a modeled ternary payload stack. Host metadata
allocation exceptions remain outside the simulated payload-failure
boundary. No timers, asynchronous interrupts, I/O cursor/output,
guest kernel code or actual fault vector instruction entry is added.
The serial host interfaces are trusted; this is not a sandbox for
arbitrary host code.

## Two isolated service contracts for verification

| Host-only request | Inputs | Declared outputs |
|---|---|---|
| Probe | No arguments | One numeric test value in register 0 |
| Copy | Source address, destination address, nonnegative length | None |

These are **verification harness contracts**, not proposed selector
or register assignments. Probe rejects an invalid output list, and
an output that would destroy an owning register is denied. Copy
is the existing M1F-A/B2 transactional numeric copy on the saved
caller's private root. It cannot name a second root, regardless of
caller mode or account. Copy does not yet accept zero-span extent
receipts through this harness; the existing memory interface
continues to require them. Real service integration will need
explicitly reviewed result/owner transfers, receipts, failure
ordering, and guest binding before exposing them.

The final-destination-word denial test preserves preexisting values,
registers, SP, residency and commitments. The caller then uses
trusted recovery; a separate attempt injects a failure on the last
of two destination frame rentals and checks rollback before a
successful retry. Invalid continuations and invalid return output
sets are rejected before the copy can mutate anything.

## Binding audit for M1G-B

The M1A provisional family 5 recommendation predates the
expanded-v5/v6 work. It is no longer an unused family. The existing
extended selector rule is family × 729 + operation (0–728):
family 5 occupies 3645–4373. The expanded dispatcher already
uses heap, string, managed array and HIA selectors in that interval,
including 3646–3649, 3651, 3653, 3655–3677 (with gaps) and
3680–3694. Legacy typed-entry uses family 4 (2917–2918), and the
legacy compact raw bridge is 2203. Source anchors:
`TernaryVmMachine.ExtendedSystemCall`,
`TernaryVmTypedEntry`, and `ExpandedVmMachine.SystemCall`.

A source scan of the current dispatcher cases and selector constants
did not find assignments in family 6 (4374–5102). Recommend reviewing
**family 6** as a distinct M1-only capability namespace rather than
reusing family 5's expanded array contracts with different ownership
semantics. The actual service operations, register contract, typed
outputs and selector numbers still require author approval; this
checkpoint assigns none. M1G-B must preserve prior profiles, reject
the raw bridge, implement real fetch/decode boundaries, and verify
those decisions before M1H's guest quota services.

## Verification

The independent Python state machine has two numeric-register
contexts, per-context budget and fault records, a simple pending
request ordinal and independent payload values. It does not
instantiate C# tokens, frame objects, page roots or register banks.
Eight seeded 200-operation traces (seed 20261227) exercise
scheduling, same-account distinct modes, successful and denied
service returns, forged/consumed/foreign ticket attempts, nested
entry, invalid outputs, protected edits, recovery, budget extension,
and actual exit/reload with PID reuse. Denials preserve registers,
PC, budget and payload values. The C# checker compares every
architectural observation, actual caller mode/kernel depth,
fault and step counter, both contexts' private payloads and the
page ledgers after every row.

| Outcome | Count |
|---|---:|
| Success | 798 |
| PrivilegeViolation | 287 |
| ContextStopped | 178 |
| InvalidSystemCall | 126 |
| InvalidProgramCounter | 115 |
| AccessDenied | 34 |
| InvalidOpcode | 33 |
| VmInstructionLimit | 20 |
| NoContext | 9 |
| Total | 1,600 |

Seven deterministic tests additionally cover invalid modes and
cross-kernel registration, budget-before-fetch, saved SP and
credentials, exact owner/tag preservation and foreign/stale handle
denial, output restriction, invalid continuation before copy,
transactional final-word and frame failures, and cancellation on
PID reuse. The eighth test replays the generated trace.

```sh
python3 -B verification/m1g-a/generate.py |
  diff -u verification/m1g-a/vectors.tsv -
python3 -B -m unittest discover -s verification/m1g-a -p 'test_*.py' -v
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~M1Processor|FullyQualifiedName~M1Stack|FullyQualifiedName~M1ContextMemory|FullyQualifiedName~M1PagedOwnership|FullyQualifiedName~M1Ownership|FullyQualifiedName~M1Backing|FullyQualifiedName~M1LocalHandle|FullyQualifiedName~ExpandedVmHandleTests'
dotnet test TRIAD.slnx -c Release
git diff --check
```

## Acceptance record

Linux x64 .NET 10: the focused Release suite passed all 56 tests.
All seven M1E-A/B/C, M1F-A/B1/B2 and M1G-A Python fixtures reproduced
byte-for-byte, and their nine model tests passed. Full serialized
Release: 2,204 passes, zero failures and eight environment-dependent
skips (seven native-build/AOT tests and the unconfigured external
simulator). The isolated M1 core build had zero warnings and errors.
Author reported that M1G-A passed on macOS on December 27, 2026. No commit or
tag was made here.

## Remaining boundary

See [M1G-B1](ternary-vm-m1g-b1.md) for the subsequent isolated integer decoder
and reviewed CopyWords binding; no automatic reuse of legacy or expanded-v5/v6 contracts. M1H quota delegation,
M1I shared grants and M1J modeled protected metadata/P5 compatibility
validation remain open. No complete M1 runner, OS or physical ternary
processor is claimed.
