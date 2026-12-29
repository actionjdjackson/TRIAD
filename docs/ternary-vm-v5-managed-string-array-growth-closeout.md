# C4J-D7C closeout — managed string-array growth and bulk mutation

## Decision

Close D7C-2B and its parent D7C at H1 for the opt-in expanded v5 scope.
Keep default behavior unchanged. The next item in the
[D7A plan](ternary-vm-v5-managed-string-array-compiler-audit.md) is
D7D, explicit shallow and deep array copies. D7E covers last-use
reclamation and D7F covers cross-layer verification. D7, C4J and M1D
remain open. No repository tag is asserted here.

## Scope and evidence

- [D7C-1](ternary-vm-v5-managed-string-array-growth-compiler.md) and
  [D7C-2A](ternary-vm-v5-managed-string-array-source-growth.md)
  cover typed string growth, ownership and opt-in scalar source operations.
- [D7C-2B-1](ternary-vm-v5-managed-string-array-bulk-compiler.md)
  covers concat/slice and the restricted checked length subtraction.
  The proof does not admit arbitrary wide arithmetic or loop counts.
- [Bulk source lowering](ternary-vm-v5-managed-string-array-bulk-source.md)
  covers opt-in push(array) and pop(count), including evaluation order,
  self-append and captured receivers. The existing copy path remains available.
- [Bulk results](ternary-vm-v5-managed-string-array-bulk-results.md),
  [pressure results](ternary-vm-v5-managed-string-array-bulk-pressure-results.md)
  and [failure attribution](ternary-vm-v5-managed-string-array-pressure-attribution-results.md)
  document the measured trade-offs. Earlier regression gates were reported
  by the author. The H1 archive contains experiment evidence and does not
  independently establish full-suite test totals.

## H1 measured results, 2026-12-21

The author ran the [exact first-growth experiment](ternary-vm-v5-managed-string-array-exact-first-growth.md).
Archived HEAD was d8bce148ebab91526d4019814de558219770a404 with tracked changes.
Private archive TRIAD-H1-20261221-181615.zip SHA-256
6b6838223132835676e58167a5788ed6012073d9b7efe8a85462e73798af0d72.
Tracked source.diff SHA-256
6ab06a8e77b26bf88460ecbfe68ce2ede8688d437b227f435bc9fb90b40c5140.

ZIP integrity passed. Repeating the pressure and H1 audits against the
pinned D2G archive reproduced the parsed summary and all three CSVs byte for
byte. All 696 baseline probe records matched. The
51 additional pairs cover adaptive atomic accumulation only, with 20
equal batches of 64 or 243 elements and mixed or sparse strings.
The harness supplied a one-shot first-growth target of 1280 or 4860.
The source, guest image, copy behavior and matched budgets were unchanged.

| Axis | Pairs | Baseline halted | H1 halted | Gained | Lost | Both trapped |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Roomy | 4 | 4 | 4 | 0 | 0 | 0 |
| Logical | 22 | 2 | 18 | 16 | 0 | 4 |
| Physical | 21 | 9 | 17 | 8 | 0 | 4 |
| Combined | 4 | 0 | 4 | 4 | 0 | 0 |
| Total | 51 | 15 | 43 | 28 | 0 | 8 |

The calibrated D2G replay matched all 22 logical outcomes, including
phase, requested words, free words and largest extent for the four
remaining failures. Of the 28 gains, nine followed fragmentation, eleven
followed insufficient total words and eight followed frame shortages.
All eight remaining failures occurred while copying the suffix. Four
logical probes previously failed at the pop from fragmentation and now
lack total words at the copy. Four physical probes lack frames.
All 51 trials accepted the target. Rejection fallback was unexercised
in this matrix. Profiled and plain guest outcomes agreed.

| Roomy case | Logical peak words, baseline to H1 | Working frames, baseline to H1 |
| --- | ---: | ---: |
| Mixed 64 | 4775 to 4327 | 9 to 7 |
| Sparse 64 | 4450 to 4002 | 9 to 7 |
| Mixed 243 | 18021 to 16320 | 27 to 24 |
| Sparse 243 | 16801 to 15100 | 23 to 22 |

Roomy runs reduced relocations from four to one with equal guest steps.
All 15 pairs completing on both sides used one to three fewer peak
working frames with H1. A trapped run may stop before reaching the peak
of a completed run. Compare those outcomes separately.

## Limits and deferred work

The replay used calibrated layouts and the same budgets. Generalization
to other workloads and host timing remains unmeasured. The research
harness knows the final length. Production inference would require
proofs for count, capacity observability and allocation failure timing.
Keep inference, H2/H3 ownership-transfer experiments and additional
policy tuning in the optimization backlog outside D7C. Preserve explicit
copy semantics. No default compiler, VM or guest ABI change is made here.
