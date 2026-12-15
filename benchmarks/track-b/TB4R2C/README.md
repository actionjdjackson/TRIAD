# TB-4R2C — Pre-LANG-IO1 engineering baseline freeze

This package pins the exact original TB4 and amended TB4R2B archives and their historical dependencies; it does not modify any existing evidence or authorize academic publication. It contains the accepted amended attribution boundary, summary of actual measured results, a read-only verification script and a pre-implementation acceptance charter. The archived evidence freeze is distinct from capturing the actual compiler checkout.

From the TRIAD repository root:

```sh
unzip ~/Downloads/TRIAD-TB4R2C.zip -d benchmarks/track-b
python3 -B benchmarks/track-b/TB4R2C/verify_baseline.py --verify
```

Requires the previous TB2 through TB4R2A packages, portable verifier, and named result directories (including `tb4-full-r1` and `tb4r2b-full-r1`). The original local R1 review JSON and character-only previews are not required or re-pinned; preserve them separately. The verifier calls the existing amended verifier, which verifies historical evidence recursively. It requires complete token inventories and exact historical file hashes. It does not rerun compilers, test executables or frontends. Any change to a pinned file is rejected; do not repair a mismatch by regenerating the lock. Restore the exact archived file or create a separately reviewed amendment.

## Local checkout anchor (required before IO1 implementation)

Review `lang-io1-acceptance.md`. Commit the freeze package and any outstanding baseline files using `git diff --cached --check`; do not stage unrelated work or build artifacts. The script requires a completely clean nonignored Git working tree and every pinned file tracked. It compares the current checked-in token frontend sources to the archived adapter hashes. The optional compiler DLL observation may differ due to rebuilding or be absent; that is not a proof of identical compiler binaries. If frontend source drift is reported, investigate it and explicitly version any correction. Do not overwrite an existing anchor.

```sh
git add benchmarks/track-b/TB4R2C/
git diff --cached --check
git commit -m "Freeze TB-4R2C pre-LANG-IO1 engineering baseline"
python3 -B benchmarks/track-b/TB4R2C/verify_baseline.py --capture-checkout --out benchmarks/track-b/results/tb4r2c-checkout.json
```

Review the captured `historical_revision_comparison` before proceeding. It compares `src`, `tools`, and `tests` to the earlier archived revisions if available in local Git; this is not a complete build-input equivalence check. The Git commit and tree anchor the entire tracked checkout. Run `dotnet test` at the anchored revision and preserve the log/SDK/test totals separately, before any IO1 change. If regressions occur, investigate and freeze a new anchor after correction. Commit the anchor and any reviewed pre-change test record, then tag the resulting commit (ensure the tag is new):

```sh
git add benchmarks/track-b/results/tb4r2c-checkout.json
git diff --cached --check
git commit -m "Record clean pre-LANG-IO1 checkout anchor"
git tag -a triad-pre-lang-io1-v1 -m "TB-4R2C engineering baseline before native runtime arguments"
git push origin main
git push origin triad-pre-lang-io1-v1
```

Review records for private paths before any public push. The tag is a convenience pointer, not a digital signature. Retain the frozen baseline even after modifying the compiler: `--verify` is archive-only and deliberately does not compare the current compiler binary to the old one. The anchor records a local pre-change checkout, not a reconstructed historical compiler attestation. Git capture can only be completed on the real repository. No independent peer review has occurred; publication gates remain outstanding.
