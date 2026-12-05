# TRIAD v0.6.3 — runtime-checked enum conversions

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

Validated locally on Apple Silicon on December 5, 2026: the 694 compiler/runtime tests and 50 floating-point tests passed across the full runs and final targeted integration rerun. The native corpus checks 520 cases twice, including imported void functions with valid and invalid enum conversions. Fourteen additional CLI/native checks verify silent void completion and runtime trap handling through both Apple Silicon compilation paths.

`VoidEnumIntegrationTests` checks nominal enum arguments, early returns, caller return-context restoration, and discarded `fromRaw` results that must still trap. Both CLIs handle `InvalidEnumValueException` as a runtime trap (CLI exit code 1); generated native executables retain enum-specific status 13.

To repeat: run `dotnet test TRIAD.slnx -c Release`. For focused coverage, use `--filter FullyQualifiedName~VoidEnumIntegrationTests` on `tests/TIR.Tests/TIR.Tests.csproj`.
