# D7C-2B-2F — adaptive growth with a known allocation pattern

## Evidence from D2E

Run `python3 -B scripts/study_bulk_headroom.py PATH_TO_STANDARD_ZIP`
with the original D2E pressure standard archive. Omit the argument for
the synthetic study alone. The script checks the whole archive hash,
then matches each fault PC to SYS 13 in the assembly and encoded image,
the preceding selector load and r5. In atomic copy failures it checks
the pop result register transfer and the matching stack slot loaded
into the copy call. This is a diagnostic for this exact archived build.

| Failed service | Atomic accumulate | Atomic self-cycle | Copy accumulate | Copy self-cycle |
| --- | ---: | ---: | ---: | ---: |
| HSANEW | 0 | 8 | 0 | 8 |
| HSACOPY | 113 | 16 | 24 | 8 |
| HSASLICE | 0 | 0 | 0 | 24 |
| HSACAT | 0 | 0 | 8 | 24 |
| HSAPUSHMANY | 10 | 2 | 0 | 0 |
| HSAPOPMANY | 13 | 6 | 0 | 0 |

For adaptive atomic accumulation, 30 failures are at HSACOPY of the
popped suffix and six are at HSAPOPMANY. The original parent retains
capacity, the new suffix has capacity equal to its count, and the
following copy preserves that capacity. All three parents can therefore
overlap in lifetime. The service is identified. Within-service failure
causes (extent shape, handle exhaustion or residency) require additional
evidence. Static reclamation was disabled. In self-cycle the suffix
is partial, so using the full parent length as a forecast can overstate
demand. Leave that case on the current default for the first VM trial.

## Proposed rule for a research variant

Use the current adaptive order for unknown demand. For a growable,
adaptive array that needs relocation, consider a compiler prediction
k = 1 for a full pop, or k = 2 for a full pop followed by an independent
copy of the entire suffix. Require evidence from data flow, including
destination identity through loop arguments, a full-length count,
an exit leading to that use, and no unmodelled escapes or intervening
allocation effects. For a constant count require a proven length,
such as a counted loop with an invariant batch size. If uncertain,
decline the prediction. Do not read a workload name or future trace.

Keep fixed policies, no-growth operations, fixed capacity, overflow
checks, validation, child ownership and trap ordering unchanged.
Use the existing distinct clamped capacities in descending order.
For each candidate C, simulate first-fit allocation of C + 4 words
while the old extent is live. Skip a logical failure. Release and
coalesce the old extent in the simulated free list only. Let A and B
be the two largest resulting free extents in words, with zeros for
missing extents. Define

    limit(1) = A
    limit(2) = max(A // 2, B)
    score(C) = min(C, limit(k) - 4)

The score estimates the largest populated length supported by C and
k equal result parents under this static logical layout. Negative
scores indicate even their headers do not fit. For two equal requests
of W words, either one extent holds 2W or two extents each hold W.
Both conditions suffice with first fit. In the former case the first
request either leaves W there or leaves that extent untouched. In
the latter case at least one suitable extent survives. This proves
the formula for equal consecutive allocations given that free list.
Intervening releases, allocations, frames and handle limits can change
actual feasibility. No storage is reserved for predicted operations.

Try candidates in descending score, breaking ties by original order.
Retain every immediate candidate even if the forecast fails. For each
attempt use the existing TryRelocateForGrowth and PrepareBulkGrowth
exactly once, stopping at first success. PrepareBulkGrowth can commit
writes, so never call it for scoring. A stage or append frame rejection
continues to the next candidate. An exhausted list preserves the existing
trap. Separate forecast reorderings from actual fallback metrics.
If scoring is unavailable, use the original order. An implementation
can scan free extents with a virtual split and coalescence for each of
at most three candidates, O(number of free extents) time with constant
extra space. The Python reference copies and sorts for clarity.
The unchanged geometric lower bound preserves the existing growth
bound for successful append-only runs up to saturation. No guarantee
of complete-program success follows from a local choice.

Example with 100 current slots, 110 required and 604 contiguous free
words after the old 104-word parent, with no other extents. First fit
leaves the old 104-word hole plus a tail of 300, 400 or 450 words for
C = 300, 200 or 150. For k = 2 the scores are 146, 196 and 150.
Choose 200. With 190 populated slots two 194-word result parents
then fit in the 400-word tail. The 300-slot choice cannot fit both.

## Offline exploratory study

The script models an initially empty four-word parent at address zero,
a free tail, first-fit growth and coalescence. It appends equal batches,
then allocates zero, one or two full-length parents with live overlap.
Every policy sees identical budgets. It models logical allocation only.
It omits VM limits, heap neighbors, stack, handles, child objects, frame
residency, compiler effects, timing and partial pops. A failed allocation
ends the case. Compare both predictors on every continuation including
deliberately mismatched predictions. No future batch count enters grow.

Batch sizes 7, 31, 80, 127 and round counts 5, 9, 13, 17, 23, 29 give
1,956 budgets per continuation across the grid defined in the script.
7,290 small ordered three-extent checks matched first-fit pair feasibility.
Gains and losses count cases where exactly one policy succeeded.

| Later parents | Predictor | Current halts | Proposed halts | Gains | Losses | Extra moves on shared halts |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 0 | 1 | 1119 | 1010 | 0 | 109 | 0 |
| 0 | 2 | 1119 | 1013 | 27 | 133 | 133 |
| 1 | 1 | 862 | 907 | 45 | 0 | 0 |
| 1 | 2 | 862 | 969 | 110 | 3 | 71 |
| 2 | 1 | 275 | 393 | 118 | 0 | 0 |
| 2 | 2 | 275 | 519 | 244 | 0 | 0 |

These are exploratory synthetic counts. Choice of grid affects them.
The script supplies a forecast externally. Compiler recognition remains
unimplemented. No measured VM change or universal improvement is claimed.

## Next controlled VM experiment

1. Capture read-only snapshots for actual service failures, including
   requested words, free words, largest extents, handle availability,
   required cold pages and free frames. Identify the first failed check.
2. Test current versus reordered adaptive in an opt-in research harness.
   Keep the guest ABI stable by using a research-only per-image call-site
   table bound to image identity and PC. Compare to fixed factors and copy.
   Evaluate suffix-copy elimination separately and in combination only
   when ownership, lifetime, observable identity and failure semantics
   permit it. Preserve explicit independent-copy contracts.
3. Freeze D2E budgets for paired comparisons. Add a separate held-out
   matrix of batch sizes 11, 53, 162, 257 and 6, 14, 21, 32 rounds,
   varying batches, partial pops, push-only loops and fragmented layouts.
   Include sparse/dense children, duplicate handles and self-append.
   Derive common extra grids from frozen baseline controls before running
   contenders. Keep all traps and report regressions separately by axis.
4. Require interpreter agreement on completion, exact heap teardown,
   unchanged fixed and unknown-demand paths, no partial writes on failed
   calls, matching profiled/plain outcomes and reconciled counters.
   Measure moves, scan cost, peak words, working frames and paired
   completion changes. Investigate every lost completion before adoption.
   Defer physical scoring until residency evidence supports a rule.
