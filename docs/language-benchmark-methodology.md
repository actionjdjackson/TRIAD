# TRIAD six-language benchmark methodology

**LB-1 · Draft 0.1 for review · 13 December 2026**  
TRIAD · C++20 · Python · Rust · Swift · Julia

## 1. Purpose and scope

How much source code and explicit checking does each language require to express the same task? Which differences remain when the implementations must preserve a particular arithmetic, control-flow or data contract?

The first study measures **source size and observable behavior**. It covers 14 lessons, 47 preset inputs and six implementations per preset, for 282 planned program cases. The comparison unit is a matched task and input. A preset is a variation within a lesson. It is not an independent experiment.

The primary endpoint is the number of non-whitespace Unicode code points in complete, task-equivalent programs. This measure reduces sensitivity to indentation and language-specific tokenization. It still depends on naming, literals and library choices. Report lines, characters and lexical tokens alongside it. Display every metric regardless of which language leads.

**Status.** This is a prospective protocol for the expansion. The original three languages’ results were already visible when it was drafted. Treat comparisons informed by those results as exploratory. Freeze the protocol, expected outputs, exclusions and analysis before examining the new languages’ scores. Record amendments with dates and reasons. No six-language results are claimed here.

## 2. Baseline and units of analysis

The companion [case manifest](TRIAD-LB1-cases.json) fixes the inputs and expected values. Its 47 identifiers use the lesson slug and one-based preset number. The [review register](TRIAD-LB1-review.csv) provides one row per planned task implementation. Its pending entries are not passes.

- Archive used for the original three languages — `TRIAD-Metrics-data.zip`, SHA-256 `d2756400c12eef62ec0e3e026dcaae1f0ee7af804757376a10c528e300ea0671`.
- Website checkout inspected — `5be1f1aebb2d136154c572c82b5baa64a132b682`. Each of the 141 source strings matched its archived file byte for byte. Recorded example values and error categories were checked against the manifest. This was a data audit, not a fresh execution of the programs.
- Keep the archived sources and original measurements immutable. Store corrections and semantic variants separately with content hashes. Record the actual compiler revision per run, independently of the website revision.

A case includes its source, dependencies, inputs, output contract, required behavior and test evidence. Count a complete standalone program once per preset. Record shared or generated code explicitly. An identical helper included in 47 standalone programs counts 47 times in the file total. Also report lesson-balanced summaries under §7.

## 3. Two comparison tracks

| Track | What must match | What may differ |
|---|---|---|
| A · Task | Inputs, required operation, observable values, output order and specified errors. Preserve the algorithm where the lesson teaches one. | Idiomatic syntax, native types, standard library calls and how values reach the result adapter. |
| B · Contract | Everything in A plus the named property under test, including specified edge behavior. | Implementation mechanism, provided the complete emulation is included, measured and labeled. |

Start with track A for every case. Add B when output agreement could hide a material difference. Reuse a source hash when the same implementation qualifies. Do not add a second copy to the 282-case denominator. When two different programs are necessary, report their sizes separately.

Examples of distinctions that matter:

- A signed integer can carry −1, 0 and +1. A restricted trit also has to reject invalid values at the defined boundary. Record whether rejection is static or dynamic.
- An exact rational and a ternary float can give the same sum. A rational qualifies for exact arithmetic on thirds. It does not establish equivalence to a finite ternary format with rounding and exceptional values.
- A named consensus function can compute the same answer as an overloaded operator. It does not by itself demonstrate lexical operator selection.

### Eligibility and implementation policy

1. Freeze the same literal inputs, operation sequence and output obligations in all languages. Require a computation from those inputs. Prohibit hard-coded results, precomputed lookup answers and special cases for the supplied inputs.
2. Use readable, idiomatic code. Follow each project's ordinary formatter and record its version and settings. Avoid deliberate compression, gratuitous wrappers, redundant checks or artificial line breaks. Preserve the published three-language snapshot. If a formatting rule changes, publish a separate six-language sensitivity run.
3. Allow the standard library in A. Where an algorithm itself is the task, implement that algorithm. Do not substitute a library sort or dictionary lookup. Disclose dependencies and library work. Keep third-party packages in a separately labeled variant, pin their versions and include any study-written helpers in the counts.
4. Include entry points, required imports, literals, helpers, error handling and output code. Exclude the external runner, diagnostic probes and tests. Never move a required conversion or algorithm into the runner to shorten a program. Report when the runner formats a returned value for one language while another prints it.
5. One reviewer writes the solution and a second reviewer checks it for natural syntax, correctness and symmetry where available. Otherwise label the review single-author. Resolve disputes before scoring and retain alternatives in the audit log.

