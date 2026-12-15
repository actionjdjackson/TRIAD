# IO1 design-level test inventory

All tests below are planned, not executed. Assert exact type/value and stable failure category; verify body output remains empty on every construction/parse/type failure. Add native tests to the full frozen acceptance charter.

| Test | Expected |
|---|---|
| Zero-argument old explicit and implicit programs | Same output/diagnostics/TIR behavior |
| ti<2> addition, 3 and 1 | 4, type ti<2> |
| Same artifact, 3 and 2 | ExecutionOverflow |
| Same artifact, 5 and 1 | ArgumentRange, no body effects |
| Same artifact, -4 and 4 | 0; identity unchanged after success and failures |
| Wrong arity, surplus or absent | ArgumentCount |
| Typed trit vs ti<1> or bool vs ti<1> | ArgumentType even when numeric value equal |
| Raw malformed TirValue, wrong payload, default, out-of-range | Rejected before execution |
| ti<256> max/min and one beyond each | Exact range check without machine word narrowing |
| Valid selector 0 plus invalid unused start | ArgumentRange before body |
| Multi-block entry, loop, nested scopes, trace | Existing SSA, lazy evaluation, scope behavior |
| Entry predecessor or duplicate SSA definition | Validation rejection |
| Non-entry block with buffer param | Existing behavior preserved |
| Source and TIR parameterized signatures | Parse/emit/validate round trip; header is single source of entry list |
| Unsupported entry type or generic main | Compile/validation rejection |
| Each unsupported backend direct and CLI APIs | Explicit rejection; zero-arg controls still pass |
| CLI signed args, legacy max-steps and --float-format | Unambiguous delimiter, old behavior |
| CLI missing or extra args; malformed text; token limit | Stage-specific failure |
| Two distinct calls with same validated program and fresh output | No leaked state; program identity unchanged |

## Floating point

For tf<2,2>: P=2, E=2, H=4, L=2, Emin=-4, Emax=3; smallest positive subnormal 1/243, maximum finite 36. Existing exact rational formula is M × 3^(e-(P-1)). Test input using identity function returning its typed input, then separately verify arithmetic/classification.

| Input or operation | Expected |
|---|---|
| decimal 1.5 -> tf<2,2> | 4/3, finite; no binary conversion |
| decimal 2.5 -> tf<2,2> | 3, even-rank tie |
| decimal -2.5 -> tf<2,2> | -3, symmetric even-rank tie |
| decimal 0.001 -> tf<2,2> | canonical zero |
| decimal 0.003 -> tf<2,2> | 1/243, subnormal |
| decimal -0 -> tf<2,2> | canonical zero |
| decimal 36 -> tf<2,2> | maximum finite |
| decimal 36.1 -> tf<2,2> | ArgumentRange even if nearest rounding would give 36 |
| decimal -36.1 -> tf<2,2> | ArgumentRange |
| nan, +inf, -inf | corresponding canonical special kind |
| typed exact float, rational 1/3 | preserves matching canonical payload, no second rounding |
| wrong P or E; float type with integer payload | ArgumentType |
| bool or ti supplied for float parameter via typed API | ArgumentType |
| float literal text 1e3, 1,5, . or nan for integer | ArgumentParse in v1 grammar |
| tf<18,9> alias float, mixed trit/float, wide tf<256,9> | exact format/range validation, correct execution |
| entry with different @rounding annotations | same input conversion; body operation follows existing mode |
| maximum finite multiplied by itself | existing floating arithmetic infinity, not construction rejection |
| repeated invocation, including specials and finite errors | identical compiled IR, fresh frame |

Verify planned rational expectations independently using exact arithmetic; test actual implementation rather than merely factory mocks. Include nonbenchmark functions (e.g. sensor calibration and mixed typed selection). No ranking claims from these tests.


## Text input (v0.2)

Test typed host and CLI paths independently. Preserve existing return and print conventions. Inspect output by exact scalar sequence, not rendered glyph appearance.

