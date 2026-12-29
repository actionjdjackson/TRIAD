# D7C-2B-2H1 — exact first growth

Question: Does sizing the first adaptive bulk growth for a known final
length improve complete program outcomes on the frozen D2G budgets?

The opt-in pressure-h1 harness runs the original 696 probes and compares
their full parsed records, controls and grids to the pinned D2G ZIP.
It additionally repeats all 51 adaptive atomic accumulate probes with
a fresh per-machine host hint. Both variants use the identical image,
padded where needed. The runner already checks one push-many site and
one pop-many site. The generated source has 20 pushes of an unchanged
batch, then a full pop and copy. The harness supplies 20n (1280 or
4860). This is an experiment with known workload information. No
compiler inference, guest ABI change or copy removal is included.

The first eligible push from zero capacity with the specified batch
tries the target ahead of the ordinary singleton candidate. Both use
the same validation, first-fit relocation, staging, append preflight,
rollback and child ownership code. A failed trial consumes no guest
identifier and continues with the ordinary candidate. The trial is
one-shot. Acceptance can change later placement, trap timing and
capacity observability. There is no rollback of a committed successful
push on a later trap. Production use requires separate semantic review.

Prediction from the calibrated D2G replay: 18/22 logical completions
versus 2/22 currently. Keep all discrepancies. Count gains and losses
independently on 21 physical and four combined probes. Require four
roomy controls to succeed. Keep all traps and compare failing service
phase, PC, steps, peak logical words and peak working frames. Validate
profile/plain agreement, source checks, return, successful teardown
and candidate accounting. Exact acceptance must commit a single
replacement of 4 + 20n words. A rejected trial must reproduce the
original terminal state. No host timing conclusions are supported.

Run from the repository root with an unmodified D2G archive.

```sh
python3 -B scripts/run_string_bulk_research.py --mode pressure-h1 \
  --attribution-baseline "$HOME/Downloads/TRIAD-pressure-attribution-20261221-180454.zip" \
  --out "$HOME/Downloads/TRIAD-H1-$(date +%Y%m%d-%H%M%S)"
```

The top-level summary describes the baseline. The h1 section reports
paired results. experiment/h1.jsonl contains raw trial records and
experiment/h1-pairs.csv the comparisons. The private ZIP contains the
tracked diff and machine details. Inspect before sharing.
