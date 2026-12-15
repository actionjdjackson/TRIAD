# LANG-IO1A — Typed runtime entry arguments

**Status:** design candidate v0.1, December 14, 2026. No compiler changes or backend execution claims. Accept and commit this specification before implementation. Historical TB4R2C engineering evidence remains immutable. This proposal incorporates the request to include ternary floating point in the initial interpreter implementation.

## 1. Goals and non-goals

Compile source once, bind independently supplied values to a fresh execution frame and execute without changing compiled source, constants, or IR. The invocation contract is independent of OS, physical radix, CLI text and host word width. General-purpose language infrastructure is distinguished from benchmark-specific code, and its implementation cost will be reported separately in TB-4N.

The first target is the TIR interpreter. No new hardware ABI, general external function calls, stream I/O, mutable globals, asynchronous invocation, or FFI is implied. Parameterized implicit entry points, generic main, nominal/aggregate/reference input, char/string input and default/named arguments are deferred. Existing return types and rules remain unchanged; void and all existing scalar/value returns remain supported where they already work.

## 2. Source semantics

Extend existing explicit main: `func main(a: ti<12>, b: tf<18,9>) -> tf<18,9> { ... }`. Use the existing parameter declaration grammar, lexical scope and immutability/rebinding rules for ordinary function parameters. Main remains unique, nongeneric, subject to existing module and entry rules. No new reserved words. Parameters are required positional arguments, in declaration order. Distinct parameter names; no void parameter. No implicit main arguments in v1. Preserve all zero-argument programs, old CLI option parsing, module imports, algebra scopes and return checking. Use existing type aliases (float = tf<18,9>, other aliases only where already supported).

Initial input kinds: trit, bool, ti<N> (1..256), tf<P,E> (P=2..256, E=2..9). Bounds match the archived TIR type constructors. trit and ti<1> are distinct types despite identical numeric ranges. bool is distinct and admits only true/false (encoded 0/1 in the current TIR). Nominal enum input is deferred because nominal identity is erased in current TIR; do not accept it as a raw integer at the source boundary. Reject unsupported declared parameter kinds before execution. Internal block parameters retain their existing supported types, including buffers.

## 3. TIR and immutable program identity

Reuse the entry block's ordered `BlockParameter(Name, Type)` list as the sole in-memory entry signature. No ParamOp, synthetic ConstOp, per-input specialization or new general function-call IR. The entry block still has no incoming CFG edges; its parameters are SSA definitions at position -1, dominate reachable blocks and participate in existing name/type/dominance checks. Other block arguments keep their original meaning. `TirProgram.ReturnType` is unchanged. Expose a read-only/copy signature from `ValidatedProgram`, not its private graph or mutable backing arrays.

Canonical proposed text form:

```text
func @main(%a: ti<2>, %b: ti<2>) -> ti<2> {
entry:
  %sum: ti<2> = add %a, %b
  ret %sum
}
```

Illustrative SSA syntax; retain actual existing operation/terminator spellings in the implementation. Parser derives entry block parameters from the header, not two independent lists; entry block label is bare. Reject a second nonempty entry parameter declaration, malformed signature, duplicate names, void/unsupported entry types and all CFG edges targeting entry. Retain canonical old `func @main() ...` form and existing internal block parameter syntax. Existing previously invalid parameterized textual IR need not be accepted. Round-trip source emission/parser/validator with all argument kinds and unchanged zero-argument text. Older consumers must fail explicitly on a nonempty signature rather than silently miscompile. No new serialization protocol or wire encoding is implied.

## 4. Invocation API and trust boundary

Proposed C# API (names may change with review): `RunWithArguments(ValidatedProgram, IReadOnlyList<TirValue>, ...existing execution options...)`, with optional raw-program overload that validates first. Preserve `Run(program, ...)` and `Run(validated, ...)` overloads; they are equivalent to invoking with zero arguments and must reject a nonempty signature. Avoid ambiguous overloads with positional budgets or named output. A separate general input factory parses text or constructs from exact integer/rational inputs using the declared type. It must not know B01/B02/B03.

