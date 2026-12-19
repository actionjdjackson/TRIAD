# Exported typed constants (TRIAD v0.5, initial subset)

Modules are identified by their sibling `.triad` filenames. A file named
`Math.triad` is imported with `import Math`; **no `module Math` declaration** is
currently part of the syntax. Functions are private by default (`public func`),
and constants follow the same visibility convention (`public const`).

```triad
// Math.triad
public const PI: float = 3.14159265358979323846264338327950288419716939937510
public const E: float = 2.71828182845904523536028747135266249775724709369995
```

```triad
// Main.triad, next to Math.triad
import Math
func main() -> float {
    let circumference: float = 2.0 * Math.PI * 5.0
    return circumference + Math.E
}
```

`float` is an alias for `tf<18,9>`; C4H-B adds `floatp` for `tf<21,6>`.
A constant's declared type is required.
The initial constant evaluator accepts signed numeric literals and references
to other constants of the same type. Complex constant expressions are not yet
supported. The declared float is rounded **once at definition time**, using
the module's or declaration's `@rounding` setting, and emitted as canonical
numerator/denominator in TIR's existing typed `fconst` instruction.

This intentionally avoids introducing a second `TriadMathConstants.cs` API.
`Math.PI` and `Math.E` are ordinary, statically checked exported source-module
symbols. Constants cannot be assigned to. Private and unimported symbols are
rejected. `Math.PI` cannot silently change precision or representation when
used from another module or rounding scope.

Tests: `tests/TIR.Tests/TriadTypedConstantTests.cs`.

**Current limits:** No generic precision-parametric constants, `const` folding
of arbitrary arithmetic ASTs, special-value constant initializers, or module
namespace declarations. The primary compiler still has no implicit default
float type for untyped decimals; use an explicit `float` declaration/context.