## 4. Equivalence and validation

### 4.1 Result protocol

Build a language-independent expected result from the task specification. Validate it with a second method where feasible, such as a truth table, exact rational arithmetic, an independent sorting oracle or a reference key map. The TRIAD interpreter is useful for regression checking but cannot by itself define correctness for all six languages.

Capture build outcome, process exit status, stdout, stderr, returned value and type when available, plus any requested trace. Preserve raw artifacts. Normalize only the following:

- Convert CRLF to LF. Remove the single terminal newline added by a printing adapter. Preserve meaningful whitespace, embedded newlines and output order. Strip a CLI type suffix only through a documented language adapter. Preserve it separately.
- Compare integers and signed trits exactly. Treat Boolean and trit as distinct unless the task explicitly asks for a numeric predicate. Map ordering types to −1, 0 and +1 using the documented order.
- Compare strings by Unicode scalar sequence, without normalization. Distinguish character and string types in B. Use UTF-8 for source and result interchange.
- For lists, parse values and compare length, order and each element. For programs that both print and return, compare both observable parts. A process exit code is not a substitute for a numeric result.
- Require the specified error category and execution phase. Record an explicit guard, native trap and exception as different mechanisms. A nonzero exit alone is insufficient. A compile failure, incidental crash, timeout or failed assertion cannot pass as an expected runtime overflow.
- No global numerical tolerance. For exact thirds, check the canonical fraction or exact residual first when testing exactness. A permits the documented ten-significant-digit display. For future approximate tasks, freeze the reference, precision, rounding, exceptional cases and tolerances beforehand. For finite values use |x − reference| ≤ max(atol, rtol × |reference|). Report the actual errors too.

### 4.2 Case-level decisions

| Status | Decision rule |
|---|---|
| Pass | All required outputs and applicable probes agree. Expected overflow is a pass only when the required error occurs. |
| Fail | An implementation runs or builds incorrectly, returns a wrong value, chooses a forbidden branch or violates a required property. |
| Unsupported | The specified property cannot be provided within the stated track and dependency policy. Record the reason. |
| Blocked | A missing tool, configuration problem or resource limit prevents evaluation. Record the stage and logs. |
| Pending | No completed review yet. |
| Not applicable | A separately defined property has no meaning for this task. Justify and exclude from that property's denominator. |

Report A and B independently. For B, add a mechanism label such as native, standard library, explicit emulation or mixed. A passing preset without the required probes remains pending for B. Never encode unavailable data as zero.

## 5. Contracts for the 14 lessons

The following baseline cases are scored. Extra validation probes check the implementation and do not enter source-size totals. Record the exact probe inputs before expanding the suite.

