# TB-4 candidate v1.0 — reproducible source attribution

Install alongside TB2, TB2D, TB3A, TB3B and TB3C, retaining all original evidence (including the exact local R1 archives). No existing file is modified. Read `measurement-protocol.md` and review `accounting-manifest.json` before accepting a public comparison. `build_accounting.py` documents how the frozen selections were generated; do not rerun it over the existing manifest.

From repository root:

```sh
unzip ~/Downloads/TRIAD-TB4.zip -d benchmarks/track-b
python3 -B benchmarks/track-b/TB4/run_tb4.py --oracle-only
python3 -B benchmarks/track-b/TB4/run_tb4.py --out benchmarks/track-b/results/tb4-chars-r1
python3 -B benchmarks/track-b/TB4/run_tb4.py --verify-run benchmarks/track-b/results/tb4-chars-r1
```

The character-only run requires no compiler; it verifies all prior archived outcomes, static mapping, source identities and accounting selections. Its result lock is preliminary; missing tokens are null/empty rather than zero.

For complete token measurements on the Mac (requires the original Track A scripts, lexers, fixtures, .NET 10, clang++, rustc, SwiftSyntax via Xcode, Julia and Python):

```sh
dotnet build src/TRIAD.Cli -c Release
python3 -B benchmarks/track-b/TB4/run_tb4.py --tokens --out benchmarks/track-b/results/tb4-full-r1
python3 -B benchmarks/track-b/TB4/run_tb4.py --verify-run benchmarks/track-b/results/tb4-full-r1
zip -r ~/Desktop/TRIAD-TB4-R1.zip benchmarks/track-b/results/tb4-full-r1
```

A failed frontend must fail closed. Preserve the output directory if a toolchain fails and use a new run directory after diagnosis. The token path is unexecuted in the authoring environment because the complete original Track A checkout and all seven frontend paths are not available. Some original lexer adapters may reject a projection that is not a complete compilable source file. In that case do not silently switch to approximate token counts; report the error and version any necessary adapter amendment. This is a measurement candidate, not a final publication lock.

Outputs: `source-metrics.json` (per-file selection hashes and metrics), `source-metrics.csv` (156 source/view rows), `comparisons.json` (ratios, totals and descriptive leave-one-out sensitivity), `static-review.json`, `environment.json`, and `result-lock.json`. Full runs additionally record `token-evidence.json` containing counts keyed by frontend/source hash, frontend versions and hashes of Track A token adapter sources. Archived verification recomputes character metrics, ratios and static classifications and checks the recorded token inventory; it does not recreate tokens with a different compiler or attest to the original binary. The output lock is an integrity check, not a signature. The full run still requires independent source-accounting review before publication.
