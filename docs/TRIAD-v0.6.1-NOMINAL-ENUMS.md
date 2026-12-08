# TRIAD v0.6.1 — Nominal Enum Type Safety (Experimental)

> Historical milestone: this page describes the v0.6.1 stage only. Explicit
> `rawValue` and compile-time/runtime-checked `fromRaw` conversions were added
> later; see [v0.6.3 runtime-checked enum conversions](TRIAD-v0.6.3-RUNTIME-ENUM-CHECKS.md)
> for the current conversion behavior.

## Source-level semantics

`enum Name: ti<N> { ... }` declares a distinct nominal type, not an alias for `ti<N>`.
Each declaration has its own identity, including declarations in different imported modules.
The underlying `ti<N>` specifies storage width, integer range, and the TIR lowering type.

```triad
enum Direction: ti<12> { reverse = -1, stop, forward }
enum State: ti<12> { idle, active }

func identity(value: Direction) -> Direction { return value }
func main() -> Direction {
    let direction: Direction = Direction.forward
    return identity(direction)
}
```

Allowed:
- Initializing, assigning, passing, or returning a value with precisely the same enum declaration identity.
- `==` and `!=` between values of the same enum.
- Referencing public imported enums by `Module.EnumName` in type signatures and their members by `Module.EnumName.member`.

Rejected:
- Implicit `ti<N>` -> enum conversion, including integer literals.
- Implicit enum -> `ti<N>` conversion, even with matching integer width.
- Implicit conversion between independently declared enums, even if they use the same backing type and members.
- Enum arithmetic and polarity or ordering comparisons without explicit conversions.

## TIR lowering

Nominal identity is enforced before SSA lowering. The current TIR stays architecture-neutral and uses the enum's `ti<N>` backing representation; it does not carry nominal enum metadata in its serialized textual form. This is intentionally a **source-level type-system guarantee**, not a separate TIR-level type. Cross-module object-file linking and typed external APIs must not bypass the compiler's semantic checks.

## Limitations and next work

- An explicit and checked enum ↔ integer conversion syntax is not yet implemented. Users cannot implicitly convert.
- `enum` does not yet define methods, flags, generics, or bitwise operators.
- Enum-typed arrays and enum-typed compile-time `public const` declarations have not been given first-class nominal element/value metadata.
- Distinct enum identity must eventually be preserved in a serialized semantic module interface or debug metadata for separately compiled modules.
- The v0.6.1 snapshot had not been compiled in its original environment. Current test/build status is recorded in the [conformance audit](v0.3-conformance.md).