| Lesson | Presets | A · Required outcome | B · Additional evidence |
|---|---:|---|---|
| Spaceship | 3 | Compare 10, 20 and 30 with 20. Return −1, 0 and +1. | Test equal and opposite extremes. Avoid overflow from subtraction. Check whether the result really has only three valid states. |
| Trit negation | 3 | Map −1, 0, +1 to +1, 0, −1. | Verify double negation on every trit and rejection of −2 and +2 at a restricted input boundary. |
| Checked integers | 3 | Add one to −4, 3 or 4. Return −3 or 4, or report overflow. | Test all nine two-trit values. Add a lower-bound underflow probe and an overflowing intermediate whose mathematical final value would fit. Require checks at the operation. |
| Trit conditions | 3 | Return 1 for either nonzero sign and 0 for zero. | Verify that a negative trit activates the body. Record whether a Boolean conversion is explicit. |
| Polarity branches | 3 | Select 7, 8 or 9 according to sign. | Instrument the selector and branches. Exactly one selector evaluation and one selected arm are allowed. |
| Lazy selection | 3 | Negative gives 3, zero gives 0, positive overflows. | Place observable counters or failing sentinels in unselected arms. Confirm they never execute. A guard applied only to the final value does not establish checked intermediate arithmetic. |
| Counted loop | 3 | Sum 1 through 3, 5 or 10 inclusively. | Preserve the loop. Validate the visited indices, including empty and single-element ranges. |
| Array copies | 3 | Copy [2,3,5], set the copy’s second element to 9, observe original 3, copy 9 and length 3. | Inspect both full arrays after mutation. Require independent observable values. Copy-on-write qualifies. |
| Exact thirds | 3 | Form one, two and three thirds by addition and compare the specified displays. | Verify exact values 1/3, 2/3 and 1 before display conversion. Classify compile-time rational, runtime rational and ternary float separately. A rounded sum of 1 alone is insufficient. |
| Custom algebra | 2 | On −1 and +1, ordered minimum gives −1 and consensus gives 0. | Check both operations on all nine ordered trit pairs. Separately test lexical override and restoration outside the scope. |
| Reaction direction | 5 | Reverse rate 100, tolerance 2. Forward rates 97, 98, 100, 102, 103 give −1, 0, 0, 0, +1. | For d = forward − reverse, compare d with ±tolerance inclusively. Test zero tolerance, a negative tolerance error and both orders of ±265720 with widened arithmetic. |
| Strings | 4 | Join, interpolate, count and index A😀B. Count three scalars and select 😀 at logical index 1. | Include a decomposed e plus U+0301 and a supplementary-plane scalar. Check scalar access, valid encoding and out-of-range handling. Translate index origins explicitly. |
| Ternary quicksort | 4 | Sort the four nonempty integer arrays and return the maximum as well. | Use a middle-index pivot rounded down, a three-way partition and explicit pending ranges. Check each partition invariant, permutation and sortedness. Preserve duplicate counts. Recheck values swapped in from the right. |
| Ternary search tree | 5 | Lookup car, cat, ca, dog and can in the fixed tree. Return 22, 55, 44, 33 and −1. | Match the fixed node layout and key depth trace. Left/right retain depth, equality consumes a character. Verify prefix termination and an empty link. This measures lookup only. |

For the sort, compare the pivot on the original active range, then verify less-than, equal and greater-than regions after partitioning. Unspecified order among equal elements is acceptable. For tree lookup, the independent key map may serve only as a test oracle. The current keys are ASCII. A broader Unicode tree study requires a separately fixed indexing convention.

## 6. Source measurements

Measure the exact UTF-8 source bytes that passed validation. Store SHA-256 before processing. Normalize CRLF and CR to LF for counting. Require comment-free canonical benchmark sources for consistency with the existing corpus. Keep teaching annotations in separate display copies. If annotations are retained in a later corpus, document a language-aware comment policy and rerun all six languages.

| Measure | Operational definition |
|---|---|
| Physical source lines | Count lines containing at least one non-whitespace character. Include braces, declarations, annotations and printed output. A final newline adds no line. |
| Characters | Count Unicode code points after removing LF. Include indentation, spaces, punctuation and literal contents. Count the source spelling of an escape. UTF-8 bytes and grapheme clusters are different units. |
| Non-whitespace characters | Count code points after dropping every whitespace character, including whitespace inside literals. Use one pinned Unicode whitespace classifier across languages. This is a descriptive count, never a source transformation for execution. |
| Lexical tokens | Count the language frontend’s nontrivia source tokens before parsing, expansion, lowering or optimization. Exclude whitespace, comments, line markers, indentation markers, EOF and synthetic tokens. Retain written delimiters, keywords, operators, literals and punctuation. |
| Dependency-adjusted size | Repeat all four measures after omitting standalone, explicit import or include declarations. Retain annotations, macros, alias definitions, module bodies, helpers and qualified calls. Record all exclusions. Do not compile the stripped diagnostic copy. |

Use complete programs as the primary view. Publish adjusted results next to them. Code that does not require an explicit import gets no artificial penalty or credit. When an import shares a statement with executable code, split it in the canonical source before freezing or mark adjusted size unavailable.

### 6.1 Token adapters