1. Validate/snapshot IR independently of invocation. Check supported signature and target capabilities.
2. Check arity, snapshot input list, validate every argument in declaration order, including unused ones. Concurrent mutation during snapshot is unsupported. No output, instruction execution or allocation visible to the program before all arguments pass.
3. Revalidate raw `TirValue` at trust boundary: type equality (not merely range); integer/bool payload only, checked range; float payload required with exact format and no text; reject default, malformed, void, mismatched, mixed payload, missing float or noncanonical float representations. Existing `TirValue` public constructor/init means trusting Create alone is insufficient. Validate the immutable float kind/fields against canonical representation (finite constructor or explicit special factory). No implicit type conversion. Snapshot/copy value list; immutable scalar/float values may be shared. Do not mutate caller list or program.
4. Initialize a fresh per-invocation `RuntimeValue[] incoming` from validated inputs, using existing interpreter block binding. Fresh SSA dictionary, memory state and budgets per run. No changes to compiled artifact even after failures. Existing branch execution and return semantics unchanged. Return typed `TirValue` or void, with no use of return value as process exit code. No new thread-safety promise for custom arithmetic backends or output writers.

Logical ABI: ordered type-tagged immutable values in a fresh frame, with declared return type and distinct failure outcome. Host direct invocation accepts exact typed values only. Separate exact mathematical construction may be provided for arbitrary precision integer or rational input. Do not conflate text parsing, numeric conversion and typed invocation.

## 5. Ternary float boundary semantics

Use existing `FloatFormat`, `Rational`, `FloatRounder`, `TernaryFloat` and `TirValue.FromFloat`; do not route through double/float, binary machine words or host locale. A finite float denotes M × 3^(e-(P-1)), with existing normalized significand range, subnormals only at Emin and unique zero (M=0,e=Emin). Emax+1 is reserved for existing special encodings. Preserve `Finite`, `PositiveInfinity`, `NegativeInfinity`, `NaN`; no signed zero or NaN payload extension.

Two separate paths:

* Exact typed host input: accepts a canonical `TernaryFloat` of precisely the signature format; never rounds a second time or implicitly changes precision. Explicit NaN and infinities are valid float values, not integer overflow. Reject malformed/mismatched typed values.
* Numeric construction from a finite rational/CLI decimal: parse exactly into a rational, compare absolute magnitude with largest finite value H × 3^(Emax-(P-1)), reject finite inputs above that bound (even if nearest rounding would produce maximum finite). Otherwise round once with existing EvenRank mode. Inexact finite values are allowed; gradual underflow and rounding to canonical zero are allowed, not silently truncated. This is an explicit floating-point conversion policy, unlike integers, which require exact representability. Input conversion rounding is fixed and independent of lexical `@rounding` annotations inside main. Existing arithmetic rounding modes and arithmetic overflow-to-infinity semantics are unchanged. Explicit `nan`, `+inf`, `-inf` are allowed at CLI only for float types. Input-range failure cannot be confused with arithmetic infinity. No new exception for ordinary floating arithmetic overflow.

The finite-range policy and fixed EvenRank conversion are design decisions, not preexisting entry semantics. Rationale: predictable cross-host input behavior, reject accidental finite overflow while preserving deliberate special values. A future explicit rounding option or exact-only rational constructor may be added via versioned extension, not hidden ambient state. Never parse exact typed host input through text just to invoke. Existing `DecimalRational.Parse` handles fixed-point decimal; scientific notation is deliberately deferred in this initial CLI grammar (can be added with exact rational parsing and bounded exponents). Host exact rational path may express 1/3 without loss. Support resource limits for external text conversion: proposed maximum 32,768 ASCII characters per numeric token before allocating arbitrary-precision values; classify limit failure distinctly, not as arithmetic overflow. This covers the documented format ranges without requiring unlimited hostile input. No host binary float convenience conversion in v1.

## 6. CLI transport and failure semantics

`triad run file.triad [existing options] -- arg1 arg2 ...` and `triad run file.tir --tir -- ...`. Only run accepts argument separator; after first `--`, tokens are values, including signed values; before it preserve legacy options and max-steps positional parsing. Empty list accepted for zero-argument entry. `check` and `emit-tir` validate parameterized source with no values. Native emit/build must reject unsupported signature, never generate a bogus executable. CLI may compile at each invocation, but typed host tests must reuse the same validated artifact. Existing `--float-format fraction` prints exact rational for finite results; special values use current display convention.

Integer/trit: ASCII `[+-]?[0-9]+`, arbitrary precision parse, check signed range (3^N-1)/2. Bool: exact `true`/`false` (no numeric coercion). Float: `[+-]?(digits(.digits?)?|.digits)` with at least one digit, or the exact special strings above; invariant culture, no whitespace or separators. Arity first, then parse/construct each argument left to right; no body effects until all accepted. The transport checks grammar and size; common runtime factory performs semantic validation. Strict input errors are not program errors.

