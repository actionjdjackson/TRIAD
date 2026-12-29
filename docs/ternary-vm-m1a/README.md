# TVM-M1A v1 · Architecture freeze

Approved by Jacob Jackson on 18 December 2026 against `5e52165b84daa33517dadd6437460aec57141538` on `feature/tvm-m1`. The approval covers the design and evidence baseline only. No expanded-memory execution or performance claim is made.

| Checklist | Evidence |
|---|---|
| A1 | [Legacy access inventory](inventory.md) |
| A2 | [Contract](contract.md) P2–P4 cover authority, denial and lifecycle |
| A3 | [Contract](contract.md) P1–P5 and decision register |
| A4 | [Configuration results](summary.csv), [all host trials](trials.csv), [allocator reconciliation](verification.json) and review below |

## Reproduction

Use the named baseline in a clean checkout. Keep the output path fresh. Run the Release suite and benchmark commands from the repository root. The original capture also kept per-project TRX and HTML logs. Retain the original ZIP privately for exact commands, raw streams, images and environment. The compact evidence here uses LF line endings.

```bash
python3 -B -m unittest discover -s scripts -p test_benchmark_triad.py -v
dotnet test TRIAD.slnx -c Release --logger trx --logger html
python3 -B scripts/benchmark-triad.py --allocator both --tiered enabled --warmup 15 --trials 20 --output "$HOME/Downloads/triad-m1a-replay-1"
```

## Predictions recorded before M1B

The legacy access refactor should preserve guest output, trap order, step budgets, memory counters and ownership exactly. Added indirection may increase host time. Sparse backing should scale with touched pages. Translation and handle checks add protected operations. Separate guest transfers, metadata traffic, residency and host allocation in future comparisons. Use the same images for legacy allocator pairs and independent semantic expectations across profiles.

## A4 · Legacy baseline review

**Accepted for legacy correctness comparison.** The review used `TRIAD-M1A-A4-r1.zip` captured on clean `feature/tvm-m1` at `5e52165b84daa33517dadd6437460aec57141538` with .NET SDK 10.0.404 on macOS 26.4 arm64. Archive SHA-256 is `638c499681e4d6756110ac9ba027d3bdf8e7bb5c90eafe2cb2b31e7622748fae`.

All 366 manifest checks and ZIP CRCs passed. The capture helper, benchmark script and workload hashes matched the supplied files. Reprocessing the archived profile and benchmark logs with the matching research runner reproduced all 42 result records. This review did not rerun the binaries.

| Evidence | Result |
|---|---|
| Five Release TRX reports | 1,372 passed, zero failed, one skipped |
| TernaryVM subset | 319 of 319 passed, including format-aware float, boundary, image version and compact heap tests |
| Python runner | 9 of 9 passed |
| Research matrix | 7 workloads × 3 modes × 2 allocators, 15 warmups and 20 measured trials per configuration, tiering enabled |
| Same-image comparisons | 21 of 21 passed, all images TRIADVM 2 |
| Metadata | 21 packed reconciliations passed, original unmeasured |
| Cross-mode output | Matched for all seven workloads |
| Historical compact buffer-vector-add | Image and complete parsed profiles matched both historical arms. Result 32,896, steps 33,869, data transfers 21,800 |

The TIR test `UnmodifiedSimulatorMatchesResultsAndExpectedTraps` was skipped because TRIAD_R2R_SIMULATOR was unset. External simulator execution remains unverified and is outside this baseline.

### Timing caveat

Keep all 840 samples. Three buffer-traversal runs crossed the 10% drift threshold. The second-half median was lower than the first-half median by 21.39% for paired original, 10.12% for compact-buffer original and 43.64% for compact-buffer packed. These are within-run changes. Repeat those cases under controlled conditions before relying on their timings for performance claims.

This baseline supports M1B regression comparisons. Expanded addressing, protection and isolation still require their own tests. The calling convention and modeled metadata codec retain their separate implementation reviews.

## Input hashes

| Input | SHA-256 |
|---|---|
| TRIAD-TVM-M1A-spec-draft-2.md | `c3c4e5a65598bd2dda0f4c3841fc5dd2c82b966657a1c7f5c38103c9fa7a376b` |
| TRIAD-TVM-M1A-input.zip | `bed6bca09605f8c37840106b676af76accc9fbfd31cad5e19057c3717c59892a` |
| TRIAD-M1A-A4-r1.zip | `638c499681e4d6756110ac9ba027d3bdf8e7bb5c90eafe2cb2b31e7622748fae` |