| Language | Adapter and validation requirement |
|---|---|
| TRIAD | Use the compiler’s initial source token list, excluding its EOF sentinel. Record the assembly hash. The current measurement helper accesses private compiler internals, so fail on interface changes. |
| C++20 | Retain the archived Clang raw-token method before preprocessing. Exclude verified whitespace and comments. Count directive tokens as written in the full view. Never count expanded system headers. |
| Python | Pin the Python version and use its tokenize module. Exclude comments, encoding, NL, NEWLINE, INDENT, DEDENT, end markers and empty tokens. Keep source f-string components emitted by that version. |
| Rust | Proposed adapter using a pinned Rust lexer compatible with the selected edition. State whether compound punctuation is split. Keep source macro invocations and exclude expansions. |
| Swift | Proposed adapter using a toolchain-matched SwiftSyntax token walk. Count present tokens only. Exclude leading/trailing trivia and missing recovery tokens. |
| Julia | Proposed adapter using a pinned JuliaSyntax lexical stream. Exclude trivia, end markers and parser-generated nodes. Record the treatment of operators, interpolation and macros. |

Before admitting a new adapter, test a small published fixture set covering unary minus, compound comparisons, decimal literals, non-ASCII strings, escaped quotes, interpolation, comments and imports. Maintain reviewed expected token lists. Reject lexical errors, skipped nontrivia spans and unexpected count drift. Retain token spans or dumps for disputed cases. Language-specific segmentation makes tokens a secondary measure. For example, a TRIAD interpolated literal may appear as one token while Python emits several.

### 6.2 Optional structural metrics

Only publish these after the frontend adapters can map equivalent constructs. Otherwise report unavailable.

- **Explicit conversions and safety checks** count written conversion operations and distinct programmer-written guards against invalid inputs or results. Record implicit checks separately. Do not count a shared guard once per dynamic execution.
- **Branching and nesting** count source decision sites and maximum nested decision or loop depth within a function. A multi-arm selection is one site. Record its arm count separately. Count short-circuit Boolean operators separately.
- **Cyclomatic complexity** for each connected function is E − N + 2, using edges and nodes of a control-flow graph with one entry and unified exit. Declare whether short-circuit and exceptional edges are present. Avoid comparing graphs from different optimization stages.
- **Helpers** count study-written function definitions other than the entry point. Report externally supplied functionality separately. Defer logical-statement comparisons until all six languages have a reviewed statement/expression mapping.

## 7. Analysis and reporting

**Primary comparison.** For each comparator L, divide TRIAD’s complete non-whitespace count by L’s count for each matched, passing A preset. Average the natural logs of those ratios within each lesson, then average those 14 lesson means and exponentiate. Every lesson contributes equally. A ratio of 0.90 means TRIAD used 10% fewer characters under this weighting. A ratio of 1.10 means 10% more. Report ratios to unrounded precision in data files and round only for display.

- Publish the primary figure only when all 47 paired cases pass and both measurements are positive. Otherwise show coverage and a clearly labeled exploratory complete-case estimate. Never replace a missing denominator with 1. Use the common intersection for an all-language chart and name excluded cases.
- Repeat the same paired analysis for each secondary metric and adjusted view. Show per-lesson ranges, paired differences and wins/ties/losses using exact counts. Use separate tables for A and B. Do not combine measures in a single leaderboard.
- Report the raw 47-file totals as a secondary view for continuity with the website. State that the five reaction presets contribute more files than the two algebra presets. Recompute the primary statistic leaving out one lesson at a time and report the range as a sensitivity check.
- These are deliberately chosen tasks. Neither the 47 presets nor the 282 programs represent independent samples of programming practice. Avoid general claims of language superiority or inferential significance from this corpus.
- Report feature mechanisms separately. More source characters do not necessarily mean more instructions, slower execution or lower readability.

**Worked check.** In the archived mixed quicksort preset, TRIAD uses 42 lines and C++ uses 34. With headers included, TRIAD uses 302 tokens and C++ uses 313. Excluding headers reverses the result, with C++ at 298 tokens and TRIAD unchanged. This illustrates why the measurement definition and all secondary results should accompany a headline statistic.

## 8. Optional execution study · separate protocol

The 47 tiny, literal-input programs support correctness and source comparison. Timing them as-is would confound compilation, startup, constant folding and printing. Before collecting runtime data, freeze a separate workload manifest with sizes, seeds, distributions, stopping rules, timeouts, result checksums and measured boundaries.

