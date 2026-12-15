# TB-4R1 internal review package

Contains `review-report.md`, executable `review_tb4.py`, generated `review-sensitivities.json` (including exact source lines and input hashes), and `validation.log`. This does not change previous source or result locks, introduce a new primary endpoint, or authorize publication.

From TRIAD repository root:

```sh
unzip ~/Downloads/TRIAD-TB4R1.zip -d benchmarks/track-b
# Requires the previously delivered TB4/verify_tb4_portable.py installed.
python3 -B benchmarks/track-b/TB4R1/review_tb4.py --out benchmarks/track-b/results/tb4-review-r1.json
```

The runner uses the portable TB4 verifier, checks the exact source identities, reproduces all frozen primary integer counts, computes exploratory sensitivities, and writes a fresh file exclusively. It does not compile code or recalculate lexical tokens. Use a new output path if a prior run exists. Exact integer counts and selection lists should match the supplied JSON; derived floating-point ratios can vary at the last bit across platforms. Commit the review separately from the original evidence. Read the report before approving a reviewed baseline.
