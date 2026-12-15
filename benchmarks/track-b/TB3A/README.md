# TB-3A — Runtime adapter pilot

Install this directory alongside `TB2` and `TB2D` in `benchmarks/track-b/`.
From the TRIAD repository root:

```sh
python3 benchmarks/track-b/TB3A/run_tb3a.py --oracle-only
python3 -B -m unittest discover -s benchmarks/track-b/TB3A -p 'test_*.py' -v
dotnet build benchmarks/track-b/TB3A/triad-host/Tb3aHost.csproj -c Release
python3 benchmarks/track-b/TB3A/run_tb3a.py --out benchmarks/track-b/results/tb3a-triad-r1 --jobs 1
```

The first two commands require only Python and the intact TB2D evidence. The last two require the .NET 10 SDK and current compiler source. The host is a separate project, not a modification to the compiler or solution. It uses fixed compiled templates and checked TIR runtime construction; see `runtime-protocol.md` for limitations and support-code accounting. No other language/toolchain is required for this stage.

Expected target: 178/178 runtime observations, with separate group counts B01 81+4, B02 54+4, B03 27+8. Do not report the target as an actual result until executed. If layout anchors or runtime tests fail, preserve the evidence and investigate rather than editing the lock or expectations. Retry with a fresh output directory. If the build fails, preserve the compiler error output.

Optional read-only verification of recorded outcomes:

```sh
python3 benchmarks/track-b/TB3A/run_tb3a.py --verify-run benchmarks/track-b/results/tb3a-triad-r1
```

Share `summary.json`, `verification.json` and `environment.json` from that run (or a ZIP containing them). Review machine-specific paths before public release.

## Future comparator adapter interface

TB3B will provide idiomatic implementations. The same runner can invoke a future adapter using a JSON command-prefix array, the language key, source files and explicit toolchain information. For example, *once the relevant implementation exists*:

```sh
python3 benchmarks/track-b/TB3A/run_tb3a.py --adapter python \
  --command-json '["python3","benchmarks/track-b/TB3B/python/adapter.py"]' \
  --source benchmarks/track-b/TB3B/python/adapter.py \
  --source benchmarks/track-b/TB3B/python/contracts.py \
  --toolchain "$(python3 --version)" \
  --out benchmarks/track-b/results/tb3b-python-r1
```

The runner appends `CONTRACT MODE A B`. It does not pass expected outcomes. The example is illustrative; TB3B files are not included in this package. No language rankings are generated. See the protocol for the common JSON response and source-accounting rules.
