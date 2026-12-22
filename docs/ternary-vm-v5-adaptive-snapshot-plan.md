# D7E-4D4 — Adaptive snapshot policy: proposed experiment

Do not change compiler defaults or add selectors in this checkpoint.

## D4A: extend the existing workload generator

Use capacities 6, 100, 725; populated counts 1, ceil(C/4), ceil(C/2), C
(deduplicate); writers 0 through 4; batch 1 and 4; last-use off/on.
Retain the original D3 workloads as controls. Keep the original source live
for this first stage. Verify results against the interpreter, check ownership
and exit invariants, and compare observer-on/off guest steps and results.
Measure protected reads/writes, cumulative and peak logical words, frames,
construction counts and detachments. Use the D3 paired timing protocol on
selected crossover cases, including one and three writers. Retain all samples.

## D4B: lifetime and repeated writes

Separate source death before snapshot mutation from source death after it.
Vary writes per writer (1, 2, 8) and distinguish changed-value writes from
same-value stores. Check that a unique backing does not detach again.
Use deterministic workloads and record distinct writers separately from writes.

## D4C: constrained memory

Sweep frame budgets around observed peaks. Compare failure operation, trap,
transactional rollback and surviving aliases. Do not treat matching successful
outputs as sufficient equivalence when one representation traps earlier.

## Candidate model

For the original four-snapshot workload with source live, capacity C and k
writers, eager allocation volume is 10 + 5(C+4); identity volume is
20 + (1+k)(C+4). Identity saves (4-k)(C+4)-10 words. This is a volume model,
not a timing model. Use measured protected read/write components separately;
fit host-time coefficients only as a secondary model. Hold out complete
capacity/density/lifetime groups for evaluation rather than random rounds.
Compare always-eager, always-identity and candidate policy on held-out groups.
A policy must preserve alias topology and observable semantics, including the
specified allocation-failure contract. Unknown mutation behavior should not
trigger a default change before these checks. Mixed representation feasibility
and compiler proof obligations require source audit before implementation.
