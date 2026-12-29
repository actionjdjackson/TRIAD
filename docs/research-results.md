# TRIAD research results — Phase 4E baseline

**Status:** completed software experiment, December 12, 2026 (December 13 UTC). See [TR-2026-01: Packed Ternary Heap Metadata — Architecture, Instrumentation and Empirical Evaluation](../TRIAD_Phase4E_Technical_Research_Report.pdf) for the formal author-review technical report. This summary is not a peer-reviewed publication or a physical hardware benchmark.

## Experimental design and provenance

- Revision: `43175b62f8977185ebb74cf9c4fdb1815194d242` (clean working tree at measurement).
- Environment schema 3; suite SHA-256: `437C18706B6CDA92D6ADC1A1499CB1C6FC01DF32A02514DBDAA1947298075C3F`.
- macOS 26.4.1, .NET SDK 10.0.404, ARM64 runtime 10.0.15, workstation GC. Python 3.12.8 reported x86_64; the reason for the Python/runtime architecture difference is unconfirmed.
- Seven workloads, three cumulative compiler modes (`--reuse-reference-slots`, `--compact-text`, `--compact-buffer`), two allocator implementations, enabled tiering, 15 warmups and 20 unprofiled measured trials per configuration.
- 42 configurations, 630 warmups, 840 timing samples and 42 separate architectural profiling runs. 21 compiler configurations share their images across allocators (some compiler modes produce identical images).
- TIR budget 5,000,000; VM step limit 30,000,000. Original-first allocator order, no reversed run.

The completion and verification records report 42 completed configurations, 21 same-image guest equivalence passes and 21 packed metadata reconciliation passes. The uploaded raw JSON was independently checked for matching guest profiles and image hashes, all 15 ALU sums and operation read/write sums. Original metadata is unmeasured (21 records), not zero. These checks do not compare raw RAM/register snapshots across allocators; separate integration tests address deeper equivalence.

## Complete packed-model architectural baseline

Guest transfers include instruction fetches; combined transfers add protected metadata reads and writes exactly once. All values count modeled word transfers, not latency or energy. Peak and reserved words refer only to metadata storage.

| Workload | Mode | Steps | Guest transfers | Metadata transfers | Combined | Peak words | Reserved words |
|---|---|---:|---:|---:|---:|---:|---:|
| reference-spill-reuse | paired | 335 | 901 | 12,696 | 13,597 | 25 | 11,191 |
| reference-spill-reuse | compact-text | 299 | 822 | 13,336 | 14,158 | 25 | 11,305 |
| reference-spill-reuse | compact-buffer | 299 | 822 | 13,336 | 14,158 | 25 | 11,305 |
| ownership-move | paired | 142 | 245 | 12,032 | 12,277 | 25 | 11,821 |
| ownership-move | compact-text | 129 | 212 | 12,144 | 12,356 | 25 | 11,869 |
| ownership-move | compact-buffer | 129 | 212 | 12,144 | 12,356 | 25 | 11,869 |
| ownership-edges | paired | 59,223 | 105,425 | 108,233 | 213,658 | 37 | 11,167 |
| ownership-edges | compact-text | 49,206 | 85,361 | 165,674 | 251,035 | 37 | 11,326 |
| ownership-edges | compact-buffer | 49,206 | 85,361 | 165,674 | 251,035 | 37 | 11,326 |
| last-use-stress | paired | 12,700,225 | 37,383,759 | 40,211,294 | 77,595,053 | 31 | 11,221 |
| last-use-stress | compact-text | 11,900,221 | 35,383,750 | 52,211,350 | 87,595,100 | 31 | 11,269 |
| last-use-stress | compact-buffer | 11,900,221 | 35,383,750 | 52,211,350 | 87,595,100 | 31 | 11,269 |
| buffer-traversal | paired | 23,622 | 34,910 | 18,879 | 53,789 | 22 | 11,623 |
| buffer-traversal | compact-text | 24,645 | 35,929 | 22,488 | 58,417 | 22 | 11,626 |
| buffer-traversal | compact-buffer | 18,226 | 29,252 | 15,446 | 44,698 | 22 | 11,767 |
| buffer-vector-add | paired | 50,057 | 72,643 | 46,634 | 119,277 | 28 | 10,984 |
| buffer-vector-add | compact-text | 53,126 | 75,700 | 61,307 | 137,007 | 28 | 10,981 |
| buffer-vector-add | compact-buffer | 33,869 | 55,669 | 26,330 | 81,999 | 28 | 11,404 |
| buffer-copy-stress | paired | 888,411 | 1,258,636 | 1,331,820 | 2,590,456 | 25 | 11,464 |
| buffer-copy-stress | compact-text | 896,411 | 1,263,631 | 1,393,837 | 2,657,468 | 25 | 11,452 |
| buffer-copy-stress | compact-buffer | 65,062 | 365,216 | 151,899 | 517,115 | 25 | 11,797 |

