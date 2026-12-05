# TRIAD v0.6.3 candidate — runtime-checked enum conversions

## Syntax and semantics

`Enum.fromRaw(raw)` accepts a value with exactly the enum's `ti<N>` backing type. Literal / compile-time-known invalid values are compile errors. Runtime values are checked against the **set of declared member raw values** (not the full representable `ti<N>` range). The checked result retains its nominal enum type at the language level and its integer representation in TIR.

Example:

```triad
enum Direction: ti<12> { reverse = -1, stop = 0, forward = 5 }
func decode(raw: ti<12>) -> Direction { return Direction.fromRaw(raw) }
func main() -> ti<12> { return decode(5).rawValue }
```

## TIR

`%checked: ti<12> = enum.checked %raw, -1, 0, 5`

The `enum.checked` instruction has one input, one typed result, and a nonempty list of unique member values. A valid value is passed through; an invalid value raises `InvalidEnumValueException` in the interpreter (exit status 13 in native backends). Validation ensures exact ti<N> operand/result types and member ranges. The NativeAOT, macOS ARM64, RV32I translator, and native REBEL6 backend emission paths implement equivalent checks.

This feature does **not** serialize the nominal enum definition into TIR; source-level identity still belongs to the compiler. The checked membership set travels with each instruction. Large sets can exceed the experimental REBEL6 backend's assembly-length limit, in which case its emitter rejects the program.

## Testing

Run `dotnet test tests/TIR.Tests/TIR.Tests.csproj --filter FullyQualifiedName~Enum` then `dotnet test`. This generated snapshot has not been compiled locally in the generation environment.
