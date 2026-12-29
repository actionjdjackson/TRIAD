# TRIAD arrays and output

Arrays are resizable, homogeneous values. Their element type is written `[T]`:

```triad
func main() -> ti<12> {
    var myArray: [ti<12>] = [1, 1, 2, 3, 5, 8];
    let myOtherArray: [ti<12>] = [1, 3, 5, 7, 11, 13];
    print(myArray.count); // 6
    myArray.push(13);
    var mySecondArray: [ti<12>] = myArray.push(13);
    var a: ti<12> = myArray.pop; // 13
    var b: ti<12> = myArray[4];  // 5
    myArray.push(myOtherArray);
    let removed: [ti<12>] = myArray.pop(3); // [7, 11, 13]
    print(removed);
    for num in myArray { print(num); }
    return 0;
}
```

The two `push(13)` calls each append. The assigned call updates `myArray` and
copies its resulting contents into `mySecondArray`. Later changes to either
array do not affect the other. Run the complete example:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/arrays.triad
```

## Starting an empty float array

```triad
var a: [float] = [];
a.push(1.5);
print(a.count); // 1
```

## Choosing length and capacity

`.count` tells you how many elements you can access. `.capacity` tells
you how many elements the current storage can hold. Both return `ti<40>`.
The name comes first. For a reservation of 15, write
`var a: float[15] = [];`. The type-first spelling `var float[15] a` is invalid.

| Declaration | Initial count | Capacity | Can grow beyond it? |
|---|---:|---:|---|
| `var a: [float] = [];` | 0 | Automatic | Yes |
| `var b: float[] = [1.5];` | 1 | Automatic | Yes |
| `var c: float[15] = [1.5];` | 1 | 15 | Yes |
| `var d: float[15!] = [1.5];` | 1 | 15 | No |
| `var e: float[15=] = [1.5];` | 15 | 15 | No |

Only `e[14]` is available immediately in the last three declarations.
Its initial value is zero. Fixed length allows indexed writes on a
mutable binding. A push or pop that changes the length traps. Fixed
capacity allows both operations within the limit.

```triad
let capacity: ti<12> = 15;
var readings: float[capacity] = [1.5, 2.6, 3.7];
readings.reserve(30);
print(readings.count);    // 3
print(readings.capacity); // 30
```

See the [runnable example](../examples/triad/array-capacity.triad)
and [ARRAY-CAP1 implementation boundaries](array-cap1.md).

## Types, mutability, and copies

Elements may be `bool`, numerical `trit`, `ti<N>`, `tf<P,E>`, `char`, `string`, `complex`, or `complexp`. [CX6E1](complex-cx6e1-source-tir.md) supports both complex formats in the interpreter and NativeAOT route; [CX6E2](complex-cx6e2-compiler.md) adds explicitly identity-enabled v6 VM compilation for both assignment profiles. See [CX6F](complex-cx6f-acceptance.md) for independent generated and resource tests. The type of every
element must match exactly, including both float format parameters. An array
literal uses its expected element type; `[]` is a valid empty initializer. In an
unconstrained expression, typed elements infer the element type; otherwise the
existing integer default `ti<12>` applies. Use typed locals for float literals
when no other context supplies a format. Complex array bindings use explicit array types (limited complex-expression inference is not array inference). Nested arrays are not supported.

`var` permits assignment, indexed writes, `push`, and `pop`. `let` prohibits all
of them; immutability includes array contents. Both `var` and `let` initialization
copy array values. Ordinary assignment also copies:

```triad
var original: [ti<12>] = [1, 2];
var copy: [ti<12>] = original;
copy[0] = 9; // original remains [1, 2]
```

Explicit `:=`, `::=`, `.copy()` and `.deepCopy()` are supported for primitive
arrays (including char, float and complex arrays). Both forms create independent storage
using `mem.copy`; a direct local initializer or reassignment does not add a
second implicit copy. String arrays also support all four forms, as described below.
Ordinary `=` retains its existing value-copy semantics in the default compiler.
The opt-in [D7E-4B2/D7E-4E4E array-identity profile](ternary-vm-v5-string-array-identity-compiler.md)
extends named mutable aliases, immutable snapshots and `~=` to the 32
registered primitive element types as well as strings; CX6E1–E2 add both complex element types for host and explicitly identity-enabled v6 execution. It does not change the
default profile, managed-string behavior, or function and other value-copy
boundaries.

Function array arguments are copies and parameters are immutable, like existing
scalar parameters. A function can create a mutable local copy. Array-valued
function returns are supported and copied; `main` still returns a scalar. There
is no reference alias or borrowing syntax. Raw TIR buffers retain their existing
aliasing behavior; source array copying is compiler-enforced.

## Access, append, and removal

| Expression | Result and effect |
|---|---|
| `items.count` | Current element count as `ti<40>`; no parentheses |
| `items[index]` | Read one element; index may be any `ti<N>` |
| `items[index] = value;` | Replace one element of a named mutable array |
| `a + b` | New array containing both arrays in order |
| `a += b` | Append a matching array to a named mutable array, like `a.push(b)` |
| `a.slice(i, n)` | Take n elements starting at i |
| `a[i...j]` or `a[i..<j]` | Include j with `...` or exclude it with `..<` |
| `a[i...]` | From i to the end |
| `a[...j]` or `a[..<j]` | From zero through j or up to j, respectively |
| `items.push(value)` | Append one matching scalar; array result is the updated contents |
| `items.push(otherArray)` | Append all elements in order; argument is unchanged |
| `items.pop` or `items.pop()` | Remove and return the last scalar element |
| `items.pop(n)` | Remove the final n elements and return them as an array in their original order |

For `a = [10, 20, 30, 40]`, each of `a.slice(1, 2)`, `a[1...2]` and
`a[1..<3]` yields `[20, 30]`. Slices and concatenations produce independent
arrays of the same element type. Immutable string children may be shared.
In the identity profile, mutable aliases see `a += b`, while `a = a + b`
rebinds only a. Use `a.push(x)` for a single element.

The receiver and endpoints evaluate once, left to right. Bounds start at zero.
An exclusive end may equal the length. Equal half-open bounds, a suffix at
the length and a zero count at a valid boundary yield empty results.
Negative, reversed and out-of-bounds ranges trap. Bracket ranges use checked
27-trit arithmetic, so extreme endpoints can trap during conversion or arithmetic.
Strings use the same ranges and count Unicode scalars. Range assignment is unsupported.

Source support covers every existing scalar array element type in the interpreter.
Backend restrictions still apply. Expanded v5 supports `mem.slice` and
`mem.concat` for managed string arrays with the required services enabled.

Assigning a push result creates an independent copy. A standalone push/pop performs
the mutation and discards its result; it does not print automatically. Bulk pop
returns an array even for `pop(1)`. `pop(0)` returns an empty array without changing
the contents. Empty scalar pop, negative counts, excessive counts, and out-of-bounds
indices trap. No truncation of an excessive pop count is performed. `pop(n)` accepts
integer counts and checks any narrowing to the internal `ti<40>` count type.

Mutation receivers must be named `var` arrays. Method arguments evaluate before
the receiver update, left to right. Consequently `items.push(items.pop)` removes
then re-appends the last item, and `items.push(items)` doubles the contents once.
Assignment targets evaluate their array handle and index before evaluating the
right-hand side. If the right-hand side replaces that array, the write still applies to the
captured handle. In the [experimental identity profile](ternary-vm-v5-string-array-identity-compiler.md#d7e-4b3b-captured-receivers),
the captured string-array identity follows backing changes. The final access
checks the current length after nested effects. Indexed compound assignment and element `++` are not yet
supported. Use a scalar temporary and ordinary indexed assignment.

## Iteration and output

`for element in array { ... }` evaluates the iterable once and takes a copy of its
contents. It visits that snapshot in order. Changes to the original inside the
loop do not affect the visited values or iteration count. The loop variable is
an immutable scalar local. Nested loops, returns, `break`, and `continue` work;
loop control targets the innermost loop. Shadowing existing names remains
unsupported. Internal iteration counting always uses standard arithmetic
regardless of algebra scope.

`print(expression);` evaluates once and writes a newline. Scalars use their usual
value display without a type suffix; arrays print `[1, 2, 3]`, booleans use
`true`/`false`, and floats use exact rationals or `nan`, `+inf`, `-inf`. Scalar text
prints its content; text array elements are quoted and escaped. Custom formatting
remains unsupported. `print` is a statement, not a value-returning
function. The CLI and standalone executable also print main's final value and type
as before, so `return 0;` produces a final `0 : ti<12>` line.

## Implementation and native execution

The compiler lowers arrays to typed TIR buffers plus fresh-copy operations:
`mem.copy`, `mem.concat`, and `mem.slice`. In the original copy-based path, appending and removing create
replacement buffers. Capacity-aware programs reuse spare cells for
supported array elements and grow adaptively when necessary. All allocated
cells count cumulatively toward the existing memory budgets, including copies,
iteration snapshots, and temporary results. No cells are refunded during a run.
An allocation/copy or output operation consumes one TIR execution step; internal
copying/printing work is not separately charged. This is not a wall-clock/output
size bound.

Array mutation state is carried through SSA block parameters, including conditional
merges and loops. Lazy three-way selection evaluates only the chosen arm and merges
any array mutations from that arm. All branches are statically validated before
execution or printing begins.

Apple Silicon array/output programs use NativeAOT, including integer-only arrays:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- build examples/triad/arrays.triad --target MacOS_ARM64 -o ./arrays
./arrays
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/float-arrays.triad
```

