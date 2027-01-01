# Working on TRIAD

This workflow applies to human contributors, Codex, Astra, and Copilot.

## Shared starting point

Read VISION.md, docs/roadmap.md, the selected GitHub issue, and the relevant language/TIR/backend contract. Inspect current source and tests before assuming that a historical issue or chat describes the checkout.

VISION.md states direction; feature documents state implemented contracts; issues track proposed work. Tests provide evidence but do not automatically settle a specification conflict. Record discrepancies in the issue or research handoff and make any required semantic decision explicit. Never infer a newer language version from a commit date.

## Coordinate work

- Choose a bounded issue or explicitly authorized research milestone and check its dependencies. Record the intended scope and branch in the issue when authorized to post to GitHub.
- Use a separate branch/worktree for concurrent implementations. Do not overwrite another contributor's uncommitted work.
- Keep unrelated changes separate. Link the issue from the PR and describe the observable result.
- Update an issue when scope or a dependency changes. Do not label assembly-only evidence as executed code.
- Design issues require a concrete, recorded decision before dependent implementation. Do not expand proposals into approved features without discussion.

## Preserve semantics

Keep bool/trit and trit/ti<1> distinct, explicit conversions checked, and ternary rounding documented. Preserve lazy source branches versus eager TIR selection, defining algebra contexts, value-copy rules, and memory aliasing at the appropriate layer. Source arrays copy; TIR buffer handles may alias.

Preserve observable evaluation order, trap precedence, and execution/memory budgets. A target restriction must produce a clear diagnostic rather than silently change behavior. New instructions need validation, execution semantics, parser support where applicable, and an explicit support/rejection decision for every backend.

## Architectural changes

- Preserve the distinction between source semantics, validated TIR, target lowering, and execution. Check the [target capability matrix](docs/targets.md) before claiming support.
- For ALU changes, consult the [ALU contract](docs/ternary-alu-contract.md); test signed bounds, rounding, carry propagation, traps and field widths as applicable. Keep digit-level execution distinct from host-scalar reference calculations.
- For VM changes, consult the [VM contract](docs/ternary-vm-contract.md) and its linked extensions. Preserve encoded image compatibility unless a contract revision explicitly changes it.
- For managed memory changes, preserve ownership, stale-handle rejection, generation identity, reference counts, pinned allocations, protection, reclamation, and failure atomicity. Keep the packed word representation authoritative; do not silently introduce unmodeled shadow metadata or bypass profiled memory accesses.
- Prefer independent reference and differential tests, including adversarial fragmentation, overflow and invalid-handle cases. Test profiling enabled and disabled for observable equivalence where relevant.

## Validation

From the repository root with .NET 10:

```sh
dotnet build TRIAD.slnx -c Release
dotnet test TRIAD.slnx -c Release --logger "trx;LogFileName=triad-tests.trx" --logger "html;LogFileName=triad-tests.html"
```

For RV32I-to-REBEL6 differential execution, set TRIAD_R2R_SIMULATOR to a compatible local RV32IToREBEL executable before running tests. See docs/rv32-stack-spilling.md and docs/rebel6-compat-phase3.md. Missing-tool skips are not passes.

Use the applicable scripts in tools/backend and their documented target requirements. Keep dependencies pinned. Report exact commands, revisions, failures, and skips. Never commit machine-specific paths, credentials, generated binaries, or ignored test output merely to make a report reproducible.

Test valid behavior, invalid input, bounds, traps, and relevant loops/merges. For backend changes compare result/status with the interpreter and check observable effects where applicable. Timing or register-flip statistics do not establish energy savings.

### Research runner validation

For changes to the research suite, run the Python regression tests from the repository root:

```sh
python3 -m unittest discover -s scripts -p 'test_benchmark_triad.py' -v
```

For changes affecting VM execution, allocator semantics or architectural counters, run the relevant C# tests and a live paired-allocator smoke experiment as applicable:

```sh
python3 scripts/benchmark-triad.py --workload buffer-copy-stress \
  --mode compact-buffer --allocator both --warmup 2 --trials 5 \
  --output /tmp/triad-contributor-smoke
```

Use a fresh output directory. Inspect `status.json` and `verification.json`; a mocked failure fixture is not a failed live experiment. Before accepting a change that affects the complete experiment matrix, run the applicable full validation matrix (`--allocator both --warmup 0 --trials 1`) in a fresh directory. These short runs establish correctness and runner behavior, not stable timing estimates.

## Research integrity and reproducibility

The [research suite](docs/ternary-vm-research-suite.md) defines the experimental protocol; [research results](docs/research-results.md) records the Phase 4E baseline. Preserve the baseline tag and archived data. Never overwrite an experiment or retroactively relabel historical results. For a new optimization:

1. State the hypothesis, affected counters, expected observable invariants and comparison baseline before changing code.
2. Isolate changes where practicable and record the source revision, clean/dirty status, runtime, architecture, compiler and allocator options, image hashes, profiling mode, warmups and trial count.
3. Retain raw logs, samples, source differences, verification and status records; keep large experimental artifacts outside Git unless their inclusion is explicitly approved.
4. Compare the same executable across allocators and use the same workload and compilation settings for before/after experiments. If an intentional change affects the image or measurement schema, document that difference and its effect on comparability.
5. Reconcile applicable aggregate and operation-level counters. When instrumentation changes, document counter units, scope, inclusion/exclusion rules and schema or contract changes; never weaken a check merely to obtain a pass.
6. Report negative results, failed trials, skips and timing drift. Do not discard samples without a stated, justified policy. Distinguish predictions from measurements, unmeasured quantities from zero, and host allocations from modeled ternary storage.

Logical trit work and word transfers are not physical cycles, energy, area, or transistor counts. Host timing measures the simulator on the recorded runtime. Avoid summing overlapping routing and conversion counters as independent hardware costs. Do not infer native hardware performance from assembly emission, simulator execution or a workload-specific speedup.

See [CITATION.cff](CITATION.cff) for software citation metadata. Cite the actual tested revision and relevant experimental evidence in research reports. Do not imply peer review, institutional endorsement, or third-party authorship without evidence. Obtain authorization before sharing private correspondence, unpublished research or sensitive design details; do not treat access to the repository as permission to redistribute third-party material.

## Definition of done

- The issue's acceptance criteria and dependencies are satisfied.
- Relevant regression checks pass; unsupported or untested paths are stated explicitly.
- Documentation, runnable examples where useful, and target support statements match the code. Add/update/remove source documentation in the same change as implementation; follow the XML documentation and input/output rules in [AGENTS.md](AGENTS.md), including private helpers and properties. Preserve frozen measured sources and describe them externally.
- For research changes, the baseline, hypothesis, counter semantics, verification results and remaining threats to validity are recorded.
- The PR explains the problem, resulting behavior, validation, and remaining limits.
- Review evidence is linked before closing the issue. Only say work is committed, pushed, or published when that action actually succeeded.
