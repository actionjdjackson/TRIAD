# TRIAD Track B — Semantic-contract equivalence

**Protocol ID:** TB-1 v0.1 (proposed; freeze before comparator implementation)

## Research question

For a fixed task and a specified behavioral or static contract, how much authored source is required to implement the task and enforce the contract in TRIAD, C++20, Rust, Swift, Julia and Python? This is a source-burden study, not a study of runtime speed, energy, usability or hardware efficiency. The language-design team has already observed Track A; this is a prospective protocol for new tests, not a claim of independent confirmatory validation.

## Baselines and eligibility

Preserve LB-4 and LB-6 unchanged. Reference the frozen LB-6 snapshot and compiler commit in the eventual run manifest. Use the same language versions where feasible; record changes and flags. All languages may use idiomatic standard-library features and native types. No requirement to mimic TRIAD syntax, implement a CPU, use operator overloading, or reproduce internal representation unless explicitly required by the contract. A supported native feature is a legitimate advantage. No hardcoded lookup of the test answers, unchecked arithmetic where the contract demands checks, or test-only special cases.

## Contract tiers

B-R: runtime/observable behavior, including admissible inputs, outputs, trap classification and evaluation order where specified. B-S: static enforcement (rejection before execution of invalid source). Report separately. Runtime rejection, optional external analysis and compile-time rejection are not interchangeable. A dynamic language that cannot supply an equivalent static guarantee under the selected toolchain is marked unsupported for B-S, not assigned zero or an invented source length. Optional static checkers may form a separately named configuration with pinned versions and explicit flags.

## Pilot inventory

The attached `pilot-vectors.json` defines candidate cases for checked two-trit addition, lazy three-way selection, and scoped trit conjunction. These are drawn from LB-6 width, lazy and algebra lessons, but extend their input domains. They are new contracts, not a relabeling of old results.

* B01 checked addition: signed operands in [-4,4]; result must be exact in [-4,4] or report overflow. Test every pair. Values outside the operand range must be rejected at the boundary (separate domain tests). No wrapping or saturation. B-S extension: test nominal distinctions and invalid assignments only once exact compiler rules are confirmed.
* B02 lazy selection: selector in {-1,0,+1}; choose exactly one of start-1, zero, start+1, with two-trit checked arithmetic. Test all 27 selector/start pairs. Unselected branches must not trap. Additional side-effect probes must record exactly one invocation of the selected branch, including when it traps; use an observable trace or an equivalent instrumentation adapter, and do not claim these probes ran until implemented. Invalid selector/start inputs are boundary tests.
* B03 scoped conjunction: standard min ordering (-1 < 0 < +1) and consensus (equal operands return that operand, otherwise 0). Test all nine input pairs under each mode, plus standard→consensus→standard restoration and nested scopes in the same execution. This tests observable dispatch and restoration, not a requirement for an algebra keyword. Confirm the standard truth table against the pinned TRIAD compiler before freezing. Domain rejection and static nominal trit restrictions are separate probes.

Inputs must be supplied to a reusable implementation rather than embedded as precomputed answers. If a backend lacks external input or direct callable functions, use a generated driver with typed inputs and retain the driver source; compile separately per vector if necessary. The same logical implementation is used for all cases. Adapter duties are transport, invocation and result serialization only; semantic validation belongs to measured code. Document any unavoidable asymmetry.

## Measurement boundaries

Report two configurations, not a single mixed ranking:

1. Standalone: task implementation plus all authored supporting code and required imports, each contract separately. The test harness is excluded for all languages, but code implementing the contract cannot be moved into the harness.
2. Shared support: report unique authored shared source, per-task source, and total combined source (shared counted once). Do not charge an entire standard library or compiler to an individual task. Optional third-party library configuration is a separate sensitivity study; record dependency names, versions, features and installation/configuration burden, never hide authored glue code.

Use LB-6 definitions: physical nonblank lines, Unicode code points excluding LF, non-whitespace Unicode code points, frontend lexical token counts under the existing lexer conventions. Normalize line endings to LF; preserve source formatting as submitted. Record full source and import/header-adjusted view separately; adjustment removes only the same dependency directives as Track A, not support implementations. Pin lexer versions and test fixtures. Track static enforcement configuration and non-source files separately; do not silently omit required custom configuration.

Primary candidate endpoint: lesson/contract-balanced geometric mean of full-source non-whitespace ratios on the common supported B-R contract set. Each contract counts once, not each test vector. Secondary: aggregate totals, tokens, lines, characters, dependency-adjusted view, leave-one-contract-out sensitivity if at least two contracts. Report per-contract coverage and absolute counts. Never pool unsupported or failing cases into a ranking; explicitly label common-subset comparisons and avoid presenting pilot results as full-language rankings. B-S results use a separate coverage table and source measures only for comparable supported contracts.

## Verification and evidence

Freeze this protocol, contract definitions, oracle vectors, and manifest hashes before writing comparator implementations. Validate the oracle independently (exhaustive truth tables and integer bounds). Each run records source hashes, compiler/interpreter versions, flags, command, exit status, normalized result and raw stdout/stderr; distinguish semantic trap from compiler failure, timeout, or infrastructure error. Match both result and status, not just displayed digits. Keep test adapters, negative source snippets, and evidence separate from measured implementations. Include negative controls: wrapping addition, eager selection, and wrong algebra must fail. Record reviewed source boundaries and any deviations. Do not publish aggregates until all required probes for the declared scope pass. TIR equivalence may be recorded within TRIAD but is not a cross-language requirement.

## Later candidates (not yet frozen contracts)

Exact ternary floating-point with tf<18,9> rounding, array value semantics, Unicode scalar indexing, and algorithm-level composite contracts (reaction direction, quicksort, ternary tree). Floating-point must define representable values, exponent bounds, ties, underflow and exceptional cases from the actual specification; rational arithmetic alone does not satisfy finite-format rounding. Defer these until the pilot validates the protocol.

## Milestones

TB-1 protocol review/freeze; TB-2 TRIAD reference and oracle validation; TB-3 six-language pilot implementations and negative controls; TB-4 independent review, measurements and evidence lock; TB-5 expanded contracts; TB-6 public dashboard. Protocol amendments require a new version and retained prior results. No claim of preregistration unless actually registered externally.
