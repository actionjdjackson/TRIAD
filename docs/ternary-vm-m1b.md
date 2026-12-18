# M1B · Legacy payload access

Verified on 18 December 2026 against the 5e52165 legacy baseline with the M1A v1 documentation freeze. Hypothesis recorded in M1A before the refactor. Indirection may affect host time, while guest execution, budgets, traps, ownership and all existing counter definitions must remain identical. No speedup is assumed. This stage retains the 4,096-word machine, v1–4 formats, writable code in unmanaged mode, existing heap permissions and both allocators. It adds no v5 support.

## B1 · Enforcement map

LegacyVmMemory owns the only guest payload array. No mutable view leaves it. The instruction dispatcher selects traps and commits register and PC changes only after a successful operation. A failed internal range precondition indicates a programming error. Guest rejection remains the responsibility of the corresponding VM path.

| M1A path | Enforcement and accounting |
|---|---|
| Assembler, backend, image codec and instruction codec | Existing image and frame bounds remain unchanged. The validated image is copied at construction, outside guest traffic. |
| Fetch, PC and branches | Step charges an attempt first. TryFetch and branch validation share IsCode. A failed fetch adds a fault without a read. A decode failure still counts the fetch. |
| Guest LD and ST | Checked wide addition in the machine, then GuestAllowed before narrowing. A managed heap lookup occurs only between image and stack. Managed image writes fail. Unmanaged heap writes prevent later heap activation. |
| Stack growth and spills | TryAdjustStack checks the image or heap floor. TryStackSpan checks the whole slot before a load, store, single-reference move or ownership pair update. Monitor slot operations remain monitor traffic. |
| Original and packed heap | Existing live-word, live-span, size and generation checks are authoritative. No extra allocator lookup is performed for instrumentation. The separate protected packed metadata array is outside guest RAM and stays in its allocator. |
| Monitor, typed entry and raw text | ValidHeapSpan or validated allocation extent precedes header and payload access. TryReserveLegacy checks the unmanaged destination. Typed parsing and status codes remain in the machine. |
| UTF-9T traversal | TextPayload exposes a checked read-only view. CountTextRead charges the words actually visited by the existing traversal, including rereads. |
| Compact buffers and nested text | The machine validates type, complete extent, index and ownership before using MonitorRead or MonitorWrite. CopyPayload checks source and destination before overlap-safe copying. WritePayload checks the entire entry payload. |
| Initialization and reclamation | InitializeWords and ReclaimWords operate on a validated allocation or the exact just-freed extent. A second liveness check after release would reject legitimate clearing. Subsets remain included in monitor writes. |
| Diagnostics and benchmark | Snapshot clones the whole array without charging guest traffic. The host benchmark still compares detached register, RAM and heap state. No profile schema change. |

Trusted monitor code must validate the operation before using a physical accessor. RAM bounds alone do not establish object authority. This legacy interface does not implement the later page or privilege model.

## B2 and B3 · Review

Run the Release solution tests and the research-runner Python tests. LegacyMemoryAccessTests exercises terminal fetch, the last valid word, one past it, a split ownership pair, a stack collision, managed code and free-heap denials, a corrupted compact-copy length, invalid bulk spans and overlap. Test assembly access to internals permits direct checks of impossible physical ranges without public mutation hooks.

For a short correctness run use the existing research runner with --allocator both --tiered enabled --warmup 0 --trials 1 --compare-profile in a fresh output directory. Compare every compiled image, source hash, frame size, output digest, step count and full parsed profile to A4. Compare plain and profiled state within the candidate. This run provides no timing evidence. A4 has no archived full RAM dump and covers only v2 benchmark images. Retain the v1–4 and trap tests in the Release suite. Repeat the A4 timing protocol separately if investigating performance.

## Verification record · M1B r2

The run used the staged candidate on feature/tvm-m1 at parent 512e722d51faa26e34ee1f985337c556663ccaf0. The working tree recorded only the five expected staged paths. This record was added after testing. The original r1 build stopped at MSTEST0037. R3 changed the test assertion to Assert.HasCount, and r2 completed with the TRX logger.

| Evidence | Result |
|---|---|
| B1 | Access paths mapped above. Legacy allocator metadata remains separate. |
| B2 | All 1,372 previously passing Release tests passed again. All five new tests passed. All 324 TernaryVM tests passed. Nine Python tests passed. |
| B3 | Verified boundary faults, no rejected load destination update, unchanged memory and owners on denied operations, and full-span checks before bulk writes. |
| A4 comparison | All 42 records matched including source and image digests, compiled sizes, guest output, step counts, allocator counters and metadata profiles. All 21 allocator pairs passed. |
| Profile on/off | Each configuration passed the host state equivalence check. All 84 plain and profiled observations were retained. |

The sole skip was UnmodifiedSimulatorMatchesResultsAndExpectedTraps because TRIAD_R2R_SIMULATOR was unset. No external simulator result is claimed. The review checked 363 manifest entries, reprocessed raw profile and host logs and compared the candidate against the original A4 data. The A4 archive contains no full final RAM dumps. The 21 benchmark images were all v2. The zero-warmup verification run supports correctness only.

Retain TRIAD-M1B-r2.zip with SHA-256 `eb1183139577b298149dac5cd4fae06c44a547ce7556545b5ab255e2a11237d9`. The following SHA-256 values identify the tested implementation and test files. The documentation digest in the archive predates this record.

| Path | SHA-256 |
|---|---|
| tests/TernaryVm.Tests/LegacyMemoryAccessTests.cs | `c293ccf1083767cf8b7d7d29de92453a7c3d1f3d0e706ea97637494b03834195` |
| tools/TernaryVm.Core/LegacyVmMemory.cs | `ae5ad0a7938613f8a2eadde13844235b5d32ddb72b0afbcd59e878e6de8950aa` |
| tools/TernaryVm.Core/TernaryVm.Core.csproj | `db712c229fb6d862121ba6bdb9e73a0c4802d1f5ba6d795c56329a1e5706aa27` |
| tools/TernaryVm.Core/TernaryVmMachine.cs | `10021f44f1f345ff6813129bed64854ce57a694425476e05cfd86f0d370f26df` |
