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
