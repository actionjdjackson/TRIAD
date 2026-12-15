# TB-3C v1.0 — executable negative controls

Install this directory alongside the existing TB2, TB2D, TB3A and TB3B directories in `benchmarks/track-b`. This version pins the exact previously supplied TB-3B-R1 and TB-3A-R1 archived evidence. No baseline sources, expected outcomes, existing locks or results are edited. Do not use mutant code in production or source-size measurements.

## Execute from repository root

```sh
unzip ~/Downloads/TRIAD-TB3C.zip -d benchmarks/track-b
python3 -B benchmarks/track-b/TB3C/run_tb3c.py --oracle-only
python3 -B benchmarks/track-b/TB3C/run_tb3c.py \
  --out benchmarks/track-b/results/tb3c-r1 --jobs 4
python3 -B benchmarks/track-b/TB3C/run_tb3c.py \
  --verify-run benchmarks/track-b/results/tb3c-r1
```

Use a fresh output directory. Missing toolchains or failed builds are blocked configurations, never successful negative controls. The default run attempts all six languages and all seven mutants. Use `--languages triad rust julia` or `--mutations NC01 NC03` for smaller diagnostic runs, each in a new directory. `--jobs` ranges from 1 to 8. Executions use the TB3A per-process timeout (60 seconds); reduce jobs if startup contention causes timeouts. Julia and .NET startup and compilation may dominate runtime; these are not speed benchmarks. The executable environment overrides `DOTNET`, `CXX`, `RUSTC`, `SWIFTC`, `JULIA`, `PYTHON` can specify full tool paths. The .NET host is built in a temporary directory inside TB3C to preserve project-reference paths. Normal build products in dependency bin/obj directories may be updated, but original sources and archived results are read-only. No compiler-source mutation is performed. A failed or interrupted run must be preserved and diagnosed before rerunning with a new name.

## Experimental design

The plan is an authoring-time freeze, not external preregistration. `mutation-plan.json` pins probe IDs, predicted semantic outcomes, and which must fail the original oracle. `tb3c-lock.json` pins the plan, runner, mutation generator, original implementation sources and archived evidence. The original TB3A verification code is imported after installation; its integrity and mathematical inventory are checked, and the six historical 178/178 archives and corresponding source inventories are verified before mutation execution. A hash lock is not a signature or independent binary attestation.

| ID | Mutation | Probes | Expected original-oracle failures |
|---|---|---:|---:|
| NC01 | Wrapping arithmetic, modulo 9 in [-4,4] | 26 | 20 |
| NC02 | Saturating arithmetic | 26 | 20 |
| NC03 | Silently clamping raw input before typed construction | 19 | 16 |
| NC04 | Evaluate negative, zero, positive eagerly in that order, stopping on trap | 34 | 30 |
| NC05 | Evaluate selected branch twice if first evaluation succeeds | 34 | 25 |
| NC06 | Use ordered minimum instead of consensus | 12 | 4 |
| NC07 | Use consensus instead of restored standard policy at outer observation | 12 | 4 |
| Total per language | | 163 | 119 |

Arithmetic mutants are evaluated on the 20 B01 overflow pairs plus nonoverflow controls; comparators mutate their shared addition primitive, while TRIAD mutates its checkedAdd contract body without changing the compiler. NC03 clamps both raw domains instead of allowing corrupt typed values: this deliberately violates the original no-coercion boundary rule and works with TRIAD's native checked TIR construction API. B02 mutants target all 27 trace cases plus selected untraced edge cases; the repeated-evaluation mutation is not observable in successful untraced pure expressions. NC06 tests the entire consensus truth table, NC07 all nine scope cases. Three ordinary control probes (one per contract) are included in each selected subset. The full 178-case baseline remains frozen; this is a targeted runtime mutation suite, not exhaustive mutation coverage, a new contract suite, or a static enforcement study. Mutants may also affect unselected probes; no inference about those probes is made.

Every case must produce a well-formed, normally exiting adapter response matching its separately predicted mutant semantic fields exactly. The original TB3A evaluator must reject predicted wrong outcomes and accept predicted unaffected outcomes. Crashes, compilation failures, unrelated exceptions, bad JSON and timeouts cannot count as detected semantic violations. A configuration is detected only if all planned observations match and at least one original-oracle mismatch is confirmed. Original transport and trace reporting are unchanged; edits are to checked arithmetic, constructors, branch execution or algebra implementation. Mutants receive only the ordinary contract/mode/raw arguments, never oracle answers. Archive verification recomputes predictions and verdicts from recorded raw outputs and verifies exact mutation source copies; it does not rerun binaries or establish provenance independently.

## Evidence

The full run targets 42 configurations, 978 probe executions, 714 confirmed mismatches and 264 unaffected observations. Results include generated source snapshots, source and build-artifact hashes, tool versions, build commands, exact probe commands, raw output, original-oracle and mutation-specific verdicts, and summaries. Native executables are temporary, not archived. A subset's successful exit is not full TB3C acceptance. Preserve prior baseline and mutation evidence, review local paths before publication, and do not include mutant sources in TB4 measurements.

Authoring execution: C++20, Swift and Python on Linux passed 21/21 configurations, 489/489 predictions, 357 confirmed mismatches and 132 unaffected outcomes. Rust, Julia and TRIAD/.NET were not available for compilation or execution here. All 42 source variants were generated from exact anchored edits, but source generation does not establish that the unexecuted variants compile. The TRIAD mutations are source/host-level deliberate defects, not tests of corrupted compiler internals. This does not prove that every possible defective implementation is detectable. Complete the six-language run and review static capability mapping and source accounting before publishing rankings.
