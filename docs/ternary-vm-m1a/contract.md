# TRIAD · TernaryVM M1 memory contract

**M1A v1 · Approved by Jacob Jackson · 18 December 2026 · Baseline `5e52165b84daa33517dadd6437460aec57141538`**

Jacob Jackson approved P1 through P5 as presented in Draft 2 on 18 December 2026. This freeze defines the architecture for subsequent implementation. The legacy VM remains the only implemented profile at this baseline.

## Approved architecture

| ID | Previously approved | Approved decision | Main trade-off |
|---|---|---|---|
| P1 | 27-trit words and registers, 18-trit logical space, 6/6/6 paging, 729-word pages, TRIADVM 5 | Reserve on grant, zero for untouched reads, materialize on first write, explicit decommit | An untouched grant uses quota but no payload backing |
| P2 | 12-trit ID and 15-trit generation | Protected tags, per-slot generations, retirement without wrap, pins as explicit owners | Metadata cost and gradual loss of exhausted slots |
| P3 | User, Supervisor, Kernel and independent data/execute rights | Kernel-mediated transitions, precise faults, checked service boundary | Kernel checks on each privileged request |
| P4 | 531,441 initial words, delegated allocation, revocable grants, surviving recipients, dual metadata implementations | Separate global backing and local mapping charges, bounded metadata, simple sharing model | Shared mappings can exhaust local quotas before physical capacity |
| P5 | Legacy support conditional on no overhead | Separate legacy artifact with no legacy code in the M1-only build | Two build targets and extra regression work |

**Scope** — M1A closes the inventory, design and legacy baseline review. M1B–M1J still require implementation and evidence. The service calling convention and modeled metadata codec retain their separate reviews. The approved compatibility requirement remains to be demonstrated.

The following table maps the original decisions to the approved sections. Jacob Jackson approved all rows on 18 December 2026. The P1–P5 table above records the rationale and trade-offs.

| Decision | Contract section | Reason |
|---|---|---|
| D1 · Address and image | P1, P5 | Preserve the full logical range and separate incompatible formats |
| D2 · Paging | P1 | Bound payload storage by touched pages |
| D3 · Installed memory | P4 | Keep commitments independent of sparse residency |
| D4 · Managed identity | P2 | Reject forged and stale references while permitting relocation |
| D5 · Metadata | P4 | Compare a correctness reference with modeled ternary costs |
| D6 · Privilege | P3 | Delegate administration without granting arbitrary payload access |
| D7 · Services and grants | P3, P4 | Maintain explicit authority and keep shared objects alive through owner exit |

## P1 · Logical memory and page lifecycle

### Address and image rules

Each process has 387,420,489 word addresses in the half-open range [0, 387420489). One word holds 27 balanced trits. Use the full nonnegative numeric register value for an address. A signed 18-trit field alone would cut the positive range in half. Never reinterpret negative addresses as high addresses. Compute base plus signed displacement in a checked wider intermediate, validate the resulting address and then narrow it. No wrap or implicit masking. The exclusive empty SP can equal 387,420,489. A load from that value fails.

For a span, first require start in [0, top] and validate nonnegative length and require length ≤ top − start before touching memory. A zero-length operation may use a one-past endpoint inside its validated container, still requires authority and has no payload effects. Validate object indices before scaling by element width. Translate each covered page. A copy validates both complete spans and stages overlapping sources as if using a temporary buffer.

| Word address | Region | Page in region | Offset |
|---:|---:|---:|---:|
| 0 | 0 | 0 | 0 |
| 728 | 0 | 0 | 728 |
| 729 | 0 | 1 | 0 |
| 4,095 | 0 | 5 | 450 |
| 4,096 | 0 | 5 | 451 |
| 531,440 | 0 | 728 | 728 |
| 531,441 | 1 | 0 | 0 |
| 387,420,488 | 728 | 728 | 728 |

Translation uses two successive divisions by 729. The first remainder is the offset, the second is the page and the final quotient is the region. Keep a private root per process and instantiate second-level tables only for mapped regions. Start without a translation cache.

An M1 image begins with the following header, then exactly the declared number of existing 27-trit instruction words. This example shows the header only.

```text
TRIADVM 5
profile M1
entry 0
words 729
```

