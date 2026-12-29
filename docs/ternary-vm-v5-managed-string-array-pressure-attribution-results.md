# D7C-2B-2G — failure attribution and logical replay

The author ran the standard attribution matrix on 2026-12-21.
Archived HEAD was d8bce148ebab91526d4019814de558219770a404.
The tracked source diff SHA-256 was
d1527a8cc03f2b8a9404ba25e0531acc016935b9327d91f8136fb594b7915019.
The D2G ZIP SHA-256 was
06b679579baada8f0e2452190331804dbd699297bdca195653bcc9ec9fec8632.
The offline script pins both archives, checks ZIP integrity for D2G,
recomputes its pressure and attribution audits and compares all three
generated CSVs and the summary. All 696 attempts matched the frozen
D2E standard baseline after removing the additional failure field.
432 halted and 264 trapped. These are paired repeats of the same grid.

| First failed check | All traps | Adaptive accumulate pop | Adaptive accumulate copy |
| --- | ---: | ---: | ---: |
| Total logical words | 100 | 0 | 11 |
| Contiguous extent | 60 | 4 | 9 |
| Physical frames | 104 | 2 | 10 |
| Identifiers | 0 | 0 | 0 |

Within adaptive atomic accumulation the logical axis accounted for
13 fragmentation and seven word failures. Four combined probes failed
the word check. All 12 physical-only failures lacked frames. Other
resources may also be limiting after the first failed check is removed.
For mixed size 243 under 28 pages, the copy needed 4,864 words.
7,255 were free, with a largest extent of 4,080. Under 26 working
frames on the separate physical axis the copy needed seven cold frames
and six were free. On the entire constrained accumulation grid, 1.5x
completed eight fragmentation and two frame cases that adaptive lost,
while adaptive completed one case that 1.5x lost.

## Reproduction

Run from the repository root with the original, unmodified ZIP files.

```sh
python3 -B scripts/replay_bulk_pressure.py \
  ~/Downloads/TRIAD-pressure-attribution-20261221-180454.zip \
  ~/Downloads/TRIAD-string-bulk-pressure-standard-20261221-174550.zip
```

## Exploratory model

Assume a contiguous persistent prefix plus an empty four-word parent.
Calibrate prefix size from the adaptive failed pop in each pattern and
size group by subtracting 4 + 27n from terminal live words. Mixed and
sparse prefixes are 475 and 150 words at size 64, 1728 and 508 at 243.
Simulate 20 identical pushes using first fit, allocating replacements
before coalescing the freed parent. Then allocate a full suffix and an
equal-capacity copy. The script checks outcome, committed relocation
count and replacement word volume for all 88 atomic logical accumulation
records. On traps it also checks phase, request, free total and largest
extent. All matched. Four calibration cases are included in these 88.
This fit does not uniquely reconstruct the original heap.

| Policy | Logical completions / 22 | Evidence |
| --- | ---: | --- |
| 1.5x | 10 | VM and replay |
| 2x | 2 | VM and replay |
| 3x | 2 | VM and replay |
| Current adaptive | 2 | VM and replay |
| D2F pair score | 2 | Replay |
| Exact first growth to 20n | 18 | Replay |
| Current adaptive with suffix ownership transfer | 18 | Replay |
| Exact first growth and transfer | 22 | Replay |

The pair score evaluates immediate post-relocation geometry. Later
growth changes that geometry. Its positive synthetic results do not
carry over to this grid. Exact growth sets capacity on first push,
preserving the old empty parent during relocation. Transfer omits the
second result allocation. Both are hypothetical interventions. These
counts concern allocation feasibility alone. No physical demand, guest
execution, ownership proof, elapsed time or compiler inference is modeled.
Do not pool them with D2E VM measurements.

## Proposed D2H trial

Freeze original budgets and run the four combinations of adaptive
versus proven final capacity and ordinary copy versus ownership transfer.
Start with exact first growth alone to isolate its effect. Keep the
same source, arithmetic checks, signed policy, reference counts, and
explicit copy behavior. Only consider an exact capacity when the final
count is proven, capacity is unobservable or equivalent, and an earlier
allocation cannot introduce an impermissible observable failure. Keep
normal preflight and fall back to current candidates if the speculative
request fails before commit. Treat changes to trap timing as evidence.
Transfer requires a separate proof of unique, dead, fresh suffix ownership
and equivalent cleanup on every path. Preserve explicit independent copies.
Test unknown sizes, early exits, partial pops, aliasing and cycles as
negative controls. Report physical and logical results separately.
