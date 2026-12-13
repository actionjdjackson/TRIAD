# Phase 3E.7D — Comparative VM research suite

Requires Python 3.9+, Git and .NET 10 SDK. This section preserves the Phase 3E.7D protocol; current defaults and verification are in the Phase 4E sections below.
No third-party Python packages are needed. Run from the repository root:

```sh
python3 -m unittest discover -s scripts -p 'test_benchmark_triad.py' -v
python3 scripts/benchmark-triad.py --allocator original --workload buffer-copy-stress --warmup 2 --trials 5 --output /tmp/triad-smoke
python3 scripts/benchmark-triad.py --allocator original --warmup 15 --trials 20 --output /tmp/triad-phase3E7D
```

Each output directory must not exist. The default is a timestamped directory
under `benchmarks/`. Prefer a clean committed checkout and an output directory
outside the repository. Do not commit generated binaries or machine-local logs.
The suite records the Git revision, dirty status, tracked diff, untracked file
names, source/image/suite hashes, SDK information, runtime report and relevant
runtime environment overrides. Untracked source contents are not archived;
a clean commit is required for reliable reconstruction. Review logs and diffs
before sharing them. Record CPU model, power mode and thermal conditions separately.

The seven existing workloads run under `--reuse-reference-slots`,
`--compact-text`, and `--compact-buffer`. A single Release build is reused;
each image is compiled once and profiled once, then benchmarked in a fresh
process per runtime configuration. Timing is unprofiled by default. The
architectural counters are shared across runtime configurations of an image;
the runtime-specific timing runs must match that profile's result, output hash,
step count and heap diagnostics. `--tiered both` adds a second timing run per
image with `DOTNET_TieredCompilation=0`; default explicitly enables tiering.
Other runtime overrides are inherited and recorded. `--compare-profile` adds
alternating profiled/unprofiled timing trials. `--reverse` reverses compiler
mode order to investigate order effects. Repeat `--workload` or `--mode` to
select subsets. The historical original-only matrix has 21 configurations; both tiers give 42. Current default allocator selection doubles these counts.
Defaults: 15 warmups, 20 measured trials per timing mode, 30 million VM steps,
5 million TIR steps. Use `--help` for options.

## Evidence and failure handling

Each profiled run must halt with the known workload result, have no fetch/decode
faults, reconcile instruction, branch, monitor, memory and routing counts,
and finish with no unpinned live heap words. Exact guest stdout is compared
across compiler modes. Host benchmark trials must pass the C# runner's internal
state equivalence checks, and their reported SHA-256, steps, result and heap
must match the separate profiled run. Trial counts and reported summary
statistics are independently validated. Different executable layouts are not
expected to have identical final RAM, instruction counts or fragmentation.

Outputs: `environment.json`, `source.diff`, `images/`, `build/`, `logs/`
(raw stdout, stderr and command arguments), `results.json`, `summary.csv`,
`trials.csv`, `report.md`, `status.json`. Reports are updated after each
validated configuration. A failure exits nonzero and preserves completed
results and raw logs; `status.json` explicitly distinguishes partial from
complete experiments. CSV contains every measured trial, not warmups.
JSON includes full architectural opcode/selector/allocator counters. Reports
compare unprofiled runs against paired references when available.

Drift warnings compare the median of the first and last halves of each timing
series (absolute change >10%, middle sample omitted for odd counts). No trial
is dropped. Warnings are diagnostic, not proof of JIT stability. P95 uses the
nearest-rank definition. Timing/GC/managed bytes are host measures, not native
ternary processor cycle, energy or area estimates. Logical memory transfers
include fetches; data-only transfers exclude them. Monitor subsets are not
added again. For historical comparisons retain output directories separately
and compare matching workload, mode, tiering and host settings; automatic
historical diffing is deferred. The suite does not change VM semantics.

## Phase 4E.1 — Allocator matrix and metadata capture (schema 2)

Requires Phase 4D.3. The default now runs both allocator implementations:
7 workloads × 3 compiler modes × 2 allocators = 42 configurations at one
runtime tier (84 with both tiers). Use `--allocator original` for the old
21-configuration scope or `--allocator packed` for packed-only measurements.
`--reverse` reverses both compiler-mode and allocator order. Each of the 21
images is still compiled just once; one architectural profile per allocator
and image is reused for all selected timing tiers. The packed flag is passed
to both profile and benchmark commands, and their selection marker is checked.
Raw profile and timing log names include the allocator, so no log is overwritten.

