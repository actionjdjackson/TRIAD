# TRIAD v0.6 — Integer-backed Enums (Initial Implementation)

## Syntax

```triad
enum myEnum: ti<12> {
    zero,
    one,
    two
}

func main() -> ti<12> {
    return myEnum.one
}
```

Implicit member values begin at zero and increase by one. Explicit integral values are accepted, and following implicit members continue from the previous explicit value:

```triad
enum Direction: ti<12> {
    reverse = -1,
    stop,
    forward
}
```

Thus `Direction.reverse` is -1, `Direction.stop` is 0, and `Direction.forward` is +1. Member lists may use commas or line breaks and may contain trailing commas.

A `public enum` exposes its members to explicitly importing modules:

```triad
// Chemistry.triad
public enum Reaction: ti<12> { reverse = -1, neutral, forward }

// Main.triad
import Chemistry
func main() -> ti<12> { return Chemistry.Reaction.forward }
```

## Behavior and diagnostics

- Only `ti<N>` backing types are currently supported.
- Names and members must be unique and represented within the declared `ti<N>` range.
- Enums are private by default; imported access requires `public enum` and `import`.
- Members are compile-time constants and lower to the existing typed `ti<N>` `const` TIR instruction; no new runtime opcode or ABI is necessary.
- Within the declaring module, `Direction` can currently be used as an alias for its backing integer type in type positions.

## Deliberate limitations (important)

**This is not nominal enum type safety yet.** Both `Direction` and `ti<12>` are treated as the same TIR type, and arbitrary `ti<12>` numbers can be assigned to variables declared as `Direction`. Imported qualified enum type annotations (such as `Chemistry.Reaction` as a type) are not supported in this initial stage; imported *members* are supported. Enum members cannot yet carry associated values or generic parameters. Constant-valued initializers are currently integer literals, not arbitrary expressions.

Next candidate milestone: add true enum type identity in the frontend and explicit conversion to/from the backing type, while keeping typed integer lowering in TIR.

## Verify locally

```bash
dotnet test tests/TIR.Tests/TIR.Tests.csproj --filter FullyQualifiedName~TriadEnumTests
dotnet test TRIAD.slnx
```

This extension has not been built or test-run in the packaging environment; `.NET SDK` is not installed there.
