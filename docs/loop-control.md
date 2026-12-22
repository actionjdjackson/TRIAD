# Break and continue

`break` exits the innermost enclosing loop. `continue` skips the rest of its current iteration. Both are statements, with the usual newline, closing-brace, or semicolon termination rules.

```triad
func main() -> ti<12> {
    var total: ti<12> = 0
    for (var i: ti<12> = 1; i <= 10; i++) {
        if i == 2 { continue }
        if i == 6 { break }
        total += i
    }
    return total
}
```

This returns 13: 1 + 3 + 4 + 5.

| Loop | `continue` | `break` |
| --- | --- | --- |
| `while condition` | Reevaluates the condition | Exits without reevaluating the condition |
| `for (init; condition; update)` | Executes update once, then reevaluates condition | Skips update and exits |
| `for item in arrayOrString` | Advances to the next element of the iteration snapshot | Ends iteration |
| `for n in start...end` or `start..<end` | Advances by one or exits on the final value | Ends iteration without advancing |

Assignments and effects performed before either statement are retained. Array/string iteration keeps its existing snapshot semantics. Loop-local variables stay local. Nested loops target only the innermost loop; labeled or numbered transfers are not supported.

Transfers are allowed inside ordinary/polarity branches and algebra/rounding scopes within a loop. The counted-loop update uses the loop's surrounding algebra/rounding context, not a nested body scope from which `continue` was executed. Calling a helper does not grant it access to the caller's loops; helpers must contain their own enclosing loop to use these statements. This also applies to imported functions and inlined algebra operators.

A transfer outside a loop is a compile-time error. Unreachable statements after unconditional `return`, `break`, or `continue` are rejected. Return requirements remain conservative: the compiler does not use a constant loop condition to prove that a function never falls through.

## Lowering and validation

No new TIR instructions are required. Transfers lower to ordinary branches. Block parameters merge the current variable values from continue/fallthrough paths before the update and from break/condition-false paths after the loop. Nominal enum information remains in the frontend bindings; TIR retains the existing backing representation. Runtime execution limits and arithmetic traps still apply.

Tests cover nested loops, polarity arms, enum assignments, mutable arrays, Unicode string iteration, condition side effects, helper isolation, skipped overflowing updates, and interpreter/native agreement.

Run the example from the repository root:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/loop-control.triad
```
