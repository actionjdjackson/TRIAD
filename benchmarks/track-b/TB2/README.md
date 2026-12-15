# TB-2 — TRIAD reference pilot

Extract `TB2/` under `benchmarks/track-b/`, alongside the existing `track-b-pilot/` directory. The original TB-1 draft and vectors are read-only inputs. From repository root:

```sh
python3 benchmarks/track-b/TB2/run_tb2.py --oracle-only
dotnet build src/TRIAD.Cli -c Release
python3 benchmarks/track-b/TB2/run_tb2.py --out benchmarks/track-b/results/tb2-r1
```

The output directory must not exist. `--jobs 1` is available for lower memory usage. A nonzero exit indicates a failing probe. Upload `summary.json`, `verification.json`, and `environment.json` after the run. Retain unsuccessful evidence and use a new directory for subsequent runs.

## Scope

126 original core cases (81 addition, 27 selection, 18 conjunction); 27 instrumented branch traces, including selected overflow; nine nested algebra restoration sequences; 16 out-of-domain typed literal probes; five nominal type mismatch probes. The trace tests replace only the selection arms with calls that print before performing the same operations. Typed literal rejection is a compile-time input boundary probe, not validation of arbitrary external runtime data. Dynamic input adapters, runtime boundary policy, compiled negative controls and independent review remain pending before the protocol can be frozen. The three Python matcher controls are checks on the harness only, not execution of defective implementations. Static rejection checks require a source diagnostic and expected error class; review raw diagnostics before accepting. No source-size measurements are produced. The B03 implementation includes the scope behavior; generated drivers and B02 trace instrumentation are test-only and not proposed measured source. The current compiler lowers calls internally; drivers transport literals to reusable functions, not precomputed answers.

The runner records source hashes, assembly hashes, Git status/revision, toolchain, raw output and exact commands, but does not prove the binaries were built from the recorded commit. For the eventual frozen run, commit the approved harness and reference source, build from a clean checkout, and record the LB-6 lock hash. TB-2 is exploratory verification, not the final benchmark snapshot.
