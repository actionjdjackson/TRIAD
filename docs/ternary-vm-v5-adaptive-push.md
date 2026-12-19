# C4C • Adaptive integer push

**Design for review.** C4C provides an executable reference for candidate
selection. It enables no selector, TIR operation, compiler mode or default.
Baseline C3D revision 9a2835d12a252162365e9b8f4b305b575721ce43.

## Decision to test

Try 3×, then 2×, then ceiling 1.5× when a growable integer array is full.
Choose the first feasible replacement for this append. Retain first fit
within each candidate. The policy has no knowledge of future pushes.
Keep ordinary compilation, explicit fixed-factor modes, fixed-capacity
declarations, array-valued push, copy, pop and explicit reserve unchanged.

C4B modeled 4,250 selected budget combinations per policy. The three-factor
rule completed 2,164, including the 1,716 tripling successes. It missed 613
cases where a fixed policy completed. The model assumes exact preflight for
free. Test the hypothesis that the added successes justify the cost of the
extra checks. Measure cost against both fixed growth and an equivalent
single-candidate transaction so instruction fusion is accounted for.

## Proposed interface

* Opt in through a separate experimental compiler entry point, initially
  limited to the existing named mutable receiver and scalar ti<1..27> push.
  Avoid adding a fourth enum member to existing benchmark enumerations.
  Evaluate the argument exactly once before reading the receiver's current
  state. For a.push(a.pop), the pop takes effect first. Earlier argument
  effects survive a later fault.
* Proposed TIR effect `mem.push.adaptive %buffer,%value` has no destination.
  Require buf<ti<W>> and exactly ti<W>, 1 ≤ W ≤ 27. Reject all other types
  during validation. Keep trit and bool distinct from integers. Float tags
  30 and above remain reserved. Require parser/printer round trips, both
  operand uses, mutating-effect tracking, and conservative lifetime analysis.
  Preserve block aliases and independent mem.copy values. Reclaim only
  after successful last use under an existing proof. No new alias proof.
  Reject unsupported targets before emission, including unreachable blocks.
* Lower to a single proposed expanded v5 SYS 13 service HPUSHADAPT with
  full signed r5 = 3653, r0 = packed handle, r2 = signed element, r3 =
  positive integer width. The service infers length and capacity. Preserve
  all registers except r1, set r1 to zero on success and advance PC once.
  Keep 3650 and 3652 invalid, including the existing adjacent-selector tests.
  Reject truncated lookalikes. C4C leaves 3653 invalid too. A future
  implementation must explicitly gate the experimental service. Existing
  v5 machines with the gate off retain InvalidSystemCall. No image format
  change, raw address, page map, preflight token or retry handler.
* Charge one TIR instruction before the effect and one VM step per attempted
  SYS. Normal operand loads and compiler budget checks cost VM steps as usual.
  No guest interruption between candidate checks and publication. On failure
  retain the faulting PC, SP and all registers. Only terminal state, trap,
  attempted step and documented diagnostics may change. No guest-visible
  reserve followed by a potentially failing append. The older HRESERVE and
  mem.push.inplace sequence keeps its existing separate failure boundaries.

## Ordered validation and selection

1. Check the full handle and generation (MemoryBounds), then require at
   least three words (InvalidAllocationSize). Require r3 in 1..27 and
   stored signed tag equal to +r3 or −r3 (BufferTypeMismatch).
2. Check 0 ≤ length ≤ capacity = actual extent words − 3, otherwise
   InvalidAllocationSize. Require r2 within ±((3^r3 − 1)/2), otherwise
   ArithmeticOverflow. Check full widths before narrowing. Raw HSTORE
   can forge headers. Never trust header sizes or infer payload types.
3. With spare capacity, preflight the distinct missing pages for the
   payload and length stores, even for zero. Insufficient frames trap
   MemoryLimitExceeded. Write the element before incrementing length.
   Preserve capacity, tag and identity. This path accepts fixed buffers.
