# Interpolation and string operations

TRIAD interpolates ordinary double-quoted strings with `{expression}`:

```triad
let name: string = "Jacob";
var myString: string = "Hello, {name}, how are you?" + " " + "No, really, {name}, how are you?";
```

The result is:

```text
Hello, Jacob, how are you? No, really, Jacob, how are you?
```

Run the complete example:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/interpolation.triad
```

## Interpolation rules

A placeholder contains a normal TRIAD expression, not just a name. Function calls,
arithmetic, array access, and lazy three-way expressions work. Names resolve in the
surrounding lexical scope. Every placeholder is statically type checked, and only
executed placeholders have effects. Within an executed string, expressions evaluate
exactly once, from left to right. Values are formatted immediately, so a later array
mutation does not change text already produced by an earlier placeholder.

```triad
let count: ti<12> = 4;
let message: string = "count={count}, next={count + 1}, flag={true}";
var items: [ti<12>] = [1, 2, 3];
let removed: string = "{items.pop}, {items.pop}, left={items}";
// removed is "3, 2, left=[1]"
```

Scalars use their existing value display: booleans are `true`/`false`, integers are
exact decimal values, and ternary floats use decimal display or `nan`/`+inf`/`-inf`; explicit `.toString(.exact)` uses exact rationals.
Strings and chars contribute their content without quotes. Arrays use the same
bracketed representation as `print`, with text elements quoted and escaped.
Interpolation does not add implicit numeric conversions elsewhere. A float literal
inside a placeholder still needs a format, such as `{tf<18,9>(0.1)}`.

Use doubled braces for literal brace characters:

```triad
let name: string = "Jacob";
print("{{name}}");     // {name}
print("{{{name}}}");   // {Jacob}
```

A brace produced by a Unicode escape is also literal (`\u{7B}` or `\u007B`). Char
literals do not interpolate, so `'{'` is an ordinary char. Text values inserted
into a placeholder are never reinterpreted as source or as another template.
Unmatched braces and empty placeholders are errors. Line comments, raw line breaks,
and formatting/alignment suffixes are not accepted inside placeholders. Nested
strings and nested interpolation are supported within the existing depth limits:

```triad
let name: string = "Jacob";
let nested: string = "outer {"inner {name}"}";
```

## Concatenation and comparisons

`+` concatenates two strings; `+=` updates a mutable string binding. Char/numeric
operands must be included through interpolation rather than implicitly converted:

```triad
var greeting: string = "Hello";
greeting += ", {name}";
```

`==`, `!=`, `<`, `<=`, `>`, `>=`, and `<=>` compare matching string types or matching
char types. Ordering is lexicographic by **Unicode scalar value**, not UTF-16 code
units, locale collation, or visible-character order. A shorter equal prefix sorts
first. `<=>` returns numerical trit −1, 0, or +1; the other operators return bool.
There is no normalization or case folding: `"é"` and `"e\u{301}"` differ.
String concatenation and text comparisons have fixed semantics independent of the
active numeric algebra.

## Count, indexing, and iteration

```triad
let word: string = "A😀B";
let count: ti<40> = word.count; // 3
let middle: char = word[1];    // '😀'
for character in word { print(character); }
```

`.count` counts Unicode scalars and returns `ti<40>`. Indexing is zero-based by
scalar and returns `char`; any `ti<N>` may be an index. Negative indices, indices
at/above count, and indexing an empty string raise an `IndexOutOfBounds` memory
trap. Bracket ranges such as `word[1...2]`, `word[1..<3]`, `word[1...]`, `word[...2]` and `word[..<3]` use Unicode scalar positions. Explicit `word.slice(start, count)` returns a new string by Unicode scalar range. Zero-length slices at the end are valid; negative or out-of-range arguments trap `IndexOutOfBounds`. There is no UTF-16 indexing. For example, `"e\u{301}"`
has count 2, despite often displaying as one character.

`for` evaluates its string expression once and visits the immutable snapshot in
order. Reassigning the source variable in the body does not change the iteration.
The loop variable is immutable `char`. String values remain immutable: indexed
writes, push, and pop apply to mutable arrays, not strings.

## Explicit scalar copies (C4J-D3A)

Ordinary string assignment shares the immutable string. Explicit copy
requests can be written as either an assignment operator or a method:

```triad
let original: string = "A😀B";
let shared: string = original;
let duplicate: string := original;
let deep: string ::= original;
var edited: string = original.copy();
edited ::= edited;
```

Both `:=` and `::=` are statement/declaration operators, not expressions.
`.copy()` and `.deepCopy()` can be used as expressions, including at a call
site. Since strings have no child references, shallow and deep string copies
both request an independent nonempty string; empty strings remain canonical.
Primitive value scalars retain value-copy semantics. A `let` binding cannot
be reassigned with any assignment operator. Copy requests evaluate the source
exactly once. For [arrays of strings](arrays.md#managed-string-array-copies-d7d-b2),
the deep forms also clone the nonempty child strings. Aggregate copies, indexed/member copy
assignment, and new parameter-mode syntax remain deferred. Existing array
assignment behavior is unchanged.

See [the expanded VM copy contract](ternary-vm-v5-string-copy.md).

## TIR and native execution

The compiler lowers interpolation and operations to validated instructions:

| TIR instruction | Signature and result |
|---|---|
| `text.format %value` | Any value or buffer → string using value display |
| `text.concat %left, %right` | string, string → string |
| `text.copy %string` | string → independent nonempty string (canonical empty) |
| `text.count %string` | string → checked `ti<N>` scalar count |
| `text.at %string, %index` | string, `ti<N>` → char |
| `text.slice %string, %start, %count` | string, two integer arguments → string |
| `text.cmp3 %left, %right` | Matching string/string or char/char → trit |

These operations each consume one execution step. `text.const` in TIR is always
literal and never interpolates, so generated text containing braces is safe to
parse again. SSA definitions, types, dominance, branch arguments, and all operands
are validated before execution. The interpreter and Apple Silicon NativeAOT use
identical helpers. Other native backends still reject text operations.

```sh
dotnet run --project src/TRIAD.Cli -c Release -- build examples/triad/interpolation.triad --target MacOS_ARM64 -o ./interpolation
./interpolation
```

This correctness-first implementation uses immutable host strings. Concatenation
copies text, scalar count/indexing scan text, and repeated scalar indexing during
iteration can be quadratic in string length. Iteration's count is computed once.
Helper work and text bytes are not separately charged to the instruction or buffer
cell budgets. There is no performance or wall-clock bound from those budgets.

Formatting specifications, string search/replace, grapheme-cluster APIs,
normalization, case conversion, and explicit char/string/array conversions remain
future operations.
