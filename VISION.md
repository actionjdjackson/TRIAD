# TRIAD vision

TRIAD aims to make ternary computation practical: a readable, statically typed language in which balanced-ternary numbers, three-way decisions, and explicitly selected algebras are first-class tools. Programs should retain their specified meaning across the reference interpreter, conventional processors, and supported ternary machines.

TRIAD is also a research platform. It should make it possible to compare implementations, explain their tradeoffs, and reproduce results without assuming that ternary hardware is always faster or more efficient.

## Principles

1. **Explicit meaning.** Keep bool, numerical trit, ti<N>, and tf<P,E> distinct. Widths, conversions, overflow, rounding, and algebra selection must have documented semantics.
2. **Readable source.** Preserve the established func, let/var, optional statement-ending semicolons, explicit imports, qualified names, private-by-default declarations, and public exports. Three-way branching should express three-way problems directly.
3. **One semantic foundation.** Lower source into statically validated typed SSA TIR. Validate types, control flow, dominance, block arguments, and effects before execution. Preserve observable evaluation order, traps, and budgets.
4. **Honest portability.** A target selects an implementation, not a new interpretation of the program. Reject unsupported features clearly. Source support, TIR support, assembly acceptance, and machine execution are separate claims.
5. **Value semantics first.** Preserve existing arrays' copying rules, immutable text, and value structs. New memory representations must implement those rules rather than silently introduce aliasing.
6. **Evidence before performance claims.** Compare results and traps against the reference interpreter. Report target/tool versions and distinguish instruction counts, switching proxies, timing, and measured energy.
7. **A shared, reviewable project.** Decisions, contracts, tests, and work items live in the repository and GitHub, not only in any assistant's chat history.

## Current foundation — December 10, 2026

Baseline: commit e1d3e5b. This is an implementation snapshot, not a new language-version declaration.

- Source supports typed scalars and ternary floats, bool short-circuit logic, polarity control flow, lexical algebra scopes, enums, arrays, text, modules, value structs, methods, and statically resolved protocols within documented limits.
- TIR provides typed SSA, validation, checked scalar operations, typed buffers, and bounded reference execution.
- The Apple Silicon path supports host execution, including a NativeAOT path for richer features; it is not direct REBEL6 execution.
- Program RV32I emission and the RV32I-to-REBEL6 compatibility harness share an emitter. The RV32I path supports bounded scalar TIR buffers; scalar spilling remains in its disjoint 2,032-byte frame region. Source-array memory is not yet implemented on these targets.
- Direct native REBEL6 emits assembly for the pinned Workbench ISA. Assembly/encoding checks exist; matching native execution is still unverified.
- The recorded stack-spilling validation passed 855 tests and 873 dual-simulator cases. These are dated results, not a promise that every future checkout has been tested.

See [language implementation](docs/language-spec.md), [conformance](docs/v0.3-conformance.md), [target contracts](docs/targets.md), [RV32I consolidation](docs/rv32-consolidation.md), and [stack convention](docs/rv32-stack-spilling.md).

## Near-term direction

Establish a current capability matrix and repeatable validation; design target memory layouts; implement checked scalar buffers and then source-array operations on the RV32I compatibility path. In parallel, establish a matching native REBEL6 execution harness. Native stack spilling depends on verified native memory semantics.

Subsequent design work covers runtime calls and aggregate ABI, explicit float implementation policy for integer-only targets, better diagnostics, and reproducible research workloads. Each design must resolve its contract before implementation depends on it.

## Not promises

This vision does not promise full feature parity today, an upstream simulator release date, physical-hardware validation, a production operating-system ABI, or automatic ternary performance advantages. Inheritance for value structs, dynamic dispatch, arbitrary-radix/quantum targets, a package ecosystem, and a new logical ternary type are not silently approved by this roadmap.

Existing numerical trit condition rules remain unchanged: ordinary if/while activates on either nonzero polarity. Trit.False is -1, not Boolean false. Changing that behavior requires an explicit language decision.

## Decisions and completion

GitHub issues track work and dependencies; repository documents define contracts. A design issue is complete when its decision, alternatives, limits, and test plan are reviewed and recorded. An implementation issue is complete when code, positive and negative tests, applicable execution evidence, and documentation agree.

Historical drafts and chat transcripts are design inputs. New semantic decisions must explicitly identify what they supersede. Do not resolve conflicting specifications by guessing.

Start with the [shared roadmap](docs/roadmap.md) and [contribution guide](CONTRIBUTING.md).
