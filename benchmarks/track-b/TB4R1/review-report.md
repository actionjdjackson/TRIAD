# TB-4R1 — Internal methodological review

**Disposition:** Major revisions before publication. Candidate evidence accepted as archived; primary endpoint unchanged. Not independent peer review. This review was conducted after observing TB-4 outcomes and all added sensitivities are exploratory. Preserve the original protocol, source selections, and results.

## Evidence reviewed

Reconstructed the Track B directory from the seven implementation archives (pilot, TB2, TB2D, TB3A/B/C, TB4) and five uploaded R1 evidence archives. Read the original contract and runtime protocols, accounting manifest and generator, all six source implementations and transport adapters, template sources, static probes and checker, TB4 measurement/verification code and token inventory. Executed the existing portable verifier: all 156 rows, 280 comparisons, archived 1,068 runtime outcomes and 42 negative-control configurations accepted; one previously documented one-ULP libm deviation. This was archived recomputation, not rebuilding native binaries or rerunning lexical frontends. `validation.log` records the execution; `review-sensitivities.json` contains exact source selections and input hashes.

## Findings and disposition

### R1 — Major: B02 instrumentation asymmetry

TB4 `build_accounting.py` selects TB2 B02 lines 1–3 (65 non-whitespace characters) for primary TRIAD attribution. The actual trace template uses a distinct body at `TB3A/triad-host/templates/B02-trace.triad:1–6` (259 characters). The comparators retain trace callbacks inside their measured selection functions: C++ 30–35, Rust 26–33, Swift 22–28, Julia 24–35, Python 20–26. The protocol discloses this and reports trace replacement sensitivity, but replacement omits the other actual implementation. A full-tested-interface accounting should count both (324), unless all languages receive consistently trace-excluded, separately verified implementations. This is an accounting limitation, not a failure of B02 behavior. For this exploratory audit, count both original bodies as distinct source variants, not a concatenated executable with duplicate definitions.

### R2 — Major: source projections are not executable standalone submissions

The frozen runtime projections include C++ `Inputs` at `contracts.hpp:47`, Rust `Inputs` at `contracts.rs:48`, and Swift `Inputs` at `contracts.swift:43`, each referring to both `Trit` and `Ti2` even in a B01/B03 projection that omits one type. The original whole modules compile; the projection does not establish independently buildable standalone code. Explicitly call the frozen primary endpoint *contract-specific source attribution*, and preserve its original designation in the historical protocol. A follow-up truly standalone configuration should contain complete executable sources, be independently verified and count all necessary declarations. The diagnostic sensitivity adds missing whole type definitions and dependent error declarations for these six projections (see JSON); this is not a comprehensive dependency closure or proof of compilation. No new source is invented.

### R3 — Major: host treatment and transport boundaries

TB4 includes all 50 lines of `RuntimeBoundary.cs` and selected Program.cs lines 6,20–21,32,37 for each TRIAD contract. Comparator dispatch is projected per contract. Full bridge charge was predeclared in TB3A and must remain the conservative historical primary. Report a separate symmetric diagnostic with unrelated host `Describe` arms (13–18) removed by contract, just as comparator arms are selected. The slot checks, typed value creation and graph validation still count. `Program.cs:32` narrow trap classifier is counted for TRIAD while narrow comparator catches in adapters are excluded. Template main glue (typed placeholders/calls) is excluded in TRIAD, but contract invocation is part of the comparator dispatch attribution. Consider equivalent transport classification or report an inclusive source sensitivity. Do not remove necessary support merely to improve TRIAD's result. `physical_execution_source_including_transport_and_duplicate_templates` in the JSON is an inventory of physical shipped execution source, not a comparable primary size metric, and intentionally counts template duplication.

### R4 — Major: comparator quality and study design

The chosen designs are credible reference implementations, not demonstrated minimum or idiomatic-optimal programs. The C++ variant, Rust/Swift enum and construct/execute dispatcher are useful for common execution but impose generality not inherently needed for a single contract. C++ could use direct functions and checked value wrappers or constexpr where applicable; Rust direct Result-returning newtype functions/match and scoped bindings; Swift direct throwing functions and scoped bindings; Julia simpler typed functions and direct policy arguments; Python direct conditional or match and functions, with checked constructors where required. Review whether error text, closure layers and shared dispatch are necessary to the contract or harness. Alternative designs must retain exact construction versus overflow classification, all branch traces and B03 five observations; do not remove a nominal guarantee while claiming the same stronger configuration. Obtain one or more knowledgeable reviewers per language, invite alternatives under the same rules, verify all variants with the original oracle and applicable mutants, and predefine selection (e.g. report both reference and reviewed idiomatic variants, not cherry-pick). A post-outcome optimization study is a new version, not external preregistration. No external reviewers have been obtained in R1.

### R5 — Major claim limitation: static capability and scope

