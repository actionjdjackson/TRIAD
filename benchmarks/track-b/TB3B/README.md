# TB-3B — comparator implementations (candidate v0.1)

Install `TB3B/` alongside the existing `TB2/`, `TB2D/` and `TB3A/` directories in `benchmarks/track-b/`. This package does not modify any existing files, reference contracts, manifests, locks, or archived results. It requires the intact `results/tb3a-triad-r1/` evidence. This is a comparator implementation milestone, not a publication freeze.

## Run from repository root

```sh
unzip ~/Downloads/TRIAD-TB3B.zip -d benchmarks/track-b
python3 -B benchmarks/track-b/TB3A/run_tb3a.py --oracle-only
python3 -B benchmarks/track-b/TB3B/run_tb3b.py \
  --out benchmarks/track-b/results/tb3b-r1 --jobs 1
python3 -B benchmarks/track-b/TB3B/check_static.py \
  --out benchmarks/track-b/results/tb3b-static-r1.json
```

The runner requires Python 3, and locates `clang++`, `rustc`, `swiftc`, `julia`, and the Python interpreter used to launch it. Check `command -v clang++ rustc swiftc julia python3`. Optional environment variables `CXX`, `RUSTC`, `SWIFTC`, `JULIA`, `PYTHON` override the respective executable path (not shell fragments). For example `JULIA="$HOME/path/to/julia" python3 -B ...`. Use `--languages cpp swift python` or `--languages rust julia` for subsets in separate fresh result directories. Missing tools or build failures are recorded as blocked and produce a nonzero overall exit; they are never reported as semantic successes. The default run attempts all five. Every probe gets a fresh process; Julia startup can be a substantial part of test execution. These are correctness runs, not timing benchmarks.

Each language is built with explicit flags, and all ten authored sources are recorded per relevant language. Native binaries are built in a temporary directory, hashed before the run, and removed when finished. The runner invokes the *unchanged* TB3A runner and its archived-outcome verifier. A fresh output folder contains per-language build metadata, raw runner logs, archive checks, and nested `environment.json`, `verification.json`, `summary.json`. A top-level summary distinguishes pass, fail and blocked. Preserve failed runs and retry with new directory names. Do not change the frozen oracle. A new run is not a replay of a saved binary; hashes document what was executed, not independently reproducible binary identity.

## Runtime contract implementation

The code is split into semantics-bearing contracts and wire adapters. Both raw integer arguments are constructed before the operation, including B02's unused start on the zero arm. Typed arithmetic failures and input errors are handled narrowly; unrelated errors fail the transport. Branch labels are emitted inside the selected branch before arithmetic, not inferred by serialization. Scope traces call the actual active policy within nested lexical bindings. Python's validated integer subclasses enforce the pilot operations and raw integer domain, not universal nominal safety or closed arithmetic for every inherited operator. Julia uses immutable wrappers and specialized addition/dispatch. Rust uses private newtypes, explicit `Result` propagation and pattern matching; C++ and Swift use checked value types. Rust and Julia have not been compiled or executed in the authoring environment. The transport uses fixed ASCII labels and diagnostics (and decimal values); it is not a general JSON library for arbitrary strings.

## Static capability review

`check_static.py` maps the 21 frozen rejection probes individually. Three exact nominal probes (01, 02, 04) are supported by the C++/Swift/Rust typed APIs. Compile a valid companion and then an invalid expression; require a type-error diagnostic, not any compiler failure. The 16 literal-boundary probes are unsupported in these baseline APIs because their constructors check ranges at runtime. Nominal 03/05 require a separate ti<1> type not implemented by these pilot comparators, so they are marked unsupported rather than silently using a different type. Python/Julia baseline configurations have no mandatory static rejection for these expressions. This is an assessment of the submitted APIs/configurations, not a claim that no alternative static mechanism exists in those languages. Optional stronger static configurations may be separately designed and pinned. No unsupported case is assigned a code-size penalty.

## Source accounting (draft, no measurements)

Every `contracts.*` file contains authored semantics-bearing code: domain wrappers, checked arithmetic, lazy selection, algebra policies, scope behavior, and construction/dispatch glue. The conservative draft counts the full file once in shared-support accounting. For standalone accounting, TB-4 must identify actual contract dependencies and retain all required definitions/imports; it must not allocate shared source by an arbitrary fraction or include unrelated contracts. The `adapter.cpp`, `main.rs`, `main.swift`, `adapter.jl`, `adapter.py` files handle CLI parsing, calling the construction and execution functions, typed failure reporting, and JSON encoding. Review exact source boundaries before excluding any parts: only genuine transport and instrumentation-only logic may be omitted consistently, never hidden semantic checks. No token counts, code-size totals, ratios, or rankings are produced here. The host-assisted TRIAD configuration must count its authored RuntimeBoundary support as required by TB3A.

## Authoring validation

On x86_64 Linux, the frozen TB2D/TB3A evidence and the archived 178/178 TRIAD run were reverified. The unmodified runtime harness executed all 178 C++20 (Clang 17), 178 Swift (6.2.1) and 178 Python (3.13.5 system interpreter) probes, with all 534 passing. Each completed language archive passed TB3A's recorded-outcome verifier. The initial combined run and a Python retry timed out at the authoring-tool level with the slow virtual-environment Python startup; neither incomplete Python run is counted. The fresh system-Python run completed. The separate static audit passed 3/3 mapped nominal probes each for C++ and Swift; Rust's three mapped cases remain pending. Rust and Julia toolchains were unavailable here. The separately supplied authoring-evidence archive preserves completed runs and incomplete run records. Git metadata from the reconstructed directory does not attest to a real repository checkout. Rebuild and execute against the user's actual repository and record the local compiler versions for final evidence.

## Publication gates

TB-3B is complete only when all five comparator runtime runs pass 178/178 and the separate capability mapping is reviewed. TB-3C still requires executable defective implementations (wrapping, eager selection, bad algebra restoration) that are detected by the frozen verifier. TB-4 must review source accounting, token measurement conventions, compiler provenance and freeze all evidence. No cross-language conciseness or performance ranking is authorized yet. Review absolute paths and logs before public redistribution.