Allow one existing optional result line between entry and words. Preserve both supported float formats. Reject unknown versions, incompatible profiles, invalid word encodings, malformed counts, trailing payloads and entries outside the declared code. Validate the declared count in 1..387420489 and check page-rounded fit before allocating from untrusted sizes. Loading fails atomically.

Code starts at zero. Map it read-only and executable. Zero-fill padding and forbid executing it. The stack grows downward from the exclusive top. Start with an empty stack and reserve the highest logical page as the unmapped guard immediately below the stack. Validate and commit stack growth and guard movement together. Reject overlap with existing mappings. Clear released slots and tags, release complete unused stack pages, and move the guard back. Never reuse stale stack data. Stack pages are non-executable. The guard consumes virtual space only. Code must leave room for it.

### Page state transitions

| Event | Mapping | Committed pages | Resident payload frames |
|---|---|---:|---:|
| Grant one fresh anonymous page | Present, zero state | +1 | 0 |
| First authorized read | Unchanged, returns zero | 0 | 0 |
| First authorized write, even zero | Present, initialized | 0 | +1 |
| Further access | Unchanged | 0 | 0 |
| Add another process mapping | Same backing object | 0 | 0 |
| Remove a nonfinal mapping | Other mappings survive | 0 | 0 |
| Remove last mapping and final owner | Absent | −1 | −1 if resident |

Numbers are global deltas. A shared zero-state page has a single backing identity. First write through one mapping must become visible to the others under P4. Initialize the whole new frame before publishing it. Scrub returned frames before reuse. Drop empty second-level tables. Treat image loading as writes. An unmapped read or write faults and never creates a mapping. Decommit removes the mapping and its rights. Reusing the address needs a new grant. Never decommit pages beneath live objects or active pins.

In the prototype, reserving logical capacity cannot guarantee host RAM. Use a bounded, fallible backing provider. On allocation failure discard staged frames and preserve existing state. Test this with injected failure on the last page. A fatal host process termination is outside the recoverable guest fault model.

## P2 · Managed identity, ownership and retirement

The low 12 trits hold a local slot ID and the high 15 hold its generation. Encode each unsigned field independently with C(x,R) = x when x ≤ floor(R/2), otherwise x − R. The register value is C(id,531441) + 531441 × C(generation,14348907). Split the balanced fields before converting their residues back to unsigned values.

| ID | Generation | Register value | Meaning |
|---:|---:|---:|---|
| 0 | 0 | 0 | Null, permitted for an empty reference |
| 42 | 7 | 3,720,129 | Ordinary encoding |
| 531,440 | 1 | 531,440 | Highest slot, first use |
| 531,440 | 14,348,906 | −531,442 | Highest slot, last use |

Reserve any other zero-field combination. Null dereference faults. Nonzero encodings require a protected tag bound to the process incarnation, local slot and generation. Check that the slot is live before using its type, rights, base, extent, logical length or backing identity. Tags travel only through authorized allocation, entry, grant, typed store/load and reference moves. Ordinary numeric instructions cannot mint tags. Scalar overwrite clears a transient tag. Deny raw access to owning slots or managed pages. Disable the legacy raw address/generation bridge, including selector 2203. Equal integers in two processes convey no shared authority.

1. Start each slot at generation 1. Choose the lowest free ID for deterministic comparison. There are 531,440 usable IDs per process.
2. Removing the last local owner or revoking a grant invalidates that slot and all borrows through it. Advance its generation before reuse, even if another process still owns the backing.
3. Freeing generation 14,348,906 retires the slot for that process incarnation. Never wrap. Other slots remain usable. If none remain, signal HandleLimitExceeded even if pages are available.
4. Reusing a process ID requires a fresh protected incarnation and cleared tags, roots and saved frames. Never reuse a live or stale incarnation identity. Failed allocations consume no ID or generation.

An allocating operation returns an owning token. Use a checked nonnegative 27-trit count with maximum 3,812,798,742,493 for ownership. A plain register copy borrows through its live slot. Explicit retain creates an additional owner. An owning store retains the incoming value before releasing the displaced value. Self-replacement changes no counts. Moving ownership clears the source. Reject ordinary destruction of an owning token without a release or transfer. Preserve value-copy semantics for value types. Preflight nested updates, including duplicate children, count overflow and rollback on failure. Restrict owning object graphs to acyclic structures in the initial profile. Reject a cycle-forming store before mutation. This restriction needs review if a future language feature requires cycles.

