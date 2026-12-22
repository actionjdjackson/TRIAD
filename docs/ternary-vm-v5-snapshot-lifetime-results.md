# D7E-4D4B — Lifetime and repeated mutation results

Author-supplied lifetime.csv, 2026-12-22.
SHA-256: `ba142bc35c4a686a14472f974211dabb3046ddccf49300b75188846129357b0d`.

All 432 unique configurations were present. Independent CSV checks reproduced
program results, detachments, copy and snapshot counts, constructed slots,
allocation volumes and extent counts, and release balances. All 216 paired
representations had identical guest step counts.

For four writers, early source last use with last-use reclamation enabled
reduced detachments from four to three at every tested capacity, population
and write count. Without reclamation, early observation did not reduce
detachment counts. One, four and sixteen alternating writes per writer
produced the same detachment counts for a fixed lifetime configuration.

At capacity 725, four writers and sixteen writes per writer:

| Representation / lifetime | Peak logical words | Cumulative words |
| --- | ---: | ---: |
| Eager | 3655 | 3655 |
| Identity, reclamation disabled | 3665 | 3665 |
| Identity, late source, reclamation enabled | 1478 | 3665 |
| Identity, early source, reclamation enabled | 1476 | 2936 |

Early reclamation with identities reduced peak occupancy by 59.6% and
cumulative allocation by 19.7% relative to eager copying. These values
held for sparse and dense populations in this workload.

With early source and last-use reclamation enabled:

| Population | Eager reads | Identity reads | Eager writes | Identity writes | Eager frames | Identity frames |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Sparse | 13475 | 10743 | 1011 | 3121 | 8 | 5 |
| Dense | 46809 | 40493 | 5355 | 6744 | 9 | 6 |

The cumulative allocation model is 20 + (1 + d)(C + 4) for identities,
where d counts actual detachments and C is capacity. The workload uses
four snapshots and two fixed string literals. This is not a general
allocation formula for arbitrary programs.

These are architectural counters, not native processor cycles or host
execution timings. Writes include clearing operations. Repeated writes
alternate existing strings at slot zero; arbitrary mutation patterns and
memory pressure remain untested. The CSV audit does not independently
execute the VM or establish full-suite regression status.

Next: D7E-4D4C should compare failure points under bounded memory and
verify atomic failure, ownership preservation and successful retries.
No representation policy or ABI change is implied by these results.