## Host timing baseline

Median and P95 in milliseconds, measured on the binary ARM64 host with profiling disabled. P95 uses nearest rank; allocated bytes are cumulative managed allocation volume per measured run, not peak resident memory. A dagger (†) indicates drift greater than 10% between the first- and last-half medians.

| Workload | Mode | Original median / P95 | Packed median / P95 | Packed/original median |
|---|---|---:|---:|---:|
| reference-spill-reuse | paired | 0.5185 / 0.5850 | 0.9381 / 1.0790 | 1.81× |
| reference-spill-reuse | compact-text | 0.5555 / 0.5966 | 1.1210 / 2.1187 | 2.02× |
| reference-spill-reuse | compact-buffer | 0.5831 / 0.6089 | 1.1508 / 1.7167 | 1.97× |
| ownership-move | paired | 0.2853 / 0.2939 | 0.3496 / 0.3867 | 1.23× |
| ownership-move | compact-text | 0.2823 / 0.2936 | 0.3857 / 0.4340 | 1.37× |
| ownership-move | compact-buffer | 0.2681 / 0.3069 | 0.3689 / 0.4239 | 1.38× |
| ownership-edges | paired | 8.9736 / 9.6384 | 17.9570 / 18.6487 | 2.00× |
| ownership-edges | compact-text | 8.9211 / 9.5131 | 23.7754 / 25.8446 | 2.67× |
| ownership-edges | compact-buffer | 8.9120 / 9.5782 | 23.1960 / 24.3110 | 2.60× |
| last-use-stress | paired | 2520.4879 / 2546.9924 | 5100.3648 / 5137.8247 | 2.02× |
| last-use-stress | compact-text | 2626.0126 / 2648.2557 | 6097.4320 / 6141.0677 | 2.32× |
| last-use-stress | compact-buffer | 2657.3093 / 2676.9087 | 6140.7239 / 6233.5388 | 2.31× |
| buffer-traversal | paired | 16.7312 / 17.0146 | 8.0965 / 8.6835 | 0.48× |
| buffer-traversal | compact-text | 18.5943 / 19.4552 † | 5.0596 / 5.6989 | 0.27× |
| buffer-traversal | compact-buffer | 12.7006 / 13.5946 | 14.9456 / 15.4842 † | 1.18× |
| buffer-vector-add | paired | 8.7630 / 9.3995 | 10.9388 / 11.5667 | 1.25× |
| buffer-vector-add | compact-text | 8.9070 / 9.4700 | 13.1041 / 13.7963 | 1.47× |
| buffer-vector-add | compact-buffer | 5.4759 / 5.9804 | 6.7191 / 7.2560 | 1.23× |
| buffer-copy-stress | paired | 169.6010 / 174.4746 | 277.3784 / 287.9141 | 1.64× |
| buffer-copy-stress | compact-text | 173.5673 / 178.2897 | 281.5293 / 288.9450 | 1.62× |
| buffer-copy-stress | compact-buffer | 11.4982 / 12.1007 | 20.8330 / 21.6674 | 1.81× |

## Principal findings

### Compact-buffer copy stress

Within the packed allocator, paired to compact-buffer compilation reduces guest steps from 888,411 to 65,062 (92.68%), metadata transfers from 1,331,820 to 151,899 (88.59%), and combined transfers from 2,590,456 to 517,115 (80.04%). Median simulator execution decreases from 277.3784 ms to 20.8330 ms (13.31× speedup). Bulk monitor services still perform payload work; a VM instruction is not a physical hardware cycle. These are within-allocator, workload-specific results, not a packed-versus-original speedup claim.

### Last-use stress

