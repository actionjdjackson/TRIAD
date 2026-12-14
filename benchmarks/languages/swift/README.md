# LB-3 Swift 6

Pre-run hypothesis for Track A. Top-level statements should reduce wrapper lines relative to Rust. Explicit range checks, scalar access and formatting may offset that advantage in non-whitespace characters. Evaluate only source size on these presets.

## Reproduce from the TRIAD root

```sh
python3 benchmarks/scripts/lb3.py
python3 benchmarks/scripts/lb3.py --out /tmp/triad-lb3-new
```

The first command verifies the saved evidence without running a compiler. The second requires a fresh path and an Apple developer toolchain with SwiftSyntax and SwiftParser under the host library directory. Use the same Swift compiler on PATH and through xcrun. The recorded toolchain was Apple Swift 6.3.3 on arm64 macOS. The four other languages use the validated LB-2A.1 snapshot. The runner verifies their current sources, recorded outcomes and measures before merging rows.

The runner starts with polarity/1, width/3, thirds/3, strings/4 and quicksort/1. It checks four token fixtures and one malformed input before the full set. Each source is a standalone top-level program compiled with `swiftc -swift-version 6 -Onone -module-cache-path CACHE SOURCE -o PROGRAM` and run without arguments. The harness records exit, stdout, stderr and compiler diagnostics. The two overflow cases require exit 1 and the exact Overflow diagnostic. A build failure fails the run.

## Scope

- The two-trit checks are explicit guards. Swift Int itself has a different range. A switch selects only one arm.
- Thirds use a common denominator with Double formatting for fractional output. The display check makes no claim of native ternary arithmetic.
- Strings use Unicode scalars for indexing and counting. The tree uses UTF-8 for fixed ASCII keys and node zero for a miss. Quicksort partitions nonempty ranges around the lower middle pivot and revisits values swapped from the right.
- SwiftSyntax walks present source tokens, including interpolation markers, with trivia and EOF excluded. The adapter rejects parse errors, recovery tokens, unexpected text and incomplete byte coverage. Token dumps follow manifest order, full then no_imports for each preset. The adjusted view removes Foundation import lines only. Lexical counts are secondary.

The [review register](../../results/lb3/swift-review.csv) records Track A outcomes. Track B remains pending. The 47 programs passed twice with identical recorded outputs, measurements and token streams. The benchmark compares source size only.