An active kernel pin is an explicit lifetime hold. It prevents relocation and reclamation. Releasing the last ordinary reference invalidates user access immediately. The kernel drops pins at operation completion or cancellation, including process teardown. Reclaim exactly once after all owners and pins disappear. A controlled move updates the protected object record once and preserves every live alias, its generation and contents. Reject a move of a pinned object. No automatic compaction is required.

## P3 · Privilege, requests and faults

### Mode and permissions

| Mode | Permitted authority | Always protected from this mode |
|---|---|---|
| −1 User | Own mappings, authorized grants, checked services | Other contexts, kernel state and credentials |
| 0 Supervisor | User rights plus specifically delegated management of named processes | Private payloads without grants, page tables, quota ceilings and privilege controls |
| +1 Kernel | All simulator state for trusted maintenance | Must enforce caller authority when acting on a request |

An account, including an administrator account, cannot select processor mode. The kernel assigns identity, mode and delegation. Data rights are −1 none, 0 read-only, +1 read/write. Execute is a separate trit with 0 denied, +1 permitted and −1 reserved. Reject writable executable mappings. Fetch requires execute and a valid instruction extent. Data access requires both mapping and object permission where applicable. Raw instructions can reach only allowed code reads, ordinary stack data and authorized raw pages. Use this rule for monitor, typed entry, bulk operations and diagnostics exposed to guests.

### Entry, return and switching

A service instruction enters Kernel through a fixed trusted vector. Save caller incarnation, mode, register values and tags, faulting and continuation PCs, SP, roots and budget in a protected frame. Use a separate kernel stack. A request cannot supply its own return state. The initial prototype makes no nested guest service entries. Supervisor is a separately scheduled context. User code cannot make itself Supervisor via a call.

On success, validate the saved context, restore it, apply only declared outputs, resume at the continuation PC and consume the frame once. A valid continuation must be executable. Check it before committing service side effects. On denial, expose the faulting PC and leave the caller stopped. Only trusted recovery can resume a valid continuation or retry. Never automatically retry a denied instruction. An invalid kernel return frame stops the affected context without entering a guest-selected mode. Save and restore tags and credentials with each switch. Invalidate any cached translations before reuse.

### Service boundary

Use the existing extended-service mechanism for an eventual M1 binding. The current source routes service 13 via r5 and uses family 4 for typed entry. Treat family 5 as provisional, pending a collision check at implementation. Operation numbers, register assignments and calling convention require a separate binding review before M1H. The following names specify observable effects.

**December 27, 2026 implementation decision:** Family 5 was found occupied.
The author approved reserving family 6 (4374–5102), and separately approved
CopyWords at selector 4375 using SYS 13/r5, r0 source, r2 destination,
r3 positive count, with all registers preserved on success. Only the
caller’s accessible numeric mappings are reachable, including dedicated
shared buffers installed by the [M1I-A kernel](../ternary-vm-m1i-a.md). See [M1G-B1](../ternary-vm-m1g-b1.md).
The author subsequently approved the eight additional bindings in
[M1G-B2B](../ternary-vm-m1g-b2b.md): selectors 4376–4383 for
RequestPages, ReleasePages, CreateObject, RetainObject, ReleaseObject,
MoveOwner, ObjectLoad and ObjectStore. They share the protected local
12/15-trit slot/generation namespace; raw extents are linear and cannot
be retained. Only reference-free, 27-trit word object creation and scalar
object access are exposed. Zero-span copies, other object layouts, guest
ownership spills still need separate integration.
On December 28 the author approved [M1H-B](../ternary-vm-m1h-b.md),
SYS 13/r5 = 4384, r0 supervisor-local delegation ID, r2 absolute page
limit. Success preserves all registers. Provisioning and withdrawal
remain trusted kernel operations.
[M1I-B](../ternary-vm-m1i-b.md) binds selectors 4385–4391. The approved
guest interface splits Grant into an offer and recipient acceptance.
Only acceptance installs the mapping and charges the recipient.

The author approved [M1J-F](../ternary-vm-m1j-f.md) separately. SYS 13
selector 4392 takes r0 delegation ID, r2 pages and r3 rights and returns
an untagged supervisor audit receipt in r4. Placement immediately maps
private pages in the target and charges its quota. Selector 4393 collects
the existing target-local owner, base, count and rights in r0/r2/r3/r4.
One uncollected placement is allowed per target. Withdrawal or supervisor
exit preserves the target's placement.