1. **Comparable work.** Use the same runtime-supplied input bytes and logical outputs. Verify equivalence before timing. Include input preparation or output formatting only in an explicitly labeled end-to-end test. Consume or verify results outside a kernel timer. Do not benchmark hard-coded constants or compile-time rational sums as runtime arithmetic.
2. **Separate modes.** Report clean build, fresh-process start-to-exit and warmed execution separately. Keep TRIAD reference execution, native compilation, TernaryVM simulation, interpreted code and JIT configurations labeled by actual execution path. Compare the same host workload and time boundary. Leave a mode unavailable if it cannot be isolated.
3. **Toolchain record.** Pin OS, machine, CPU architecture, compiler/runtime and library versions, flags, optimization and overflow settings, target, threads, power state, dependencies and source hashes. Record explicit safety settings for every implementation. Never disable required checks to obtain a speedup.
4. **Default sampling proposal.** On one controlled host, use 10 independent process blocks for warmed runs. Within each block randomize language order using a published seed. Warm each implementation for 15 untimed batches and collect 20 timed batches with a monotonic clock. Choose a common repetition count in a separate pilot so the fastest batch lasts at least 100 ms. Keep repetitions fixed per workload and reset mutable inputs consistently. Use 20 independent fresh launches for startup and 10 clean builds for build time, with documented dependency caches. Pilot changes require a protocol amendment before scoring.
5. **Timing statistics.** Divide each warmed batch duration by repetitions. Report the median of process medians, the median absolute deviation of those medians and the nearest-rank P95 of all batch times, clearly labeled. Report raw samples. Compare first-half and last-half medians within each process. Flag shifts over 10% and repeat under controlled conditions, retaining both runs. No silent removal of outliers. If uncertainty intervals are reported, resample paired process blocks, never individual inner-loop repetitions.
6. **Resource definitions.** Peak resident memory is peak process RSS in bytes under a named OS instrument. Cumulative allocation bytes and VM words are distinct. State whether executable size includes the runtime, dependencies and debug symbols. Count static instructions in a declared disassembly region and dynamic retired instructions through named hardware counters. Record unavailable counters as missing. Define branch events and memory traffic by the instrument’s units. Keep IR operations, simulated VM steps and physical CPU instructions separate.

The study cannot establish physical ternary speed, energy, density or chip area from software results. Any future hardware comparison needs its own measurement model and evidence.

## 9. Release checklist

- Freeze the specification, toolchains, inputs and metric adapters. Assign a version to every source or protocol change.
- Preserve the original sources and baseline. Populate the review register with exact execution commands, raw output locations, normalized observations, status and evidence links. Add rows for each B property or alternate implementation.
- Validate every program before admitting its measurements. Run boundary probes independently of the timed or counted source. Label generated, emulated and unsupported behavior.
- Export long-form rows keyed by suite version, lesson, preset, language, track, variant and source hash. Include metric name, unit, value, dependency mode, adapter version, eligibility and reason for any missing value.
- Check unique IDs, counts, source hashes, metric totals, adjusted counts and all chart values against the exported tables. Keep failures visible. Retain build logs, tool versions, timing samples, seed and environment records.
- Publish the reviewed methodology with the website metrics, source downloads and a change log. Separate historical three-language measurements from the first complete six-language run.

**First implementation milestone.** Reproduce the original 141 source measurements, then validate one representative Rust, Swift and Julia implementation each for polarity, checked overflow, thirds, Unicode and quicksort. Resolve adapter and contract issues before extending to the remaining presets.

## Supplemental comparison: uncounted loops (December 21, 2026)

The website adds a fifteenth illustrative lesson, separate from the frozen 14-lesson, 47-preset study. All six standalone examples visit the list `[3, 1, 4]` in order and are expected to print `3`, `1`, and `4` on separate lines. No explicit iteration counter is required. Counted-loop examples retain an explicit iteration variable.

The supplemental display counts nonblank physical source lines, Unicode code points excluding LF, and Unicode code points excluding whitespace (JavaScript `\s`). Its dependency-adjusted view removes standalone C++ `#include` lines; the other examples have no imports. Lexical token counts are unavailable, not zero. These are descriptive source-size measurements, not execution-time measurements. Execution of all six examples has not been independently verified. Do not include this lesson in the original aggregate statistics or change the original case manifest.
