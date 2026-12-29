# M1H-A · Local page quotas and delegated management

December 28, 2026. The author reported M1G-B2B passing.
This checkpoint tests the [M1A P4 quota rules](ternary-vm-m1a/contract.md)
through the isolated kernel and trusted scheduling harness.

## Hypothesis

Charging each mapping once at reservation and checking whole operations
before the first new mapping should enforce local limits independently of
global commitments. In the H acceptance case a supervisor should be able
to redistribute three additional pages only after release and an explicit
assignment reduction. Changing a quota should leave payload, mapping and
residency counters unchanged. Default limits should preserve prior results.

## Implementation and scope

One page contains 729 words. An unconfigured context defaults to the
installed page count. The private kernel stores overrides by live context
identity. Each limit is an absolute count of mapped pages, including code.
Existing mappings establish the lower bound. Local limits range from zero
through installed capacity in this private-memory checkpoint. A context
with no mappings can have a zero limit. The loader still uses the default
limit and validates the complete code footprint before admission.

Every new mapping must fit the local headroom and the global commitment
budget. The existing mapped-page count supplies the charge. Removing a
mapping returns local headroom immediately. Stack growth and managed
placement check the entire set of missing pages before reserving the
first page. The guard stays unmapped. Objects sharing an existing private
arena page need no additional quota for that page. A pin-held backing
continues to count. Relocation retains the existing conservative rule
of fitting both old and newly required mappings during staging.

The trusted kernel configures supervisor ceilings and names subordinate
contexts by incarnation. It checks the sum of **assigned** limits.
This sum can exceed available physical headroom because a limit grants
permission to request pages without reserving them globally. A supervisor
can adjust limits only for named targets. The harness derives the caller
from the scheduled runnable bank and checks Supervisor mode. The same
account gives no additional authority. No management operation transfers
payload rights. Delegation withdrawal preserves the target limit and
allocations. Exit removes management links in either direction and
reusing a numeric PID never reinstates delegation.

Host-reference choices for review:

- Each ceiling includes all delegated targets' absolute page limits.
  A target's current limit must fit on admission. A repeated delegation
  of the same target is idempotent. Self-delegation is denied.
- Where the kernel has named more than one supervisor for a target,
  every applicable ceiling must still hold after an edit. Assigned totals
  are recomputed with wide sums. No second mutable total is maintained.
- Malformed local limits produce InvalidSystemCall. A limit below current
  usage or a ceiling overflow produces MemoryLimitExceeded. Unauthorized
  callers and unnamed targets receive AccessDenied. Trusted management
  edits are blocked during a live protected service frame.
- These controls are internal host methods. Scheduling-harness calls
  consume no guest steps. Existing guest instructions keep their step
  counts and denial behavior. No selector, image format, CLI flag or
  privilege transition was added.

The protected dictionaries and sets use host storage. Metadata transfers,
area and timing remain unmeasured. Shared-page charges, supervisor-requested
placement, guest administration and modeled metadata remain separate work.

## Verification

The M1A H scenario starts with two one-page images under a five-page
ceiling. A and B get limits of three and two. A fourth additional page
is denied. A cannot shrink its limit below use. After A releases one
mapping, B still cannot increase its limit until A's assignment falls
to two. The supervisor can then raise B's limit to three.

The independent feasibility check enumerates 1,400 combinations of
ceiling, starting assignments, current use and proposed limit. It
recomputes the candidate sum directly and compares the decision, both
limits, global commitments and residency. Additional cases cover
explicit withdrawal, PID reuse, global competition, protected frames,
stack/arena rollback, same-page objects, relocation and pinned lifetime.

An encoded User program requests two raw pages with only one page of
local headroom. It stops at PC 3 after four attempts with no receipt
or partial grant. The supervisor increases the allowance. The stopped
user still needs trusted recovery. On retry the program receives slot
one, generation one, and halts at exactly six attempts.

```sh
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~M1Quota|FullyQualifiedName~M1OwnershipService|FullyQualifiedName~M1Processor'
dotnet test TRIAD.slnx -c Release
```

## Test record

Linux x64, .NET 10.0.100. The focused run passed 21 tests, including
six quota tests. The unfiltered VM project passed 1,061 tests with
one platform-dependent NativeAOT skip and zero failures. The ten
existing M1E–M1G Python fixtures regenerated byte-for-byte and all
17 model tests passed. The 1,400-case feasibility check is part of
the new C# suite.

A fresh build after applying B2B and H-A without staging produced zero
warnings and zero errors. The owned-object example returned 42 in 15
steps with 1,458 words. The scalar FLOAT example returned 2 in six
steps with 729 words. These checks cover the existing single-process
defaults. The author subsequently reported M1H-A passing.

## Original proposal, subsequently approved in [M1H-B](ternary-vm-m1h-b.md)

Reserve SYS 13/r5 = 4384 for AssignQuota. Use r0 for a supervisor-local
delegation identifier and r2 for the absolute new quota in pages.
The trusted kernel would bind each positive identifier to a specific
subordinate incarnation and never reuse an identifier within the
supervisor's lifetime. A stale identifier would remain invalid across
withdrawal and PID reuse. The identifier would be meaningful only in
the caller's protected delegation table. This avoids accepting a PID
as authority at the cost of one protected lookup and a per-supervisor
identifier counter. Preserve all registers on success and use the
existing precise service denial and continuation checks. Keep
provisioning and withdrawal kernel-only. The selector remains unbound
in H-A.