The separately approved [M2B2](../ternary-vm-m2b2.md) object stack
services use SYS 13 with r5 selector and r3 stack-relative word offset.
4394 consumes the r0 owner into the slot, 4395 returns a borrow in r0
and 4396 consumes the slot owner into r0. All other registers are
preserved. No operation overwrites a live owner. A denial preserves
both destinations and sources.

| Request | Successful effect |
|---|---|
| RequestPages(count, rights) | Return an owned extent token and page-aligned private base |
| ReleasePages(token) | Release the complete owned extent after validation |
| AssignQuota(target, amount) | Adjust a delegated process limit within the supervisor ceiling |
| PlacePages(target, count, rights) | Reserve in the delegated root and return a non-authorizing receipt to the supervisor |
| CollectPlacement() | Transfer the pending private owner into the caller's register bank |
| CreateObject(type, length, placement) | Validate the arena, layout, ownership and nonoverlap, then return a tagged owner |
| Retain / Release | Update validated local ownership and backing lifetime |
| Grant(handle, recipient, rights) | Install a recipient-local handle and return a revocation token to the grantor |
| Revoke(token) | Withdraw that grant and invalidate its aliases atomically |
| Publish / Acquire | Order completed writes and subsequent reads of the shared object |

Raw grants and managed arenas never overlap. An untrusted allocator may suggest placement. Only the kernel changes protected records. A supervisor can request placement for an authorized subordinate. The subordinate receives the payload authority. The supervisor receives only a management receipt.

### Deterministic failure order

Check budget before fetch. If the budget is exhausted, stop with VmInstructionLimit and charge no extra step. Otherwise count one attempted instruction, including a fetch fault. Fetch precedes decode and instruction-specific checks. For each following stage inspect operands in declared order, source before destination and addresses in ascending order. Return the first failure in that order. A caller cannot probe another process's mappings.

| Stage | Condition | Outcome |
|---|---|---|
| Load | Invalid image, profile, option or layout | Reject before activation |
| Fetch and decode | Outside code, absent mapping, execute denied, malformed opcode | InvalidProgramCounter, UnmappedAddress, AccessDenied or InvalidOpcode respectively |
| Privilege | Protected state edit, unauthorized transition, raw bridge, fabricated return | PrivilegeViolation |
| Request | Unknown service, invalid count or reserved flags | InvalidSystemCall |
| Identity | Null dereference, forged, foreign, stale, retired, double-released or revoked token | InvalidHandle |
| Authority | Missing right, undelegated target, raw managed access or forbidden transfer | AccessDenied |
| Object | Wrong type, bad index or extent, cycle-forming store | ObjectTypeMismatch, ObjectBounds or OwnershipViolation |
| Address | Invalid stack span or guard collision, raw range overflow | StackBounds or MemoryBounds |
| Translation | Missing local mapping or denied mapping rights | UnmappedAddress or AccessDenied |
| Lifetime | Active pin blocking move or busy extent, reference count overflow | ObjectBusy or ReferenceOverflow |
| Capacity | No slot, then quota, metadata or backing failure | HandleLimitExceeded or MemoryLimitExceeded |

For a denied operation permit only trap state, fault PC, protected diagnostics, attempted step and actual observation counters. Preserve payload, destination registers, SP, tags, mappings, generation, ownership, quota balances, input cursor and external output. Stage results before publication. Never output a prefix when a later permission check fails. Host I/O failure after authorized output is a separate condition. Use a test that rejects the last word of a cross-page copy, then issues a valid operation through trusted recovery. Existing v1–4 traps and typed parse statuses stay unchanged.

## P4 · Quotas, sharing and metadata costs

### Four ledgers

| Ledger | Charge | Release |
|---|---|---|
| Installed payload capacity | One commitment per unique backing page, including code, stack and data | Last backing hold ends |
| Local quota | Each mapped page in that process, including shared pages | Mapping removed |
| Resident payload | One actual frame per materialized backing page | Frame reclaimed |
| Protected metadata | Tables, tags, descriptors, grant records and saved state | Corresponding record destroyed |

