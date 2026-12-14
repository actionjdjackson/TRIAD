# Optional entry points (LANG-EP1)

TRIAD supports two source-level forms of executable entry point: an explicit
`main` function and executable top-level statements. Both use the existing
typed TIR entry-point representation. An implicit entry point is not a global
variable scope or an interpreter-only scripting mode.

## 1. Selecting an entry point

An executable has exactly one entry point in the selected entry file:

- An explicit, parameterless, nongeneric `func main() -> Type { ... }`; or
- One or more executable top-level statements, forming an implicit entry point.

The two forms are mutually exclusive. Imports, module constants, function
and type declarations, algebra definitions, and file-level directives are
not themselves executable top-level statements. They may accompany either
entry-point form. An executable entry file with neither form is rejected.

These programs are equivalent:

```triad
func main() -> trit {
    let a: ti<12> = 10;
    let b: ti<12> = 20;
    return a <=> b;
}
```

```triad
let a: ti<12> = 10;
let b: ti<12> = 20;
return a <=> b;
```

Both return `-1 : trit`.

## 2. Statements, scope and declarations

Executable top-level statements run in source order, using the ordinary
statement, control-flow, lexical-scope and type-checking rules. A top-level
`let` or `var` is local to the implicit entry point, not a module variable.
Ordinary functions cannot capture these locals; pass values as arguments.
`let` prevents reassignment and `var` permits it under the existing rules.

Module-level typed `const` declarations are compile-time constants and can
be used by both entry-point forms and ordinary functions. They do not create
mutable storage or an executable entry-point candidate. Existing constant
expression and type restrictions continue to apply.

```triad
const Limit: ti<12> = 10;

func twice(x: ti<12>) -> ti<12> {
    return x * 2;
}

var total: ti<12> = 0;
var i: ti<12> = 1;
while i <= Limit {
    total = total + i;
    i++;
}
return twice(total);
```

Expected result: `110 : ti<12>`.

Constants also coexist with explicit `main`:

```triad
const Factor: ti<12> = 3;
func main() -> ti<12> {
    return Factor * 7;
}
```

The following is invalid because it mixes an executable local declaration
with an explicit entry point:

```triad
var x: ti<12> = 10;
func main() -> ti<12> { return 20; }
```

Mutable module-level globals are not part of LANG-EP1. A future explicit
`global var` syntax remains a proposal, not valid current syntax.

## 3. Return types and control flow

An explicit `main` declares its return type. An implicit entry point infers
its return type using the ordinary expression binder and the return sites
in its body. The result remains statically typed.

| Example | Result type |
| --- | --- |
| `return 42;` | `ti<12>` |
| `return 10 <=> 20;` | `trit` |
| `return true;` | `bool` |
| `return "hello";` | `string` |
| `return 'A';` | `char` |
| `let x: ti<32> = 42; return x;` | `ti<32>` |
| `let x: tf<18,9> = 1.0; return x;` | `tf<18,9>` |
| `print("Hello, TRIAD!");` | `void` |
| `return;` (or bare `return` at end of line) | `void` |

Non-literal return expressions must agree in type, including nominal enum
identity where applicable. Bare signed integer literals (`42`, `-1`, `+1`)
are deferred during inference and bound in the context established by the
other return expressions, independent of their source order. If the only
value returns are such literals, the default is `ti<12>`. This does not
introduce automatic promotion between explicitly typed variables.

```triad
let value: ti<32> = 22;
if value > 0 {
    return value;
}
return -1;
```

Here the result type is `ti<32>`, including the fallback literal. Normal
contextual conversion, representability and checked arithmetic rules apply;
a narrow integer context does not silently widen to accommodate a literal.
The inference feature does not imply that every arbitrary expression is
context-polymorphic.

Incompatible typed returns, mixing value returns with bare returns, and
falling through a value-returning entry point are errors. A `void` entry
point can finish without a return statement. Statements unreachable after
an unconditional return remain subject to the existing unreachable-code
checks. Returning from a helper function does not return from the entry
point or contribute to its return-type inference.