| Case | Required behavior |
|---|---|
| char A, λ, 😀 (supplementary scalar) | Accepted, exact scalar preserved |
| char empty, AB, e + combining acute, multi-scalar emoji | ArgumentRange, no body output |
| string empty, whitespace, combining sequences, emoji, quotes, literal backslash | Exact sequence preserved, no normalization or source-literal interpretation |
| typed text U+0000 | Accepted for char/string, not required in raw OS argv |
| typed unpaired UTF-16 surrogate or missing text payload | ArgumentType, no output |
| raw malformed Unicode transport | ArgumentParse; never replace with U+FFFD |
| wrong char/string type despite equal payload | ArgumentType |
| text count at limit and one scalar above; combined across arguments | Accept boundary; ArgumentLimit above |
| same validated artifact invoked with differing text values | Fresh frame, identical artifact |
| old Unicode text regression suite | No regressions |

## One-dimensional array input (v0.2)

Use actual runtime array operations and existing scalar/text result types. All failure tests must verify no body execution/output; include a leading print in invalid-input test bodies. Exercise at least one real nonbenchmark reduction or indexing operation for each distinct element family, and the `float` alias.

| Case | Required behavior |
|---|---|
| `buf<trit>`, `buf<bool>`, `buf<ti<2>>`, `buf<tf<2,2>>`, `buf<char>`, `buf<string>` | Exact signature round trip and correct element loads |
| `[float]` and `[tf<18,9>]` | Same signature; exact format, no binary rounding |
| `[]` of every supported element family | Valid typed length zero; no inference from values |
| `[ti<2>]` values -4, 0, 4 | Correct values and length |
| Invalid last element 5, even if unused | ArgumentRange before output, argument and element index |
| Typed array declared ti<1>, expected trit; wrong element in matching declared array | ArgumentType; exact nominally distinct TIR type |
| Float array with inexact decimal, subnormal, specials, finite overflow | Same boundary rules as scalar float; no intermediate double |
| Text array with empty string, astral char, escaped NUL and combining sequence | Exact values; char count and Unicode rules enforced |
| Same host array supplied to two parameters, modify one local/runtime buffer | Other remains unchanged; original caller array unchanged |
| Repeated invocation after body mutation, overflow or invalid input | Fresh data, no leaked frame state; artifact identical |
| Zero cells/allocations budgets, empty and nonempty arrays | Empty counts as allocation; reject insufficient budget before body |
| Multiple arrays, total cells/allocations equal budget and one over | Exact collective limit, no narrowing/wrap; ArgumentLimit above |
| Program allocates after input binding | Existing memory budget reduced by input allocations; runtime exhaustion is ExecutionTrap |
| Mixed scalar + array + text, with later invalid argument | All-or-nothing validation; no body effects |
| JSON wrong token kind, nested array, object, null, trailing comma, exponent notation | ArgumentParse or documented type failure; no coercion |
| JSON invalid surrogate escape, valid paired escape | Reject malformed; valid pair preserved as one scalar |
| JSON special strings in float array and numeric strings in integer array | Only explicit float specials accepted |
| Oversized raw JSON, numeric token or aggregate text count | ArgumentLimit before unbounded allocation; no truncation |
| Source-level enum/struct or arrays thereof, nested arrays, main array return | Compile/validation rejection; existing ordinary functions unaffected |
| Backend direct and CLI routes, each supported signature type | Unsupported parameterized route explicitly rejected until implemented |

### Test execution order

1. IO1B1: test parser/validator and scalar/text typed invocation independently of TRIAD frontend. Add zero-argument compatibility tests and early rejection gates before enabling signatures.
2. IO1B2: test array preparation and memory isolation with direct TIR programs, including a raw TIR store to verify separate buffers and a language-level value-copy regression later in IO1C.
3. IO1C/D: test real frontend programs and CLI transport, mixed arrays/text/floats, stable structured failure stage/index and actual exact float conversions.
4. IO1E/F: audit all backend entry points; run full regression and unchanged historical/native benchmark acceptance tests. Keep array/text tests supplemental to, not replacements for, the 178 frozen runtime probes.