Default global capacity is 531,441 words or 729 pages. Accept decimal positive multiples of 729 up to 387,420,489 through the M1-only `--memory-words` option. Reject overflow, misalignment and zero before load. No resizing during a run. A single process defaults to the global page limit. A kernel-assigned supervisor ceiling limits the sum of subordinate assigned quotas. Lowering a limit below current use fails. Withdrawn delegation ends management authority immediately. Kernel management continues for existing allocations.

Quota assignment alone does not guarantee global space. A grant must fit the target limit and any new unique backing must fit global capacity. A failed request changes neither. Apply local and global limits to the rounded allocation including headers. Round once for each mapped extent. Multiple objects sharing a private arena page do not multiply its page charge. Do not charge an alias of an existing local grant again unless it creates another mapping.

**Worked example** — Start with two already-running contexts. Values below show the extra cost of one two-page, shareable buffer. Code, stack and unrelated pages are excluded.

| Event | Global commitments | A mappings | B mappings | Resident frames |
|---|---:|---:|---:|---:|
| A reserves two pages | 2 | 2 | 0 | 0 |
| A writes a header on page one | 2 | 2 | 0 | 1 |
| B accepts a read-only grant | 2 | 2 | 2 | 1 |
| B reads untouched page two | 2 | 2 | 2 | 1 |
| A exits | 2 | 0 | 2 | 1 |
| B releases its last reference | 0 | 0 | 0 | 0 |

Global commitments belong to backing objects. No new charge is imposed on B when A exits. This avoids revoking a valid grant because the original allocator disappeared.

### Grant lifecycle

Begin with dedicated, page-aligned, reference-free shared buffers. Reject sharing private arena pages containing unrelated objects. This avoids exposing neighboring allocations or embedding foreign nested handles. Sharing a private buffer requires an explicit copy into a shareable buffer. Keep grants non-executable. Rights can only narrow. Disable onward delegation in the first binding until a separate authorization protocol is defined.

Give the grantor and the kernel authority to revoke the named grant. A supervisor needs explicit revocation authority. On grantor exit the kernel retains revocation authority and surviving recipients keep their grants. Recipient exit closes its own mappings. Serialize revocation with access at instruction boundaries, invalidate affected tags and translations, and preserve unrelated grants. Revocation cannot retract bytes already lawfully copied.

Begin with one writer and multiple readers. Publish returns a monotonically increasing sequence for the object. Acquire succeeds when the requested sequence has been published. For a future sequence, Acquire returns a nonblocking pending result with no payload changes. A successful acquire orders earlier published writes before subsequent reads. It does not promise an immutable snapshot. Applications requiring a stable buffer must coordinate reuse. At the largest positive 27-trit value, reject another publish with ArithmeticOverflow and preserve the sequence.

### Metadata and evidence

The author approved the [M1J-A layouts](../ternary-vm-m1j-a.md) for
two-word page entries and three-word object descriptors. Their isolated
codec and sparse store tests precede live integration and the stage J
guest comparison below.
[M1J-B](../ternary-vm-m1j-b.md) implements the approved region and backing
records and runs the vector probe with modeled page metadata. [M1J-C1](../ternary-vm-m1j-c1.md)
connects the descriptor codec and local ownership records.
[M1J-C2](../ternary-vm-m1j-c2.md) adds control records for quotas,
delegations, grants and publication. [M1J-C3](../ternary-vm-m1j-c3.md) adds
processor state, service snapshots and protected stack tags. [M1J-D](../ternary-vm-m1j-d.md)
compares the required vector and three supplemental traces. [M1J-E](../ternary-vm-m1j-e.md)
exercises P5 without changing the following acceptance requirements.

Use the same limits on logical table entries, tags and grants for both implementations. Require runs to record these limits and the backing-provider configuration. Start with the architectural page and handle limits per context. Limit live grants to available recipient slots, live page records to virtual page count and saved service frames to one per active context in the non-nested prototype. Enforce host resource limits separately and label host allocation failures. Metadata is outside the payload budget. A future hardware area model must include both.

The host implementation is the reference. In modeled mode protected ternary words are authoritative. The legacy three-word descriptor cannot encode the expanded layout unchanged. Require a separate reviewed codec and round-trip tests before claiming modeled support. Compare identical guest traces and independently computed outcomes. Record guest transfers, translation work, handle checks, modeled metadata reads/writes, reserved and peak active words, resident frames, elapsed time and host allocations separately. Mark unmeasured quantities explicitly.

## P5 · Compatibility without a legacy execution cost