`emit-csharp` shows the lowering. The RV32I compatibility path also supports
source arrays of `bool`, `trit`, and `ti<1..19>` using the bounded buffer arena.
Counts, indices, and `mem.len` results preserve the source `ti<40>` type; RV32I
lowers these values through paired 32-bit stack words. Integer return values
remain limited to `ti<1..19>`. Printing, text arrays, float arrays, and array element
types wider than `ti<19>` remain unsupported on RV32I. The Clang C/LLVM path and
direct native REBEL6 still reject source-array copy/slice operations.

The RV32I-compatible example preserves assignment copies, indexed mutation,
push/pop copying, and snapshot iteration:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/rv32-arrays.triad
dotnet run --project src/TRIAD.Cli -c Release -- emit-asm examples/triad/rv32-arrays.triad --target RV32I
```

Strings also support `for character in text` over Unicode scalars; see
[string interpolation and operations](string-operations.md).

## Explicit copy example (D7D-B1)

```triad
var a: [ti<12>] = [1, 2, 3];
var b: [ti<12>] := a;
var c: [ti<12>] ::= a;
b[0] = 99;
print(a[0]);
print(b[0]);
print(c[0]);
```

Expected printed values: 1, 99, 1. The equivalent method forms are `a.copy()` and `a.deepCopy()`. Primitive elements contain no managed child handles, so both operations have the same observable copy semantics. D7D-B1 and its compilation correction passed the author's targeted and full regression suites.

## Managed string-array copies (D7D-B2)

```triad
let word: string = "世界";
let original: [string] = [word, word, ""];
var shallow: [string] := original;
var deep: [string] ::= original;
shallow[0] = "first";
deep[1] = "second";
print(original[0]);
print(shallow[1]);
print(deep[0]);
```

All three lines print `世界`. Both operations create an independent array
with the same length, capacity and growth policy. The shallow form
(`:=` or `.copy()`) retains the original immutable children. The deep form
(`::=` or `.deepCopy()`) clones each distinct nonempty child once. The
first two slots in the deep copy initially refer to the same clone.
Equal text in separate objects stays separate. Empty strings stay canonical.

Each request evaluates its operand once. An explicit copy directly used
for a binding, function argument, return or iteration snapshot satisfies
that copy boundary. Ordinary array assignment still copies the parent.
Automatic parent sharing remains deferred.
