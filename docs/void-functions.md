# Void functions and call statements

Use `-> void` for a function that completes without returning a value:

```triad
func greet(name: string) -> void {
    if name == "" { return; }
    print("Hello, {name}")
}

func main() -> void {
    greet("Jacob")
}
```

Reaching the closing brace completes a void function normally. Bare `return` exits only the current function, including from inside branches or loops. Write `return;` on one line, or `return` followed by a newline. Semicolons remain necessary between same-line statements, including before a same-line closing brace.

A function returning a value must still return that value on every potentially falling-through path. A return expression must begin on the same line as `return`; use `return (` for a multiline expression. Void functions reject any return expression, even a call to another void function: call it as a statement, then use bare `return` if needed.

## Calls and modules

Unqualified local calls and explicitly imported qualified calls can now be standalone statements. Arguments are evaluated exactly once, left to right. A call to a value-returning function may also be a statement: its result is discarded, but its effects and traps still happen. Intrinsic calls can likewise discard their result. Array push/pop statement behavior is unchanged. Arbitrary arithmetic expressions are not statements.

Void calls cannot appear in assignments, arguments, conditions, interpolation, print arguments, array elements, or other value expressions. `void` is a return annotation only, not a variable, parameter, array-element, or algebra type. Parameters retain their existing semantics, including array copying; void functions do not introduce pass-by-reference mutation.

`public func ShowDirection(...) -> void` exports normally. Private-by-default visibility and defining-module helper/algebra/rounding lookup are unchanged. Calls remain nonrecursive, bounded inline expansions; there is no new runtime call opcode.

Run the module example:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/modules/show-direction.triad
```

Expected output:

```text
Reaction direction: forward (1)
Reaction direction: stable (0)
Reaction direction: reverse (-1)
```

## TIR and execution

The entry function may now return `void`. It uses an operand-free terminator:

```tir
func @main() -> void {
entry:
    ret
}
```

`ReturnVoid` is the corresponding C# IR node. The validator rejects bare returns in value-returning programs, value-bearing returns in void programs, and void SSA definitions or block parameters. Inlined void helpers join through blocks without a result parameter.

The interpreter returns the completion marker `TirValue.Void` to its host. This is not an SSA value: its type is `TirType.Void`, and reading `.Number` throws. Existing value-returning APIs retain their behavior. Both CLIs and Apple Silicon executables suppress the final result line for void entry functions and return exit status zero on normal completion. Explicit print output and runtime traps remain unchanged. A bare TIR return consumes one execution step.

The Apple Silicon C and NativeAOT emitters support void completion. REBEL6/RV32I emitters support it within their existing instruction subsets; they zero their result transport register while retaining the existing success-status convention. This does not add text/print support to those research targets. No `break`/`continue`, short-circuit Boolean operators, or exported constants are introduced in this milestone.
