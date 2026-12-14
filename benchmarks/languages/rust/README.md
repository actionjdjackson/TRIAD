# LB-2 · Rust source comparison

[Methodology](../../../docs/language-benchmark-methodology.md) · [Case manifest](../../../docs/TRIAD-LB1-cases.json) · [Review register](../../../docs/TRIAD-LB1-review.csv) · [Rust programs](baseline/sources) · [Run evidence](baseline/verification.json) · [Per-case measurements](baseline/metrics.csv) · [Summary](baseline/summary.csv)

## Scope and result

All 47 Rust 2021 programs passed the LB-1 Track A output checks, including 45 successful values and two expected overflow errors. The five pilots passed first. This is a single-author, exploratory comparison. The original TRIAD results were already known. The question was whether Rust’s matching and ordering facilities would keep the source size close to TRIAD’s while explicit range checks added source to the two-trit examples.

| Whole-program measure | TRIAD total | Rust total | TRIAD / Rust, equal weight per lesson |
|---|---:|---:|---:|
| Lines | 528 | 532 | 0.9133 |
| Unicode characters | 12,224 | 13,169 | 0.8711 |
| Non-whitespace characters | 7,525 | 8,416 | 0.8579 |
| Lexical tokens | 3,842 | 4,046 | 0.8516 |

The primary ratio is the geometric mean of 14 within-lesson geometric means of paired TRIAD/Rust counts. It gives each lesson equal weight. TRIAD used 14.2% fewer non-whitespace characters on that measure. Leaving one lesson out at a time gave ratios of 0.819 to 0.915. Removing explicit Rust imports gave 0.871. The file totals weight every preset equally and repeat common code. Do not divide totals to reconstruct the primary statistic.

Rust used 454 non-whitespace characters for [mixed quicksort](baseline/sources/quicksort/1.rs), compared with TRIAD’s 520. The language-specific mechanisms matter. Rust can swap elements in place and hold index pairs together. Conversely, Rust has to check the two-trit range explicitly. These results do not measure performance or hardware cost.

## Reproduce from the TRIAD root

Use Python 3.10+ and rustc on PATH. No external crates are needed. Each command that generates evidence requires a new output directory. Use an empty parent or choose a new prefix for later runs.

```sh
python3 benchmarks/languages/rust/run.py --pilot --out /tmp/triad-rust-pilot
python3 benchmarks/languages/rust/run.py --out /tmp/triad-rust-full
python3 benchmarks/languages/rust/compare.py /tmp/triad-rust-full
python3 -m unittest discover -s benchmarks/languages/rust -p 'test_rust.py' -v
```

The full run starts with the five pilots. It stops before the remaining 42 if any pilot fails. Use `--emit-only` to inspect the sources without claiming a pass. Read verification.json for raw output, exit codes, build diagnostics and command lines. A missing compiler produces blocked cases. Failed runs never qualify for comparison. Use `compare.py` without an argument to read the archived results.

For an individual standalone program, compile with a crate name because preset filenames are numbers.

```sh
rustc --edition=2021 -C overflow-checks=yes -C opt-level=0 --crate-name sample benchmarks/languages/rust/baseline/sources/quicksort/1.rs -o /tmp/triad-sort
/tmp/triad-sort
```

## Measurement and evidence boundaries

- Base checkout 8aac45c48b69ab90c9de7ae7f9376bdc04396e3c plus the user-supplied LB-1 methodology. All 141 archived measurement rows were reproduced byte for byte with the archive’s measurement script. The TRIAD columns are in [triad.csv](triad.csv). The other language measurements remain in the original archive. The Rust run used Python 3.14.3 and rustc 1.99.0 (b940084d7), Intel macOS target under Rosetta. Homebrew’s cached compiler and standard library matched its formula checksums. No native ARM timing comparison was attempted.
- Sources use deterministic hand-formatted templates and the manifest inputs. No formatter or third-party dependency was added. The runner checks exact output including the final newline. Expected overflow requires exit 1, empty stdout and exactly the diagnostic Overflow on stderr. Compile errors cannot pass.
- [tokens.rs](tokens.rs) counts the compiler’s unexpanded procedural macro input stream. Each identifier or literal counts once, each punctuation character individually and each written delimiter once. Thus a compound operator can cost more tokens than in another frontend. The counter wrapper is excluded. Nine reviewed fixtures gate measurement. These sources have no comments. The strip pass drops standalone use lines. Raw lexical totals are sensitive to token conventions.
- The original array and standard algebra presets preserve a write to an unread copy and an unused consensus function. Rust’s warnings are retained. The fixed inputs exercise selected behavior. A signed integer does not enforce trit membership. Checked examples explicitly test the computed result. Custom algebra uses named operations. Exact thirds use integer numerators over a common denominator, with binary conversion only for decimal output. Unicode indexing uses chars on valid input. Lookup uses the specified ASCII tree.
- Separate instrumented tests check every partition and the complete sorted output on four arrays, all five node/depth traces and extra signed band boundaries. These probes are excluded from the size measures. Full Track B certification remains pending. No website data, compiler behavior, VM code or Phase 4E measurements changed.