`TB3B/check_static.py` maps nominal-01, -02, -04 to matched good/bad snippets in C++/Rust/Swift. Actual frozen TRIAD drivers exercise trit vs ti<2>, bool vs trit in choose/ordered, and ti<1> vs trit for nominal-03/-05. Sixteen typed-literal range probes are unsupported by baseline runtime constructors; two width-one mappings are absent from comparator APIs. Julia/Python do not guarantee compile-time rejection in these submitted interfaces. Report 21 TRIAD historical rejections, 3 each for C++/Rust/Swift, 0 mandatory in Julia/Python, with unsupported categories; do not claim sevenfold language-level type safety. Consider positive compile controls and stronger-static comparator alternatives as a separate design. B03 is equivalent finite observed policy results and restoration, not equivalence of native lexical algebra/operator semantics. Runtime construction covers only small raw integer domain and tested adjacent invalid placements; Python int subclasses and dynamic functions need not enforce all arbitrary calls, other operators or non-integer inputs. No generalized arithmetic, type-safety, or productivity claim.

### R6 — Moderate: measurement and provenance limitations

Characters count comments; the host has explanatory comments; count a separately specified comment-excluded sensitivity if desired, with frontend-aware rules. Tokens are frontend-specific (including Rust token trees and C# Roslyn), not universally equivalent units; mixed-language TRIAD counts combine frontends. Shared union and equal-weight contract-specific geometric means answer different questions; neither is a statistical population estimate. Three purposively selected contracts are exploratory, and some favor ternary-native abstractions by design. No confidence intervals, execution speed, or hardware efficiency claims. Original token counts were checked against recorded inventory, not re-lexed here. Hashes are integrity checks, not provenance attestations; preserve Git revision, exact toolchain dependencies/flags, verified original files, and separately hashed public redactions. Full independent reproduction and clean checkout verification remain desirable. Source attribution review cannot be called independent peer review when performed by the original collaboration.

## Review-only sensitivity results

Non-whitespace Unicode code points, full view, contract-balanced TRIAD/comparator geometric mean. Ratios >1 mean more attributed TRIAD source. Original primary remains frozen. All changes below are post-measurement diagnostics, not corrected executable benchmarks.

| Comparator | Frozen primary | Trace replacement | Both B02 bodies | Both + missing type declarations | Both + type declarations + projected host dispatch |
|---|---:|---:|---:|---:|---:|
| C++20 | 1.976 | 2.029 | 2.046 | 1.836 | 1.624 |
| Rust | 2.154 | 2.211 | 2.230 | 1.928 | 1.705 |
| Swift | 2.630 | 2.701 | 2.724 | 2.410 | 2.132 |
| Julia | 3.977 | 4.084 | 4.118 | 4.118 | 3.643 |
| Python | 3.644 | 3.742 | 3.774 | 3.774 | 3.338 |

With both B02 variants, TRIAD shared typed attribution increases 470→729 and runtime attribution 2,750→3,009. Other languages' shared counts are unchanged. Typed shared character ordering remains favorable to TRIAD; full runtime shared character ordering remains unfavorable. No new token metrics calculated for altered selections. Sensitivities above do not prove robustness against all possible alternative programs or accounting rules.

## Required actions before TB-4R2 publication-grade baseline

1. Preserve TB4 v1.0 candidate and R1 archives; commit R1 review separately. Do not overwrite the primary or historic results.
2. Freeze an amendment specifying both-mode accounting, consistent dispatch/transport treatment, and terminology; retain the old endpoint alongside it. Decide whether to build a genuine standalone set or make attribution the sole endpoint with its limitations.
3. Perform actual language-expert review (external if possible), validate any revised implementations on the frozen 178 probes and applicable negative controls, and document decisions and alternatives. Recompute all four metrics on new selections rather than borrowing tokens.
4. Review static classifications and public wording, independently reproduce the archived study, record approvals and remaining limitations. No public ranking approval from this R1.
5. Only then freeze the reviewed baseline for the longitudinal LANG-IO1 comparison. Treat native runtime arguments as general-purpose language/ABI engineering, not benchmark-special implementation. Keep host-mediated results visible and revalidate full runtime and mutants after any changes; disclose moved costs (built-in vs authored vs deployment code). If expert review is delayed, an internal pre-IO engineering snapshot can still be locked, explicitly not publication-approved.

## Recommended restricted claim

For the three pilot contracts and submitted implementations, all six implementations met the 178 tested runtime observations, including typed boundary rejection, and all 42 selected executable defect configurations were detected. Under frozen attribution, TRIAD uses less typed-domain source than the comparators but more full-runtime non-whitespace source due to its current host-mediated boundary. Review-only attribution sensitivities preserve that directional result. These findings are exploratory; they do not establish overall language superiority, optimal code size, general static type safety, or performance.
