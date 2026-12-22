# D7E-4D4C — Logical snapshot pressure results

The supplied pressure.csv contains 60 unique configurations. Independent
reconstruction of the five budgets for each capacity, density and
representation matched all snapshot, store and retry outcomes.

| Capacity | COW snapshot (lowest tested success) | Eager snapshot boundary | Shared COW store boundary |
| ---: | ---: | ---: | ---: |
| 6 | 24 | 30 | 34 |
| 100 | 118 | 218 | 222 |
| 725 | 743 | 1468 | 1472 |

For backing size B = C + 4 and two five-word strings, the predicted
logical budgets are 14 + B, 10 + 2B and 14 + 2B respectively.
The COW snapshot minimum was not bracketed from below in this experiment.
The other two thresholds were bracketed by a failing budget one word lower.
Both tested densities yielded identical logical-budget outcomes.

Of 30 eager cases, 12 snapshot creations failed and 18 succeeded with
successful stores. All 30 identity snapshots succeeded; six shared stores
succeeded and 24 failed. All 24 failed stores were successfully retried
after releasing the competing snapshot. The test asserts preservation of
backing identity, reference counts and contents after failure, allocation
invariants, and final reclamation before writing each report row.

The report does not separately record those invariant assertions or test
runner exit status. This review verifies CSV outcomes, not an independent
execution of the .NET suite. Physical frame pressure, fragmentation,
identifier exhaustion and guest-visible failure timing remain untested.
Do not change compiler defaults on the basis of these results alone:
allocation failure can occur at different operations in the two modes.

Report SHA-256: `7bc0b2796b9e238b134fedbe6edea9eb2d808d4438ca127c35e45cb35d7f512c`.