```sh
python3 -m unittest discover -s scripts -p 'test_benchmark_triad.py' -v
python3 scripts/benchmark-triad.py --workload buffer-copy-stress --mode compact-buffer --allocator both --warmup 2 --trials 5 --output /tmp/triad-phase4E1-smoke
```

`results.json` stores `allocator` and `profile.metadata` (null for original;
otherwise memory, algorithm, operations, alu and aluOperations). `summary.csv`
includes allocator, metadataAvailable, all aggregate metadata counters,
metadataTransfers and combinedTransfers. Unavailable values are empty, not
zero. `trials.csv` identifies the allocator. `metadata-operations.csv` contains
one row per operation per packed configuration, with calls, reads, writes and
all 15 ALU counters. When both tiers are selected, the same architectural
profile is repeated per tier; do not sum those duplicated measurements.
Reports compare compiler modes within each allocator and timing tier.
Combined transfers are guest RAM plus protected metadata, not cycle estimates.

Phase 4E.1 checks the report schema, selection markers, and the previous
profile/host and cross-mode output contracts. Phase 4E.2 adds full
cross-allocator guest-profile equivalence and metadata reconciliation checks (see below).
The Python tests use recorded aggregate counters and synthetic per-operation
ALU fixtures, with a mocked command runner for orchestration; actual VM
execution is a separate smoke test. Do not treat mocked tests as hardware or
VM measurements. Preserve the Phase 3E.7D baseline separately. Run the full
42-configuration experiment after validating Phase 4E.2.

## Phase 4E.2 — Automated verification

The runner checks each packed profile before timing it: primary read/write categories and exclusive operation totals, shift and clear subsets, initialization, descriptor occupancy/alignment and split/merge balance, heap bounds, guest allocator call counts, unused/read-only operations, and all 15 ALU operation totals. These checks describe the current dense-table allocator and should be revisited when its representation changes. Conventional metadata remains unmeasured.

When both allocators are selected, all parsed guest profile fields (including heap diagnostics, opcode and selector groups, result and output hash) must match for the same image. This is report equivalence, not a comparison of raw RAM or registers; the VM integration tests cover deeper state comparisons. Timings and allocator-specific metadata are excluded from pair equality. Existing cross-compiler output checks and within-configuration host checks remain in force.

`verification.json` records each metadata validation and each same-image allocator pair once, independent of the number of timing tiers. A single-allocator run has no pair records. Failures return nonzero, retain raw logs and completed results, and record the error in `status.json` and `verification.json`. The environment schema version is now 3; timing and CSV columns are unchanged. Verification tests use recorded buffer-copy counters and deliberately corrupted reports; mocked orchestration is not a live VM experiment.

## Phase 4E.3–4 — Permanent baseline and research report

The completed experiment used clean revision `43175b62f8977185ebb74cf9c4fdb1815194d242`, enabled JIT tiering, 15 warmups and 20 measured trials per configuration. Reproduce in a fresh directory from that exact revision:

```sh
python3 scripts/benchmark-triad.py --allocator both --tiered enabled \
  --warmup 15 --trials 20 --output /tmp/triad-phase4E3-reproduction
```

The baseline contains 42 configurations, 840 measured timing samples and 42 separate architectural profiles. The official verification records report 21 passed packed validations, 21 original metadata records marked unmeasured, and 21 passed same-image pairs. See [research results](research-results.md) and [technical report TR-2026-01](../TRIAD_Phase4E_Technical_Research_Report.pdf). Retain `environment.json`, `verification.json`, `status.json`, `results.json`, CSVs, raw logs and source/image hashes with the experiment. Host timing drift was observed in two buffer-traversal configurations; retain the samples and replicate before making strong timing claims. Python's reported x86-64 environment differs from the ARM64 .NET runtime report; the cause was not established. No hardware cycle, area or energy result is implied.

For Phase 4F, compare each isolated optimization against this immutable baseline with matching workload, compiler mode, allocator, runtime settings and image/source provenance. If metadata representation changes, revise reconciliation equations explicitly rather than disabling them. Preserve separate output directories and disclose any measurement-schema changes.