4. A full fixed buffer traps IndexOutOfBounds. For full growable capacity
   c = 0 try only 1. Otherwise generate 3c, 2c, c + ceil(c/2) using checked
   wide arithmetic. Clamp each to MaximumSingleWordArrayCapacity
   (387,420,486), remove duplicates in order and discard values ≤ c.
   No exact-fit retry beyond these candidates. No surviving feasible
   candidate means MemoryLimitExceeded. Only resource insufficiency permits
   trying the next candidate. Treat invariant violations as implementation
   failures. Never reinterpret other traps as pressure.

The TIR interpreter uses the same candidate order with its own cell budget.
Require candidate ≤ Array.MaxLength and candidate ≤ maxCells − cells while
the original cells remain charged. Replace storage on the same RuntimeBuffer,
refund old capacity after success, append once and charge no extra allocation
identity. The interpreter models neither gaps nor frames. A capacity read
can differ across targets or resource settings, which can affect later
control flow. Compare exact capacities only under equivalent choices.
Check values and aliases under ample resources. Keep target-specific
exhaustion expectations separate.

## Protected heap transaction

Work synchronously with the source live. For each candidate size C, find
the first contiguous C + 3 word destination in the current free partition.
Use a private reversible logical reservation as in E3B. If a candidate
fails, restore the free partition before probing the next one. No trial
writes, page attachments, identifier allocations or generation changes.
Equivalent read-only first-fit lookup is permitted if commit verifies
the identical extent. No guest-visible feasibility query is required.

For each destination D compute the following sets of absolute page numbers.

* R contains resident heap pages before the attempt. F is the current free
  frame count after image, stack and heap charges.
* W covers the three destination header stores and nonzero live payload
  stores at D + 3 + i. Skip implicit-zero spans and never inspect spare
  slots. Staging fits iff the count of W outside R is at most F.
* U covers all mapped extents after replacement, including the entire
  destination and all neighbors. After release, resident heap pages are
  (R union W) intersect U. Only pages with no remaining owner are freed.
* A is the page of D + 3 + length. Add A to this post-release set even
  when appending zero. The resulting count must be ≤ |R| + F. A source
  frame can fund this final store only after its last owner disappears.
  Do not charge the append page twice or assume every source page is freed.

These sets specify behavior. Implement with address-ordered scans and page
owner counts where possible. Account for any scratch storage separately.
After both checks pass, perform the E3B sparse relocation, redirect the
same handle, update size metadata, detach the saved source and then write
the element and publish length last. No modeled guest failure is allowed
after the first write. If a supposedly guaranteed operation fails, flag an
invariant violation. No rollback guarantee for host process failure.
On rejection preserve every header, live and spare cell, mapping, resident
frame, shared neighbor, allocator gap, handle, generation and alias.

## Verification and measurements

Run `python3 -B scripts/check_adaptive_push.py` for the C4C design vectors.
The checker models geometry and selection only. Port these vectors to actual
heap tests in C4D. Verify exact candidate order, selected size, failed-state
snapshots, first-fit reuse and allocator invariants. Include paired cases
where source release funds the append and where shared owners prevent it.
Exercise a zero store, a split header, a dirty spare cell and sparse copying.

C4E and C4F must test invalid and stale handles, malformed extents, invalid
widths, width overflow, fixed full and spare arrays, self-pop, source copy,
block aliases, last use, disabled feature gates, and budgets one step short.
Test profiling both ways. C4G should replay C3D workloads with reclamation
off and on. Recompute available working frames from each actual image.
Sample paired budgets directly. Do not assume monotonic adaptive success.
Keep negative results. Two C4B predictions with reclamation enabled follow.

| Workload | Rounds | Logical pages | Working frames | Prediction |
|---|---:|---:|---:|---|
| equal | 726 | 3 | 4 | Three-factor completes. All fixed factors fail. |
| three | 726 | 4 | 5 | Three-factor fails. Direct 3× to 1.5× succeeds. |

