# M1H-B · Supervisor AssignQuota

December 28, 2026. The author reported H-A passing and approved
SYS 13 with r5 = 4384, r0 = supervisor-local delegation identifier,
r2 = absolute page limit, preserving all registers on success.

Hypothesis: resolving a delegation inside a validated service frame
should reproduce H-A quota decisions, preserve the entire bank and
prevent withdrawn or recycled process identities from regaining access.

## Calling convention and authority

A scheduled Supervisor uses SYS 13 with the following numeric operands.

| Register | Meaning |
|---|---|
| r5 | 4384, AssignQuota |
| r0 | Positive delegation identifier in this supervisor's table |
| r2 | Absolute target page limit, including existing code and stack pages |

The kernel provisions the ceiling and targets through H-A controls.
The new TryDelegate overload returns the identifier to the trusted host.
A supervisor image can use a provisioned ID in its initial program.
The standalone CLI admits a User, so a successful call needs the
multi-context kernel harness. No guest provisioning, target discovery,
payload rights, cross-process grants or new image fields are introduced.

Each live supervisor has one protected ID-to-context dictionary and a
monotonic counter. IDs start at one. Repeated provisioning of the same
live relation returns its existing ID. A denied admission consumes no ID.
Withdrawal and target exit erase the entry. A later delegation receives
a fresh ID even if the same PID or context returns. Exhaustion of positive
27-trit values gives HandleLimitExceeded for new relationships without
wrapping. Supervisor exit destroys the namespace. Equal numbers in
different supervisor banks select only their own local relationships.
The metadata uses host storage. Reverse lookup scans current entries.
Modeled storage, hardware latency and transfer costs remain unmeasured.

## Execution and denial order

The normal budget, fetch, decode and selector checks apply. User mode
gives AccessDenied before interpreting arguments. Owning numeric inputs
are denied. A nonpositive identifier or a limit outside zero through
installed pages gives InvalidSystemCall. Check the executable continuation
before service effects. The synchronous return path validates the protected
ticket, mode, caller, root and saved bank. An unknown, withdrawn or stale
positive identifier gives AccessDenied. This avoids disclosing whether
a particular PID exists. A quota below use or above any applicable
supervisor ceiling gives MemoryLimitExceeded. Limits include all mapped
pages and assignment alone reserves no global backing.

Success changes the target limit and advances the caller. A denial
stops at the faulting PC. Both preserve register words, tags, owners,
SP and payload. Each admitted attempt costs one step. The trusted
management API remains frozen during service entry. Only the checked
AssignQuota frame can apply this operation through that boundary.
The asynchronous Probe/Copy harness rejects invented quota requests.

## Reproduction

```sh
python3 -B verification/m1g-b2b/generate.py | diff -u verification/m1g-b2b/vectors.tsv -
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~M1AssignQuota|FullyQualifiedName~M1Quota|FullyQualifiedName~M1OwnershipService|FullyQualifiedName~M1InstructionExecution'
dotnet test TRIAD.slnx -c Release
```

The historical unknown-selector probe uses 4385 now that 4384 is bound.
Its regenerated trace preserves the expected statuses. The new tests
exercise encoded instructions, local namespaces, withdrawal, PID reuse,
owner preservation, competing ceilings, recovery, invalid request shape,
invalid continuation, budget exhaustion and fabricated host attempts.
