# TRIAD v0.5.1 — Implemented Feature Inventory

**Basis:** Source and MSTest files included in the TRIAD v0.5.1 repository snapshot. This is an inventory of code paths present, not a claim of formal language completeness. The user reported that their local `dotnet test` passed before the enum extension.

## Compiler and source syntax

- **Typed SSA front end:** TRIAD source is parsed, type-bound, lowered to TIR text, parsed into a TIR program, and validated as typed SSA. `TriadCompiler.Compile` accepts source text; `CompileFile` resolves sibling `.triad` files. (`TriadCompiler.cs`, `TriadModules.cs`.)
- **Source conventions:** `//` line comments; newline-terminated statements or semicolons; semicolons required in counted `for` loop headers. `let` is immutable and `var` mutable; declarations currently require an explicit type. (`TriadCompiler.cs`.)
- **Types:** `trit`, `bool`, `ti<N>` (1–256), `tf<P,E>` (precision 2–256, exponent width 2–9), default `float` aliasing `tf<18,9>`, `char`, `string`, one-dimensional `[T]` arrays, and `void` function returns. No nested arrays. (`TriadCompiler.cs`, `TriadArrays.cs`.)
- **Expressions and flow:** Integer and decimal/scientific numeric literals, arithmetic, relational and `<=>` comparisons (float `<=>` intentionally rejected), unary signs/negation, `if` with optional `else`, explicit trit branches `-=>`, `0=>`, `+=>`, ternary `:` selection, `while`, counted `for`, and collection/string iteration. (`TriadCompiler.cs`, `TriadArrays.cs`.)
- **Functions:** Typed `func` declarations, `return`, parameter passing; calls currently expand into SSA blocks with recursion/depth limits. `print` is present. (`TriadCompiler.cs`, `TriadAlgebras.cs`.)
- **Text and collections:** Character/string literals, Unicode and escapes, string interpolation, concatenation, string indexing/count; array literals, indexing, `.count`, push/pop and indexed assignments, where supported by the frontend. (`TriadText.cs`, `TriadArrays.cs`.)

## Modules, visibility, and constants

- **Filename-based modules:** `import Math` loads `Math.triad`; no separate `module Math` declaration is necessary. Explicit qualified `Math.symbol` lookup; missing, circular and duplicate imports diagnosed. (`TriadModules.cs`.)
- **Public functions:** Functions are private by default; `public func` makes functions callable from an importing module. (`TriadAlgebras.cs`.)
- **Typed constants:** `const` and `public const NAME: Type = expression`; duplicate definitions and invalid initializers produce source-located diagnostics. Qualified values such as `Math.PI`, `Math.E`, and `Math.TAU` are bound to their declared types. (`TriadConstants.cs`.)
- **Constant-expression evaluation:** Numeric literals, references, parentheses, unary `+`/`-`, and binary `+`, `-`, `*`, `/`, with declaration-time rounding, overflow/type validation, circular reference checks and zero-division diagnostics. This is not general function evaluation. (`TriadConstants.cs`.)
- **Float constants:** Decimal source literals are interpreted as exact decimal rationals and rounded into a declared ternary floating-point format; the bound canonical result lowers to typed `fconst` with exact rational operands, without binary `double` conversion. (`TriadFloats.cs`, `TriadConstants.cs`, `TriadCompiler.cs`.)

## Algebras, rounding, and backends

- **Operator algebras:** Algebra declarations, inheritance with `extends`, `override`, selected operator implementations, compile-time lexical `@algebra(...)` context and `@rounding(...)` context. Operator bodies are expanded into typed TIR. No general arbitrary user operator syntax or full mathematical-law proof system. (`TriadAlgebras.cs`.)
- **Floating-point reference:** The dedicated `TRIAD.Float` library implements canonical balanced-ternary floating-point encodings, exact-rational rounding with two experimental tie policies, and arithmetic helpers, with dedicated MSTest coverage. (`src/TRIAD.Float`, `tests/TRIAD.Float.Tests`.)
- **Targets:** `@target(REBEL6)`, `@target(RV32I)`, `@target(MacOS_ARM64)` and target-specific emission paths are implemented, subject to each backend's supported instruction subset. This does not imply every TRIAD feature can compile natively on each target. (`TriadTargets.cs`, `src/TIR.Core`.)
- **TIR:** Typed SSA blocks, block parameters, validation, interpreter, textual parser, and multiple backend experiments. (`src/TIR.Core`, `src/TIR.Text`.)

## Known limitations / not yet established

- No full nominal enum typing in v0.5.1 (enum extension tracked separately in v0.6).
- Compile-time evaluation is deliberately restricted to supported arithmetic and constant references.
- Arithmetic-algebra semantics and float rounding policy are subject to ongoing research.
- Not all proposed v0.3/v0.4 language features have complete frontend support; this document distinguishes source implementations from aspirations.
- Local `dotnet test` success was reported for v0.5.1. This inventory was not independently executed in the packaging environment.

## Verification

From the repository root:

```bash
dotnet build TRIAD.slnx
dotnet test TRIAD.slnx
```

Important implementation tests include `TriadTypedConstantTests`, `TriadSyntaxModuleTests`, `TriadFloatTests`, `TriadAlgebraTests`, and backend-specific test classes in `tests/TIR.Tests`.