Arrays and structs cannot be returned directly as entry-point results under
the current compiler rules; return an appropriate scalar or print the
values instead. No implicit final-expression return is provided. Use
`return expression` for a typed program result and `print(...)` for output.

## 4. Algebra and rounding attributes

An attribute immediately preceding the first executable top-level statement
configures the implicit entry point in the same way as an attribute on an
explicit `main` function:

```triad
@rounding(evenRank)
let part: tf<18,9> = 1.0 / 3.0;
return part + part + part;
```

Expected result: `1 : tf<18,9>`.

```triad
@algebra(std)
return -1 & +1;
```

Expected result: `-1 : trit`. In the absence of another type context,
otherwise untyped operands of `&`, `|` and `^` receive a trit context.

The existing attribute distinctions remain important:

- `@algebra(Name)` or `@rounding(mode)` before a function declaration applies
  to that function; before the first executable statement, to the implicit
  entry point.
- An attribute followed by a semicolon specifies a file default, e.g.
  `@rounding(evenRank);`. File defaults must precede executable statements.
- An attributed block, e.g. `@algebra(std) { ... }`, selects a lexical
  override for that block, not the entire entry point.
- An entry-point attribute cannot be introduced after execution statements
  have begun; use an attributed block for a local override.

Defaults remain the standard algebra (`std`) and even-rank rounding unless
changed by the existing attribute rules. Target selection via `@target(...)`
remains a separate entry-file directive, preceding declarations and
executable statements.

## 5. Multi-file programs and modules

The current CLI compiles a selected entry file and resolves its explicitly
imported sibling `Name.triad` modules (including transitive imports). The
entry file can contain either entry-point form. Imported modules contain
only declarations and cannot declare `main` or execute top-level statements.
They are not automatically executed on import.

Example, `Arithmetic.triad`:

```triad
public const Factor: ti<12> = 3;
public func multiply(a: ti<12>, b: ti<12>) -> ti<12> {
    return a * b;
}
```

`Main.triad`:

```triad
import Arithmetic;
let result: ti<12> = Arithmetic.multiply(7, Arithmetic.Factor);
return result;
```

Expected result: `21 : ti<12>`.

The same module may be used with an explicit `main`. Existing visibility
rules apply: `public` exposes supported declarations to importing modules;
private helpers and constants remain internal. A declaration-only module
need not have an entry point, but cannot be run as a standalone executable
without one. Arbitrary project-wide source discovery and automatic entry-file
selection are not implemented by LANG-EP1.

## 6. Compilation and compatibility

The frontend parses executable statements into its statement representation,
selects the entry point, infers its return type if needed, and lowers it to
ordinary typed SSA TIR. Deferred integer literals use a subsequent lowering
pass with the established return context. The feature does not require a new
TIR instruction or a new VM entry-point instruction. Existing explicit
entry points remain supported. The language's existing backend-specific
limitations still apply; successful frontend compilation is not a guarantee
that every target supports every operation or result type.

From the repository root:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run Main.triad
dotnet run --project src/TRIAD.Cli -c Release -- emit-tir Main.triad
```

## 7. Validation and research boundary

LANG-EP1 and its contextual-inference follow-up were validated in the
LB-6-R2 sensitivity experiment: 47 of 47 implicit programs matched their
explicit counterparts' recorded execution contracts (including expected
overflow cases), and all 47 emitted identical TIR text in that experiment.
A separate manual TernaryVM test of an implicit-entry-point summation
program returned 55. The full regression suite subsequently passed on the
maintainer's checkout before merging into `main`.

The original LB-4 explicit-entry-point benchmark remains the baseline;
LB-6 is a separate, feature-informed sensitivity study. Identical TIR in
this corpus does not establish universal equivalence, identical native
machine code on every target, or improved runtime performance. A frozen
LB-6 publication should record the clean compiler revision and integrity
hashes of its evidence.
