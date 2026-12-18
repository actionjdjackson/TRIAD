# TRIAD OPT1 · ARM64 NativeAOT engineering baseline v1

Frozen 18 December 2026. Retain all trials, including drift. The full comparison completed and failed its zero-flag timing criterion. Use as qualified engineering evidence. No publication approval or physical ternary hardware claim.

## Source identity

- Pre-optimization reference `913746e11909cd168cf7667755a1e2aa8bfb5066`
- OPT1D `f27e0a6413d21c95f94b2d8f9d33dc0e0d6882bc`
- OPT1E measured as OPT1D plus the R2 candidate.patch in the full archive. NativeAotBackend.cs Git blob `e8b5fa4e46f9c50b8695492bbc75535721418f55`.
- Recorded working HEAD `212da4f061d73aa00fa08503996c1c5646b45737`. Verify tree equivalence before using this commit as the source tag. The benchmark rebuilt isolated trees.

## Experimental record

| Stage | Change or decision | Full timing pairs flagged |
|---|---|---:|
| A · d886ea8 | Cache bounds | 2/24 |
| B · 27aec95 | Cache type descriptors | 3/24 |
| C · 855c319 | Emit direct integer constants | 0/24 |
| D · f27e0a6 | Remove intermediate scalar wrappers | 4/24 |
| E R1 | Reject arithmetic-only specialization. Lost 19 of 20 unflagged pairs | 4/24 |
| E R2 | Retain native scalar locals and checked arithmetic | 16/24 |
| E R3.2 | Confirm unchanged R2 with longer batches. All three drift flags on C03 at 512 | 3/24 |

Earlier calibration failures from console records were C03 cell/allocation exhaustion at 256 calls per batch (status 9), a modified runner manifest mismatch, and C01 instruction exhaustion at 32 calls per batch (status 2). Failed run directories were unavailable. R3.2 retained limits and used 16/256/64 calls for C01/C02/C03. OPT1F pilot had one drift flag in 48 measurements. Pilot results are excluded from full medians.

## OPT1F full comparison

Apple M4 Pro, macOS 26.4.1 ARM64, .NET SDK 10.0.404. Six inputs, eight implementations, four randomized rounds. Each trial averages seven batch intervals following three warmups. Timing uses stdout arrivals and includes output overhead. External languages use calibrated repetition counts. Median microseconds per invocation across all trials follow.

| Workload | Size | Original | OPT1D | OPT1E | Python | Original / E |
|---|---:|---:|---:|---:|---:|---:|
| Primes | 2000 | 27794.308 | 3875.711 | 274.697 | 361.447 | 101.18× |
| Primes | 4000 | 68628.473 | 9438.192 | 685.155 | 933.691 | 100.16× |
| Comparison | 512 | 3824.170 | 349.996 | 28.730 | 56.596 | 133.11× |
| Comparison | 1024 | 7641.652 | 700.090 | 58.235 | 112.901 | 131.22× |
| Buffers | 256 | 2160.113 | 226.044 | 45.079 | 35.226 | 47.92× |
| Buffers | 512 | 4395.867 | 422.069 | 100.054 | 69.863 | 43.93× |

Equal-weight geometric mean of the six original/E ratios is 84.83×. OPT1D/E is 9.19×. These are direct comparisons in OPT1F. Languages differ in overflow checks and resource accounting. The experiment does not isolate individual mechanisms or compare cross-language allocations.

All 499 recorded streams passed the runner’s output checks, including calibration. Of 192 measurements, 188 were unflagged. Drift exceeded 15% for Julia C01/2000 trial 3 and TRIAD E C03/512 trials 2–4. For the latter, the sole unflagged observation was 89.285 µs. For Julia the unflagged median was 8.309 µs versus 8.374 µs overall. Retain the larger buffer result as provisional.

## Reproduction and preservation

The adjacent CSV, calibration and summary are exact copies from the full archive. The summary covers all eight arms with both median definitions. archives.sha256 identifies the ten private archives held separately. Verify from their directory with shasum -a 256 -c PATH/archives.sha256. Keep raw logs and binaries outside Git. The freeze checked ZIP integrity, pilot and full hash manifests, recorded stream status and full measurement arithmetic from timestamps. No benchmark binary was rerun.

For replication, extract the full archive in a trusted environment, review its runner and use the pinned revisions with the recorded toolchains. From the TRIAD root run the archived run_opt1f.py with Python 3, -B and --out pointing to a fresh directory. Never replace this baseline. Preserve any new failures, skips and drift separately.