The request for no overhead needs a defined boundary. A wall-clock benchmark cannot prove a universal zero. The approved guarantee is an M1-only executable whose execution path and loaded code exclude legacy support. Provide a separately built legacy executable for TRIADVM 1–4 with the existing 4,096-word memory and original or packed allocator. Keep the normal M1 launch direct. An optional external launcher may inspect the header once, with its startup cost reported separately. No silent fallback or in-process compatibility switch.

| Input | Legacy executable | M1 executable |
|---|---|---|
| Versions 1–4 | Preserve current version-specific semantics | Reject |
| Version 5 with M1 profile | Reject | Accept supported configuration |
| Unknown version or incompatible allocator | Reject | Reject |

Recompile sources for M1. Never reinterpret old address/generation pairs as local IDs. New protection, tag and translation costs are M1 features and must be reported separately from compatibility costs.

1. **Structural gate.** Build the same M1 target alone and alongside the legacy target. Compare normalized executable code, dependencies, enabled features and loaded modules. Investigate any differences. Require zero additional version tests, dispatches, allocations, metadata accesses or compatibility state in the M1 path. Verify through generated-code inspection and traces.
2. **Legacy gate.** Compare v1–4 fixtures, invalid images, float formats, typed input, traps, budgets and final ownership against the frozen behavior. The A4 matrix contains only v2 images. It cannot alone establish all-version compatibility.
3. **Measurement gate.** Run matched M1-only and co-installed builds on the same machine, alternating order with the same images, tiering and profiler settings. Report startup, steady-state timing, peak storage and drift separately. Retain all samples. Investigate reproducible regressions before accepting. Do not infer zero from a nonsignificant difference or adopt an unapproved tolerance.
4. **Distribution cost.** Report the separate artifact's disk footprint and maintenance cost. If the condition includes zero extra installed bytes, distribute legacy support only as an optional download.

## Acceptance probes and stage boundaries

| Stage | Minimum discriminating test | Expected evidence |
|---|---|---|
| B | Centralize existing fetch, data, stack, monitor, bulk and diagnostic paths without changing the legacy ABI | A4 comparison plus invalid fetch, final-word denial, trap order and ownership tests |
| C | Map at 531,440 and 531,441, and touch the final logical word in a data-only fixture with no stack reservation | Correct translations, sparse frame counts, out-of-range rejection |
| C | Run one image at 531,441 and 1,062,882 words. Test exact fit and a failed extra page | Stable output and unchanged state after denial |
| D | Seed one slot at generation 14,348,905. Allocate, free, allocate and free again | Final generation usable once, slot retired, old aliases fail, next slot works |
| D/E | Move an unpinned object, reject a pinned move, replace an aliased child and inject a failed nested update | Stable identity, exact counts and no leaks |
| E/F | Copy across a forbidden final page. Repeat with equal numeric IDs in different contexts and same-user credentials | No partial writes or cross-context disclosure |
| G | Forge a return, reuse a consumed frame and try to change a root in Supervisor mode | Denials without elevation or foreign register exposure |
| H | Delegate three additional pages, assign two to A and one to B, then request another | Reject the fourth page. Release a page, lower the corresponding assignment and reassign within the ceiling |
| I | Repeat the two-page example in both exit orders with revocation and a third unrelated process | Exact ledgers and one final reclaim |
| J | Run both metadata implementations with profiling on and off. Cross a region with three 8,192-word vectors | For A[i] = i and B[i] = 8191 − i, each output is 8,191 and the sum is 67,100,672 |

A4 is a legacy correctness baseline. Preserve all 840 timings, including the three buffer-traversal drift warnings. New-profile tests and performance comparisons remain future work. Keep the first M1B change limited to the existing VM access paths. Separate any correction of a discovered legacy defect from the behavior-preserving refactor.

## Source anchors

At the baseline, TernaryVmMachine.cs lines 88–136 charge steps before fetch and distinguish instruction-limit stops. Lines 857–875 route extended selectors. TernaryVmTypedEntry.cs reserves family 4. TernaryHeapAllocator.cs lines 30–42 and 77–80 use a global generation and separate pinned-state behavior. The per-slot retirement and pin rules here apply only to M1. TernaryVmImage.cs lines 9–28 accepts versions 1–4. The new loader and separate packaging are implementation targets. The exact service binding remains pending.
