# Shared instructions for coding agents

Read [VISION.md](VISION.md), [CONTRIBUTING.md](CONTRIBUTING.md), [docs/roadmap.md](docs/roadmap.md), and the selected GitHub issue or authorized research milestone before implementation. These are shared by Codex, Astra, and Copilot; chat history is not a substitute for repository contracts.

Inspect the checkout, branch, and uncommitted changes before editing. Preserve unrelated work. Follow the issue's dependencies and acceptance criteria; distinguish design proposals from implemented semantics. If contracts conflict, identify the conflict instead of inventing a language decision.

Use .NET 10 and the validation commands in CONTRIBUTING.md. Report tests and skips honestly. Native REBEL6 assembly/encoding success is not execution validation. RV32I spill slots do not imply array/buffer backend support. Never assume release dates or availability for external simulators.

Keep changes scoped, update applicable contracts and examples, and include evidence in the handoff. Do not commit, push, or post external comments unless authorized for that action.


## Architecture and correctness

- Read the applicable [language](docs/language-spec.md), [TIR](docs/tir-spec.md), [ALU](docs/ternary-alu-contract.md), [VM](docs/ternary-vm-contract.md), and [target](docs/targets.md) contracts before changing their corresponding layers. Historical contracts may have explicit extensions; do not treat a roadmap as an implemented feature.
- Preserve mathematical and observable semantics: distinct bool/trit and trit/ti<1>, checked conversions and overflow, rounding rules, evaluation order, lazy source branches versus eager TIR selection, value-copy versus handle aliasing, and trap/budget behavior. Do not silently revise a contract to match a bug.
- Preserve managed heap invariants, stale-handle and generation checks, pinned allocation behavior, reference counts and failure atomicity. For packed metadata, keep authoritative state in the modeled ternary words. Any cache, auxiliary state or new fast path must be explicit, justified, tested and accounted for in the relevant architectural model.
- Use independent reference or differential tests when applicable. Preserve guest-visible behavior with profiling on and off; do not change counters merely to make results look better.

## Research evidence

- Read [research results](docs/research-results.md) and the [research suite protocol](docs/ternary-vm-research-suite.md) before optimizing. Preserve the archived Phase 4E baseline and its source revision; use fresh output directories and do not overwrite baseline data or move milestone tags.
- Record a bounded hypothesis and predicted effects before implementation. Separate each optimization where practical so its contribution can be measured.
- Maintain counter definitions and reconciliation checks. Distinguish guest traffic from protected metadata, semantic trit widths from physical operations, cumulative host allocations from peak storage, and unmeasured values from zero. Document intentional measurement schema changes and their comparability implications.
- Run applicable targeted tests and broader regression checks; for research-runner changes run the Python suite described in CONTRIBUTING.md. If a tool or runtime is absent, state that limitation. Mocked tests, static inspection and patch applicability are not live execution evidence.
- Preserve raw measurements, timing drift warnings and negative results. Report exact commands and observed outcomes; never fabricate test runs, measurements, citations or artifact paths. Clearly mark analytical predictions and proposed hardware designs as such. Do not assert physical ternary hardware speed, energy or area from simulator results.

## Collaboration and handoff

Respect the author's research decisions. For a new mathematical, architectural or ABI design, present trade-offs and obtain a recorded decision before implementing dependent semantics. Do not silently broaden an authorized task. Never publish private correspondence, research artifacts or credentials, change repository access, or invent affiliations or authorship. Follow the repository's citation metadata without assuming that it grants a software license.

At handoff, summarize changed files, decisions, tests actually run, failures/skips, known limitations and reproduction steps. If delivering a patch, state the source baseline and verify applicability when possible. Do not claim a commit, push, publication or local execution on the author's machine that has not occurred.

## Source documentation

- Keep source comments in English. Explain what each first-party program/tool does, its inputs (including command-line options, configuration and units), outputs, side effects and failure behavior. Document each explicit type, member, constructor, method, operator, property and local function, including private helpers; explain record/primary-constructor parameters as inputs. Use ordinary comments for top-level flows and local functions where XML is not supported; preserve existing accurate descriptions.
- Use C# XML documentation for IntelliSense (including VS Code): `<summary>` for purpose; one `<param name="...">` per parameter (including out/ref semantics); `<typeparam>` for each generic parameter; `<returns>` for non-void results; `<value>` or a precise summary for properties; `<exception cref="...">` for relevant documented failure conditions; `<remarks>` for constraints, units, lifetime/ownership, side effects and invariants where useful. Use resolved `<see cref="..."/>`, `<paramref>` and `<typeparamref>` references when helpful. Do not fabricate return values, exceptions or guarantees. Use equivalent language-appropriate documentation for non-C# code.
- Documentation is part of the change, not a separate optional follow-up. On additions document new APIs and helpers; on changes update affected descriptions, parameter/return/exception contracts, units, examples and cross-references in the same patch; on removals or renames remove stale comments and references and update callers' documentation. Preserve accurate existing documentation unless correction is needed. Review related README/specification/target statements and tests for consistency; escalate a contract conflict rather than rewriting it to fit a bug.
- Frozen measured source, source-hash/line-range manifests, archived research data, third-party and generated files are exceptions to inline documentation edits. Explain their purpose, inputs and outputs in companion documentation; keep the original files byte-identical unless an explicitly approved research revision establishes a new baseline and comparability implications.
- Explain non-obvious invariants, units, ownership, failure/trap behavior and algorithmic choices where the implementation supports them. Avoid comments that merely repeat a name or claim behavior not implemented. Update affected comments alongside future code changes.
- Keep documentation-only milestones separate from semantic changes. Use [the documentation audit](verification/documentation/README.md) to verify declaration coverage, preservation of existing comments and unchanged C# syntax tokens/significant trivia against the approved baseline, and run regression tests. Audit coverage does not establish semantic accuracy or replace tests or human review. Use the [structural XML contract audit](verification/documentation-contracts/README.md) on completed documentation-only scopes; update its manifest when adding files to the retrospective inventory. A passing structural check is not a substitute for reviewing the actual input/output, exception and lifetime contracts.
- Do not expand the scope to generated artifacts, vendored code or unrelated milestones. Record deferred areas and any limits of the verification. Check XML tag names against declarations, compile and inspect documentation diagnostics where practical, and report coverage gaps honestly. A separate retrospective audit may be needed for older summary-only comments; the stronger requirements apply immediately to new and changed code.
