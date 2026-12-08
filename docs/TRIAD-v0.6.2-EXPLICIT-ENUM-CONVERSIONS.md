# TRIAD v0.6.2 — Explicit Enum Raw Conversions (Stage 1)

## Scope

This release introduces source-level explicit conversion APIs while preserving nominal enum identity and the existing integer TIR representation. **Runtime-dependent `fromRaw` conversion is not implemented in this stage.** It is rejected at compile time rather than silently accepting invalid enum values.

This is the compile-time-only stage. Runtime membership checking was added in
[v0.6.3](TRIAD-v0.6.3-RUNTIME-ENUM-CHECKS.md).

## Syntax and behavior

```triad
enum Direction: ti<12> {
    reverse = -1,
    stop = 0,
    forward = 5
}

func main() -> ti<12> {
    let direction: Direction = Direction.fromRaw(5)
    return direction.rawValue
}
```

- `direction.rawValue` returns a `ti<N>` holding the same integer representation, with the enum's nominal identity removed intentionally.
- `Direction.fromRaw(5)` produces a value nominally typed as `Direction` **only if** 5 is one of its declared member values.
- Explicit gaps are respected: `Direction.fromRaw(3)` is a compile-time error even if 3 fits the underlying `ti<N>`.
- Negative raw values are supported.
- `fromRaw` currently accepts integer literals and typed compile-time integer constants of the enum's exact backing type. It can also accept member `.rawValue` expressions that reduce to a constant.
- `Direction.fromRaw(rawVariable)` is **rejected** with an explicit diagnostic because the current TIR has no trap terminator for invalid runtime membership.
- Module-qualified, public imported enums support `Module.Direction.fromRaw(...)`; visibility and imports remain enforced.
- Cross-enum assignment and implicit conversion remain invalid, even when backing types and values are equal.

## TIR strategy

An enum's nominal identity exists only during TRIAD source checking. `rawValue` is an identity conversion at the TIR level, and validated `fromRaw` constants emit ordinary typed integer constants. No binary floating-point arithmetic or unsafe bit casting is involved.

## Planned next stage

For a runtime expression `Direction.fromRaw(sensorReading)`, provide a first-class checked membership operation or a standardized trap terminator in TIR, and implement corresponding validator, interpreter, textual IR, and native backend behavior. Avoid synthesizing artificial arithmetic faults to implement traps.
