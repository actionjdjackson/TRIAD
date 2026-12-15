# TB-4R2A — Revised attribution freeze

Install from the TRIAD repository root. Requires the previously installed TB4 and TB4R1 packages, original portable verifier, and archived results (including `results/tb4-full-r1`). The local R1 sensitivity JSON is not required; the canonical packaged review is pinned. No old files are rewritten.

```sh
unzip ~/Downloads/TRIAD-TB4R2A.zip -d benchmarks/track-b
python3 -B benchmarks/track-b/TB4R2A/run_tb4r2a.py --oracle-only
```

Inspect `accounting-amendment.md` and `accounting-manifest.json` before accepting the revised engineering rules. The historical TB4 primary remains intact. Do not edit the locked package; a further correction needs a separate version.

To reproduce character-only preview in a fresh result directory:

```sh
python3 -B benchmarks/track-b/TB4R2A/run_tb4r2a.py --out benchmarks/track-b/results/tb4r2a-chars-r1
```

For TB-4R2B, build the existing CLI, ensure all seven previously used frontend adapters are accessible, and run a full new measurement:

```sh
dotnet build src/TRIAD.Cli -c Release
python3 -B benchmarks/track-b/TB4R2A/run_tb4r2a.py --tokens --out benchmarks/track-b/results/tb4r2b-full-r1
python3 -B benchmarks/track-b/TB4R2A/run_tb4r2a.py --verify-run benchmarks/track-b/results/tb4r2b-full-r1
zip -r ~/Desktop/TRIAD-TB4R2B-R1.zip benchmarks/track-b/results/tb4r2b-full-r1
```

If any lexer rejects a fragment or a toolchain is missing, retain the failed directory and report its log; use a fresh output directory for a retry. Do not change source attribution to accommodate a lexer or reuse unverified token counts. The amendment runner uses the frozen TB4 frontend implementation and records versions/hashes. The physical-source sensitivity counts transport and duplicate templates and is not a minimum implementation metric. See the protocol for scope and outstanding gates. No comparative publication approval is granted.
