# LB-3 · Shared language benchmarks

[Methodology](../docs/language-benchmark-methodology.md) · [Case manifest](../docs/TRIAD-LB1-cases.json) · [Review register](../docs/TRIAD-LB1-review.csv) · [Suite configuration](specifications/suite.json)

LB-3 adds [Swift](languages/swift/README.md) to the preserved four-language run. All 235 Track A programs passed across 14 lessons and 47 presets. The [LB-3 inventory](specifications/lb3.json) pins Swift sources and token dumps. Julia remains planned.

## LB-2A archive

This migration tests whether four independent source sets reproduce the recorded behavior and measurements for the same 47 presets across 14 lessons. The migration criterion is zero changed source hashes and zero measurement differences. The baseline passed for 188 programs and 376 measurement rows (full and dependency-adjusted).

## Where to find a program

Each language uses `languages/<language>/baseline/sources/<lesson>/<preset>.<extension>`. A case ID such as `quicksort/1` identifies one input across languages. The number is one-based. Open the mixed quicksort examples in [TRIAD](languages/triad/baseline/sources/quicksort/1.triad), [C++20](languages/cpp/baseline/sources/quicksort/1.cpp), [Python](languages/python/baseline/sources/quicksort/1.py) or [Rust](languages/rust/baseline/sources/quicksort/1.rs).

The original 141 source files and the TRIAD lexer helper came from the archive named in LB-1. Each source matched both its manifest hash and the website at revision 5be1f1aebb2d136154c572c82b5baa64a132b682. The [archived CSV](results/lb1-original.csv) retains original file paths and bytes. The [Rust baseline](languages/rust/README.md) supplies the other 47 sources. No website checkout, network access or external archive is needed to audit this repository.

## Reproduce the four-language LB-2A baseline from the TRIAD root

For a source audit only, run `python3 benchmarks/scripts/suite.py`. The full suite needs .NET 10, Python 3.14, clang++ with C++20 support and rustc on PATH. The recorded run used Apple Clang 21, Python 3.14.3 and Rust 1.99.0 targeting Intel macOS under Rosetta. See the [environment](results/lb2a/environment.json) for flags and assembly hashes. The temporary rustc used for this run was isolated from the system installation. No Cargo packages are required.

Use a new output directory for every run. The following commands preserve the checked-in evidence.

```sh
dotnet build src/TRIAD.Cli/TRIAD.Cli.csproj -c Release
out="$(mktemp -d)/lb2a"
python3 benchmarks/scripts/validate.py --out "$out" &&
python3 benchmarks/scripts/measure.py "$out" &&
python3 benchmarks/scripts/compare.py "$out"
```

1. Validation checks source identities and runs the real programs. C++ and Rust compile in temporary directories. TRIAD uses the reference CLI. Python uses isolated mode. A compiler failure cannot satisfy an expected runtime overflow. Track A requires the exact case result, error category and exit status. The TRIAD CLI output includes its declared type. The other languages print their answers. Stored diagnostics use repository-relative source paths.
2. Measurement requires all 188 checks to pass. The archived adapter conventions remain in force. The TRIAD helper reads the compiler's initial token list. Clang supplies raw tokens, Python uses tokenize and Rust counts compiler token trees with compound punctuation split. See the methodology and Rust notes for comparison limits. Full and adjusted metrics must match the frozen archive for every program.
3. Comparison repeats the integrity checks and exports totals, equal-lesson geometric ratios and leave-one-lesson-out sensitivity. A ratio below one indicates fewer units for TRIAD. The baseline includes all preset variations, so raw file totals and equal-lesson ratios answer different questions.

## LB-3 results and limitations

Run `python3 benchmarks/scripts/lb3.py` from the TRIAD root to verify all five languages. Use `--out /tmp/lb3-new` with a fresh path to recompile and measure Swift against the verified LB-2A snapshot.

[Swift execution evidence](results/lb3/swift-runs.json) · [Swift review](results/lb3/swift-review.csv) · [Combined measurements](results/lb3/source-metrics.csv) · [Five-language summary](results/lb3/summary.csv)

Historical four-language evidence

[Track A evidence](results/lb2a/verification.json) · [Source measurements](results/lb2a/source-metrics.csv) · [Paired summaries](results/lb2a/summary.csv)

| Language | Passed | Lines | Characters | Non-whitespace | Tokens | TRIAD / comparator, non-whitespace |
|---|---:|---:|---:|---:|---:|---:|
| TRIAD | 47 | 528 | 12,224 | 7,525 | 3,842 | 1.0000 |
| C++20 | 47 | 556 | 14,024 | 9,973 | 4,330 | 0.6971 |
| Python | 47 | 327 | 7,465 | 5,413 | 2,496 | 1.4085 |
| Rust | 47 | 532 | 13,169 | 8,416 | 4,046 | 0.8579 |
| Swift | 47 | 418 | 9,175 | 6,847 | 3,005 | 1.0961 |

Base revision 8aac45c48b69ab90c9de7ae7f9376bdc04396e3c plus the local LB-1, LB-2, LB-2A, LB-2B and LB-3 additions. All results are source measurements on the specified implementations. Two expected overflow outcomes per language are included. Neither timing nor complete Track B equivalence is established. Differences in output conventions, checks, standard libraries and tokenization affect comparisons.

## Regression tests

```sh
python3 -m unittest discover -s benchmarks/scripts -p 'test_*.py' -v
python3 -m unittest discover -s benchmarks/languages/rust -p 'test_rust.py' -v
python3 -m unittest discover -s scripts -p 'test_benchmark_triad.py' -v
```

Keep the historical snapshots immutable. Julia requires a separate pilot and version.

## LB-3 website export

Run from the TRIAD repository after installing the matching five-language page in the website checkout. Review any website edits to generated files before exporting.

```sh
site="$HOME/environment/triad-computer/public"
python3 benchmarks/scripts/export_website.py --out "$site"
python3 benchmarks/scripts/export_website.py --out "$site" --check
```

The exporter validates the recorded Track A results, source hashes and both measurement views before writing examples.js, cpp.js, python.js, rust.js, swift.js and metrics.js. Use --check alone for a read-only comparison. The export does not run compilers or deploy the site. Edit lesson text and trace frames in specifications/guide.json. Language-specific explanations and layout live in the website. The page uses the suite language order and the field and view order in scripts/suite.py.

Fewest and most refer to source size for the selected measure and view. Ties share the same rank. Totals count every preset once. Execution time and other inputs remain outside this comparison.