Compact references reduce guest transfers from 37,383,759 to 35,383,750 (5.35%) while increasing protected metadata transfers from 40,211,294 to 52,211,350 (29.84%). Combined traffic rises from 77,595,053 to 87,595,100 (12.89%). The extra retrieval work motivates optimization of the runtime and metadata access paths rather than assuming fewer guest instructions imply lower total cost.

### Metadata operations and capacity

- Last-use stress (paired): 300,000 shifted descriptors, 900,000 shift reads and 900,000 shift writes; size and diagnostics together account for 11,300,015 transfers.
- Last-use stress (compact-buffer): 300,000 shifted descriptors, 900,000 shift reads and 900,000 shift writes; size and diagnostics together account for 23,300,023 transfers.
- Peak active metadata reaches 37 words (seven descriptors plus 16 globals) at most in these workloads. Worst-case reservation is much larger; this observation does not establish a safe general capacity bound.
- Compact-buffer copy stress: 24,010 full descriptor decodes, 192,080 field extractions, 1,944,810 extracted trits, and 3,004 descriptor encodes. Size queries account for 13,004 decodes and 44,014 metadata reads.
- The original allocator's internal metadata work is not instrumented; do not compare combined packed traffic with original guest-only traffic as though both were complete costs.

## Optimization hypotheses

| Candidate | Predicted or required evidence |
|---|---|
| Reuse the descriptor returned by successful size lookup | Compact-buffer copy: 5,002 fewer full decodes, 15,006 fewer reads, 405,162 fewer extracted trits if exactly one redundant decode is removed per call. |
| Same optimization on compact last-use stress | 1,099,999 fewer decodes, 3,299,997 fewer reads, 89,099,919 fewer extracted trits under the same assumption. |
| Selective structural reads | Quantify reductions in word traffic and field routing while preserving validation and trap behavior. |
| Diagnostics and live-memory queries | Preserve accounting, protection and observable results while reducing repeated scans. |
| Initialization and descriptor movement | Preserve reset, inactive-slot, partition and merge invariants; explicitly update verification if layout changes. |
| Provisioning | Evaluate adversarial fragmentation and capacity bounds before reducing reservation. |

Predictions are not measured improvements. See [roadmap](roadmap.md) for the controlled experiment sequence.

## Threats to validity

The workloads are deterministic and limited in scope. Two traversal timing series exceed the drift threshold (original compact-text and packed compact-buffer); the apparent traversal speedups require replication, ideally with reversed ordering and controlled host load. Timing is not native ternary latency; trit routing and conversion counters overlap and must not be added as independent physical operations. Host allocation volume is not hardware storage. No device, circuit timing, energy, area, or external novelty claims are established. The full archive checksum and actual executable bytes were not independently checked in this documentation update.

## Reproduction and data retention

Use the baseline revision in a separate clean checkout with .NET 10, Git and Python. Do not overwrite the existing dataset.

```sh
git checkout 43175b62f8977185ebb74cf9c4fdb1815194d242
python3 -m unittest discover -s scripts -p 'test_benchmark_triad.py' -v
python3 scripts/benchmark-triad.py --allocator both --tiered enabled --warmup 15 --trials 20 --output /tmp/triad-phase4E3-reproduction
```

The [research suite](ternary-vm-research-suite.md) defines verification, output schema and failure handling. Preserve `environment.json`, `results.json`, `verification.json`, `status.json`, `summary.csv`, `trials.csv`, `metadata-operations.csv`, `report.md`, `source.diff`, images, build and logs in an archived experiment directory. Record SHA-256 checksums and retain all trials. Review local paths and sensitive information before sharing. Raw baseline artifacts are maintained separately from this source snapshot; this page does not imply they are checked into Git.

Related contracts: [guest work](ternary-vm-work-profiling.md), [metadata memory](ternary-packed-allocator-memory-profile.md), [algorithm profile](ternary-packed-allocator-algorithm-profile.md), [ALU profile](ternary-packed-allocator-alu-profile.md), [research questions](research-questions.md).

## Expanded v5 adaptive integer-array research (M1D C4G)

The [C4G integer-array report](ternary-vm-v5-adaptive-results.md) consolidates
the separate opt-in expanded v5 experiments A–D. It records 1,080 matched
fixed-factor outcome pairs, 434 matched successful pairs, and 8,820
unprofiled timing samples; it does not replace the Phase 4E baseline above.
The report links a machine-readable summary, a figure, and an independently
replayable archive audit.
