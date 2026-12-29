# M1C-C3: Differential stress verification

Hypothesis: the integrated memory subsystem agrees with an independent sparse
word dictionary model under mixed operations and physical exhaustion, with no
frame aliases or leaks. No production changes or performance claims.

Routine: 20,000 randomized operations (seed 12345). Stress: four seeds
(17, 729, 2026, 531441), 250,000 operations each, plus setup and audits.
Each run starts with 1,024 mapped pages and 729 resident frames and explicitly
attempts an exhausted write. Candidate pages include a contiguous region,
random pages throughout the address space, and the final logical page.
Counters are checked after every randomized operation; periodic audits check
all mapped pages, written values, boundary words and unique frame ownership.
Failure context includes seed and step for randomized operations. Random replay
assumes the same .NET runtime. The model uses no production translation helpers.

Run the routine and stress tests with the FullyQualifiedName filter
ExpandedVmMemoryStressTests; exclude TestCategory=MemoryStress for routine-only
runs. Record SDK version, source revision, test output and any failures.
The workload is correctness evidence, not a native hardware benchmark.