Use a versioned adaptive counter group. Preserve E3D HRESERVE definitions.
Count attempts = spare successes + growth successes + terminal failures.
For full growable operations count distinct candidates tested = logical
rejects + staging rejects + append rejects + growth successes. Attribute each
rejection to the first failing check. Record initial one separately, then
chosen factors by first surviving origin after clamping. Record actual
preflight payload reads across all attempts, copy-pass reads, nonzero
payload copies and append stores separately. Measure live elements moved,
provisional logical peak, pre-detach and post-append physical peaks,
VM steps, TIR instructions and host timing with diagnostics disabled.
Diagnostics must never affect allocation decisions.

## C4D heap checkpoint

The internal ExpandedVmHeap.PushAdaptive(handle, value, expectedTag) accepts
a decoded handle and signed inputs. It returns a nullable guest trap. This
checkpoint adds no SYS dispatch, TIR syntax, frontend flag or default change.

Hypothesis before VM testing: fallback can admit an append when the first
destination needs too many pages or has no contiguous fit. Test that the
last source owner can fund an append but never a staging write. The model
above predicts the same decisions with diagnostics disabled.

Preflight reuses ordered sparse traversal. When staging leaves no free frame
and the append page is still cold, scan the old extent for one resident page
with a single owner outside the destination. Traversal uses constant auxiliary
state. Time depends on source pages, resident payload and first-fit search.
Rejected physical candidates may repeat traversal. Only an accepted candidate
attaches pages or writes. After redirect and detach, a failed promised write
is an internal invariant violation.

Attach ExpandedVmAdaptiveMetrics to the heap explicitly for version 1 host
diagnostics. Counts accumulate per instance. Provisional peak words include
the source plus pending extent on every successful logical reservation.
Frame peaks include all users of the memory pool, sampled before detach and
after append separately. Copy reads and preflight reads count resident
payload cells visited, including partial failed probes. AppendStores counts
one payload store per success, including zero. Legacy HRESERVE request and
copy counters remain separate. To run the targeted heap tests use
`dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmAdaptivePush`.

Run `python3 -B scripts/check_adaptive_preflight.py` for 30,000 seeded
comparisons between the C4C set model and a Python transcription of the
ordered page scan. This checks the scan algorithm separately from C#.

## C4E implementation boundary

Handwritten TIR can use the adaptive effect in the interpreter. The heap
and interpreter share candidate generation in TRIAD.Architecture. Each
checks feasibility against its own resources. Lifetime analysis permits
the same direct last-use proof as reserve and retains transferred aliases.
Native and VM emission reject the operation in every block. The source
compiler and guest service remain disabled at this checkpoint.

## C4F–C4G implementation and evidence boundary

The preceding C4C/C4E sections describe historical checkpoints. At C4G-D,
`CompileWithAdaptivePush` (and its file entry point) opts named mutable
integer-array scalar push into the validated effect. Expanded v5 emits
SYS 13 selector 3653 only with `enableAdaptivePush: true`; execution
requires the same explicit machine opt-in. The existing width/tag checks,
fixed-capacity behavior, staged first fit and last-use rules apply.
Ordinary source compilation, native emission, earlier VM image versions
and disabled guest selectors remain unchanged. The fixed-factor and
direct candidate overrides in the research harness are host-only.

The [C4G results and reproducible audit](ternary-vm-v5-adaptive-results.md)
record the measured policy trade-offs and isolate instruction fusion from
adaptive selection. Do not infer hardware performance or typed-array
support from those integer results.

## C4H-C — float extension

See [float array growth](ternary-vm-v5-float-growth.md). Tags 30 and 31
extend the existing opt-in service to strict canonical float operands.
The preceding C4C–C4G integer contract and historical evidence remain
unchanged; no measured float performance claim is made here.
