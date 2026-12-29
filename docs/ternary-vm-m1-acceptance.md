# M1 acceptance audit after M1J-F

The [M1A contract](ternary-vm-m1a/contract.md) remains the acceptance
authority. The Mac and Linux J-E reports support executable separation.
The M1J-F Mac arm64 Release run completes the M1 research checkpoint.

## Final verification

The author ran .NET SDK 10.0.404 on macOS. All 271 focused M1 tests
passed. The full solution included those tests and reported 2,438 passed,
one skipped and zero failures out of 2,439. The console summary did not
identify the skipped test. Both Python ownership tests and the C1, C2,
C3 and F guest checks passed. The instruction-limit trap was expected.

The [placement checks](ternary-vm-m1j-f.md) confirmed AccessDenied for
user requests to 4392 with either tested rights value, InvalidHandle
for 4393 without a placement and InvalidSystemCall for 4394 in all three
CLI modes. The kernel harness exercises successful placement and collection.

The final Mac archive TRIAD-M1J-F-results.zip has SHA-256
`3f512e53831515bf1df2c29a0689cdb57197986b05f2a7a6ebe3c09675c8a2a1`.
The test counts above come from the separate terminal log.

- All 128 differential samples across 16 combinations agreed with Linux
  on deterministic results. Profiled modeled metadata transfers were
  44 for budget, 691 for handle, 1,412 for shared and 2,506,921 for vector.
- All 77 fixtures and both execution trace summaries matched Linux.
  The 42 A4 configurations had zero deterministic baseline differences.
- Standalone and co-installed M1 manifests matched on the Mac at 203,071
  bytes each. Managed allocations per run matched within each mode.
  Median paired warm changes were −0.05% for host and −0.47% for modeled.
  Startup changed by +2.92%. No timing equivalence threshold was applied.
- All 24 capacity cases passed, including eight expected memory traps.
  The 32 supplemental child peak RSS readings were positive. Standalone
  and co-installed medians in MiB were 52.289 and 52.281 for host and
  60.227 and 60.219 for modeled. These are whole-process measurements.

The checkpoint covers the contract probes below. External simulator
validation remains separate.

## Evidence by contract stage

| Stage | Evidence | Assessment |
|---|---|---|
| B | LegacyMemoryAccessTests, 77 J-E CLI cases and all 42 A4 comparisons | Legacy execution, both allocators, negative cases and deterministic counters agree. The frozen workload corpus covers v2. |
| C | M1ContextMemoryTests, M1StackLoaderTests and M1AcceptanceAuditTests | Region boundary, final word, exact fit, unchanged guard, payload and ledgers after a denied extra page. The supplement executes the same image at both specified capacities. |
| D | M1LocalHandleTests and M1ModeledHandleTests | Generations 14,348,905 and 14,348,906, stale borrows, retirement and next-slot allocation. |
| D/E | M1BackingLifetimeTests, M1OwnershipTests and M1PagedOwnershipTests | Relocation, pins, duplicate child edges, cycle denial, overflow and rollback. |
| E/F | M1InstructionExecutionTests, M1ProcessorTests and M1OwnershipServiceTests | Final-word denial, independent private roots and isolation of local receipts. |
| G | M1ProcessorTests and M1ExecutionMapTests | Mode checks, invalid returns, one-use tickets, damaged frames, precise faults and recovery. |
| H | M1QuotaTests and M1AssignQuotaTests | Three-page assignment and redistribution pass. M1J-F covers delegated placement separately below. |
| I | M1SharedBufferTests, M1SharedServiceTests and M1AcceptanceAuditTests | Two pages, third unrelated root, revoke and regrant, either exit order, one final reclaim and surviving reader. |
| J | M1DifferentialMeasurementTests and J-E | Four configurations agree on the vector and supplemental traces. The vector performs 81,925 steps and returns 67,100,672. See the P5 limitations below. |

The eight supplemental cases were exercised directly against the Linux
Release M1 assemblies. The final Mac run included these cases.
This table maps evidence to the discriminating probes. It does not
establish correctness for arbitrary programs.

## Historical J-E P5 results

The Mac arm64 .NET SDK 10.0.404 archive contains 32 timing rows over
eight alternating rounds, two installations and two metadata modes.
Recomputation from raw samples reproduces the reported medians and
drift. All 77 fixture records and 42 A4 rows match Linux byte for byte.
The deterministic A4 columns match the frozen baseline. Historical
timing and profiling settings are excluded.

The Mac manifest gives identical hashes for all six M1 publish files
alone and alongside the optional runner, totaling 200,511 bytes per
installation. The optional Mac publish directory adds 1,213,204 bytes.
These are within-platform comparisons. Linux and Mac use different SDK
builds. The summary records 105 loop methods and 194 ownership methods.
The managed module lists and profiled outputs match Linux. The exchange
ZIP contains trace summaries and manifests, not the raw Mac JIT files
or executable bytes.

| Mac metric | Alone | Co-installed |
|---|---:|---:|
| Median fresh help process (ms) | 30.347 | 30.979 |
| Median host warm call (ms) | 2.959 | 2.967 |
| Median modeled warm call (ms) | 27.571 | 27.512 |
| Managed bytes per host call | 29,848 | 29,848 |
| Managed bytes per modeled call | 5,359,980 | 5,359,980 |

The median within-round changes were +0.52% for warm host calls and
−1.26% for warm modeled calls. The modeled whole-process change was
+2.30% with −3.21% drift in the paired series. Startup observations
appear twice per round per installation. Linux repeats also showed
variable timing. No timing equivalence threshold was approved.
The structural evidence supports separation. Timing does not prove
zero cost. All original Mac peakBytes readings were zero and are
unavailable. Never count them as zero memory use.

## Reproduce the supplement

Use the trusted original local J-E output directory with the published
binaries and driver still present. The exchange ZIP alone is insufficient.
Run from the repository root on macOS or Linux.

```sh
dotnet test TRIAD.slnx -c Release &&
python3 -B verification/m1j-e/supplement.py --results "$HOME/Downloads/TRIAD-M1J-E-results"
```

The supplement runs 24 CLI checks against the two published M1 trees.
It includes both 531,441 and 1,062,882 installed words, both metadata
modes, exact-fit stack growth and a further page request. A second
batch repeats the warm driver with a fresh child per sample and reads
the individual child peak RSS via wait4. Darwin reports bytes, Linux
reports KiB. This is the peak for the whole driver process including
runtime overhead. It is separate from modeled words and managed
allocations. The JSON records a new run and cannot reconstruct missing
historical values. The original archive remains unchanged.

## Supplemental evidence and placement

The subsequent Mac supplement passed all 24 capacity checks. Across eight
rounds, median child peak RSS in MiB was 52.383 standalone and 52.359
co-installed for host execution, and 60.281 and 60.453 for modeled execution.
All 32 OS samples were positive. Within each mode the managed allocation
counts agreed with the earlier run. These measurements apply to J-E.

The original audit identified a P3 gap. AssignQuota changes limits and
RequestPages maps the caller's own pages. Neither allocated on behalf
of a subordinate. [M1J-F](ternary-vm-m1j-f.md) implements the separately
approved placement and collection services. M1PlacementTests exercises
the two roles with encoded instructions. The final run above repeated
the Release suite and compatibility checks with that implementation.