Proposed stable categories: `ArgumentCount`, `ArgumentParse`, `ArgumentLimit`, `ArgumentType`, `ArgumentRange`, `UnsupportedEntryType`, `UnsupportedEntryTarget`, `ExecutionOverflow`, `ExecutionTrap`, plus existing compile/validation errors. Typed exception or equivalent structured error with stage and argument index where applicable. CLI preserves exit 0 success, 1 execution trap, 2 input/compile/usage/unsupported target. Preserve historical zero-argument diagnostic text exactly where frozen probes depend on it. New parameterized route exposes stable failure code (e.g. opt-in machine diagnostics to stderr, design IO1D); no trace fabrication, no stdout error/result confusion, and no classifying arbitrary exit 1 as overflow. Arithmetic overflow after prints preserves those prints. Do not alter ordinary float overflow-to-infinity into a trap. Unexpected implementation faults remain failures, never successful semantic outcomes.

## 7. Backend capability and physical ABI

| Target | IO1 first implementation | Future work |
|---|---|---|
| TIR interpreter | All four input kinds | Verified repeated execution |
| TernaryVM | Reject nonempty entry signature | Define entry frame, argument storage, validated load and typed return/trap mapping |
| REBEL-6 native | Reject nonempty entry signature | Agree register/stack layout and exact ternary representation against target specification |
| RV32I/R2R | Reject nonempty entry signature | Multiword representations and ABI adapter, with explicit width limits |
| MacOS ARM64 / C / LLVM / C# AOT | Reject nonempty entry signature | Target calling convention and exact type/float representation |
| Future multi-radix hardware | No implementation claim | Logical ABI lowered per target, explicit capability negotiation |

Reject at every public backend entry point (including direct APIs that bypass CLI), before emission/build/execution; audit tools, exporters, optimizer and arithmetic backends for assumptions about empty entry. Do not reject ordinary parameterless programs merely for this feature. Future ABI specifies ordering, alignment, register/stack spill, multiword width, trit digit encoding, float significand/exponent/special encodings, ownership, trap reporting and representation conversion. A target that cannot represent tf<P,E> must reject it or use a separately verified software representation; never silently substitute IEEE float. No physical word/register layout frozen until target details are verified. Internal arithmetic plugins are distinct from whole-program backends: test or explicitly gate when capability uncertain.

## 8. Implementation sequence and acceptance

IO1B: TIR text/parser/validator/signature + interpreter binding, checked value factory; tests for raw malformed values, exact float payload, no side effects, immutable artifact, repeated invocations and backend rejection. IO1C: frontend lowering of explicit main parameters, preserve all old syntax and entry/module rules. IO1D: CLI and public invocation diagnostics, exact decimal conversion and typed host tests. IO1E: target capability audit and documented backend status; actual VM/hardware implementation is separate unless explicitly scoped. IO1F: fresh regression + TB2 183, native TB3A 178, native negative controls 7/7 (163 observations, 119 violations, 44 unaffected), original historical locks verified; then TB4N. Follow frozen charter, no change to old oracle. Use separate evidence directories, preserve failures. Baseline regression was 1145 passed, 1 skipped, 0 failed; verify identity of prior skip. Baseline checkout `579f1b35cca7441542b297eb40582b1b933818ac`, anchor commit `dc6f547` per user log. Review all historical revision entries before edit.

Tests in `acceptance-tests.md` supplement, not replace, the frozen charter. No minimum conciseness improvement required. Native means first-class language/TIR arguments here, not a claim of physical ternary execution.

## 9. Source review / limitations

Reviewed archived `TRIAD-EP1-source.zip`: `src/TIR.Core/Ir.cs`, `Interpreter.cs`, `Validator.cs`, `Memory.cs`, `FloatExecution.cs`; `src/TIR.Text/TirParser.cs`; `src/TRIAD.Float/DecimalRational.cs`, `FloatingPointTypes.cs`, `FloatRounder.cs`; compiler `TriadCompiler.cs`, `TriadAlgebras.cs`, `TriadConstants.cs`; `src/TRIAD.Cli/Program.cs`; frozen `TB4R2C/lang-io1-acceptance.md`. The interpreter already binds block parameters from `incoming`, initialized empty; validator rejects entry parameters and predecessors; parser currently insists on empty function header. Current TIR supports float values and existing exact rounding. Archived source predates some later frontend work, so verify actual tagged checkout before editing; no current repository access, no C# compilation or new benchmark execution performed here. API names, diagnostic syntax and target mapping are proposals, not claims of existing behavior.
