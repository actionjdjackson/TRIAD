# Statement endings, loops, and modules

## Optional end-of-line semicolons

Both forms compile:

```triad
var count: ti<12> = 0
count++
count += 2; print(count)
```

A newline ends a complete statement. Semicolons separate statements on the same line and remain valid at line endings. In v0.6.3, `}` also terminates a simple statement: `if ready { return 1 }` is accepted. Braced declarations/control-flow bodies need no trailing semicolon. Empty `;` statements are not supported.

Inside parentheses and brackets, newlines are whitespace. A trailing operator, comma, or member-access dot permits continuation. Put parentheses around an expression whose next line begins with an operator:

```triad
let a: ti<12> = 1 +
    2
let b: ti<12> = (
    a
    + 3
)
```

A next-line `(`, `[`, or `.` does not attach to a completed expression outside delimiters. A value-bearing `return` requires its value to **begin on the same line**; use `return (` for a multiline return expression. Comments and blank lines do not change these rules. LF and CRLF line endings are supported. This rule is specific to TRIAD source; textual TIR is unchanged.

File defaults `@algebra(Name);` and `@rounding(Mode);` retain their explicit semicolon: it distinguishes a file default from an attribute on the following function. Block/function attributes do not have a semicolon. `@target(Target)` and `import Name` accept either a newline or semicolon.

## Counted for loops

```triad
func main() -> ti<12> {
    var total: ti<12> = 0
    for (var i: ti<12> = 1; i <= 10; i++) {
        total += i
    }
    return total
}
```

The result is 55. Both header semicolons are mandatory, even across line breaks. The initializer executes once; the condition is tested before each iteration; the update executes after the body completes normally. Returning or breaking from the body skips the update; continuing runs it once. Conditions accept bool or trit using the existing nonzero activation rule. Overflow checks, lexical algebra selection, and execution limits remain in force.

The initializer permits a typed `let`/`var` declaration or assignment to an existing local. The update permits assignment, compound assignment, or statement increment/decrement on a local. Header clauses may be omitted: an absent condition means `true`. Body-local variables are unavailable to the update. Initializer declarations remain scoped to the loop; changes to pre-existing variables survive the loop. Shadowing is still rejected. All clauses are type-checked, including an update after an always-returning body.

`for item in arrayOrString` keeps its snapshot iteration semantics. These forms support [break and continue](loop-control.md). The compiler still conservatively requires a return after a potentially falling-through loop, including `for (;;)`, rather than proving nontermination.

## Integer range loops

```triad
for n in 1...24 {
    print(n);
}

for n in 1..<24 {
    print(n);
}
```

The closed range `start...end` includes both endpoints. The half-open range
`start..<end` excludes the upper endpoint. Both advance by one in ascending
numerical order. If the start exceeds the end, the loop is empty. Equal endpoints
give one iteration for a closed range and none for a half-open range.

Bounds can be runtime expressions. They evaluate exactly once, from left to
right, before the first iteration, following ordinary expression and algebra
rules. Subsequent changes to the variables used as bounds do not affect the
iteration. The loop variable is immutable and local to its body, and cannot
shadow an existing name.

Bounds require a matching non-nominal `ti<N>` type, with the same contextual
width inference as ordinary integer comparisons. A typed bound supplies the
width for an untyped literal; if neither bound supplies a type, the default is
`ti<12>`. Different concrete widths require an explicit conversion. Other
types, including trit, bool, floats and enum values, are rejected.

Range iteration itself uses standard checked integer comparison and increment,
independent of custom algebra operators. On the final inclusive value, the loop
exits without incrementing, including when the upper bound is the largest
representable integer. `continue` advances exactly once or exits at that final
value. `break` and `return` exit without advancing.

These forms are specific to the `for ... in ...` header. Standalone range
values, descending ranges and custom strides are outside this feature.
Existing counted loops and array/string snapshot loops are unchanged.

The frontend lowers ranges to ordinary TIR blocks, scalar block parameters,
`tcmp3`, `switch3` and checked addition. No intermediate array is allocated,
and no new TIR operation or VM instruction is required. Existing backend
width and instruction restrictions still apply.

Run [the example](../examples/triad/range-loops.triad) with:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/range-loops.triad
```

## Explicit imports and exports

`Chemistry.triad`:

```triad
func CompareRates(forward: ti<12>, reverse: ti<12>, tolerance: ti<12>) -> trit {
    return BandedComparison(forward, reverse, tolerance)
}

public func ReactionDirection(forward: ti<12>, reverse: ti<12>, tolerance: ti<12>) -> trit {
    return CompareRates(forward, reverse, tolerance)
}
```

`reactions.triad`, in the same directory:

```triad
import Chemistry

func main() -> trit {
    return Chemistry.ReactionDirection(12, 10, 1)
}
```

The compiler lowers this example to the existing `tcmp.band` instruction. The result is +1; the inclusive band gives 0 when the rate difference is within ±tolerance. Negative tolerance still traps.

Rules:

- `import Name` loads `Name.triad` beside the entry file. Names are ASCII identifiers; symbols are case-sensitive. There are no search paths, package downloads, aliases, wildcard imports, or nested module paths.
- Imports apply to their entire file. Each file must directly import every module it references; imports are not transitive or re-exported. Duplicate and circular imports are errors. A shared dependency is loaded once.
- Plain `func` is private to its defining file. `public func` exports a function. External calls must use `Name.Function(...)`; importing does not inject unqualified names into the caller.
- A function resolves helpers, imports, algebra definitions, and rounding settings in its defining file, regardless of the caller. Distinct modules may have identically named helpers or algebras. Algebra definitions themselves are not exported.
- In-scope variables take precedence over module names for member access; avoid giving a variable the same name as an import when qualified calls are needed.
- Only the entry file requires a parameterless scalar- or void-returning `main`; it may be private or public. Imported files need no main. Only the entry file may declare `@target`.
- Every definition in every imported file is checked, even when unused. Errors preserve the defining file, line, and column.

Calls still use bounded, nonrecursive inlining into one validated TIR function. Imports are compile-time sibling-file resolution, not a runtime module loader or separate object-file linking. Typed `public const` exports are supported; mutable globals, overloads, package management, and separate compiled modules are not. Struct and protocol member visibility follows the rules in [value structs](value-structs.md). [Void functions and standalone call statements](void-functions.md) are supported. The existing limit of 32 nested call expansions and 100,000 compilation instructions/blocks applies to the combined program. Loading is limited to 64 source files, import depth 32, and 100,000 source characters per file.

## APIs and running examples

`TriadCompiler.CompileFile(path)` reads the entry and imported sibling files. All CLI source commands use it. `Compile(text, sourceName)` remains an in-memory API with no implicit filesystem reads; imports require its optional `Func<string,string> moduleResolver` argument, which receives the bare module name and returns its source. Resolution is cached for one compilation.

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/counted-for.triad
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/modules/reactions.triad
dotnet run --project src/TRIAD.Cli -c Release -- emit-tir examples/triad/modules/reactions.triad
```

The first example returns 55. The second prints reverse, stable, and forward classifications and returns 0. Use `Chemistry.triad` as a library, rather than running it as an entry program.
