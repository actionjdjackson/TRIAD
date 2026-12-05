# Characters and immutable strings

TRIAD now has distinct `char` and `string` types:

```triad
func main() -> string {
    let letter: char = 'δ';
    let symbol: char = '\u{1F600}'; // same value as '😀'
    let message: string = "Hello, 世界!";
    print(message);
    print(symbol);
    return message;
}
```

A `char` contains exactly one Unicode scalar value, including supplementary
characters above U+FFFF. Surrogate code points U+D800–U+DFFF are invalid. A scalar
is not necessarily a whole visible character: `'e\u{301}'` has two scalars and
is rejected as a char, while `"e\u{301}"` is a valid string.

Strings are immutable Unicode text, not arrays of numeric character codes or
zero-terminated buffers. They can be empty and contain embedded U+0000. No Unicode
normalization is performed: precomposed `"é"` and `"e\u{301}"` retain their distinct
sequences. Numeric literals cannot initialize text; `'x'`, `"x"`, and `120` have
different types and do not convert implicitly. Explicit text conversions remain
future work.

## Literal syntax

Single quotes denote a char, double quotes denote a string. Source files may
contain Unicode directly. Both quote styles accept these escapes:

| Escape | Value |
|---|---|
| `\0` | U+0000 |
| `\n` | Line feed |
| `\r` | Carriage return |
| `\t` | Tab |
| `\\` | Backslash |
| `\"` | Double quote |
| `\'` | Single quote |
| `\uHHHH` | Exactly four hexadecimal digits denoting a scalar |
| `\u{H…}` | One through six hexadecimal digits denoting a scalar |

Use `\u{1F600}` for a supplementary character. Escaped surrogate halves, including
`\uD83D\uDE00`, are rejected; escapes denote scalar values, not UTF-16 code units.
Raw unpaired surrogates are also rejected. Unknown escapes, unterminated literals,
raw line breaks, line continuations, empty char literals, and multi-scalar char
literals produce source diagnostics. Use `\n` for a line break inside text.
Multiline/raw-string syntax is not implemented. Double-quoted source strings now
support `{expression}` interpolation; use `{{`/`}}` for literal braces. See
[string operations](string-operations.md).

## Binding, storage, and arrays

`let` prevents reassignment. `var` allows replacing the whole string; it does not
make the string's contents mutable:

```triad
var current: string = "first";
let saved: string = current;
current = "second"; // saved remains "first"
```

Text values work as function parameters/results, branch and loop values, and lazy
three-way selection alternatives. `char` and `string` cannot be conditions,
numeric arithmetic operands, or numeric conversion operands. String `+` concatenates;
matching text types support comparisons.

Existing source arrays support `[char]` and `[string]`, including copying,
indexing, push/pop, and snapshot iteration. These remain distinct from `string`:
there is no implicit conversion to/from `[char]`. A text array's element slot can
be replaced when the array is mutable; the contained string value is immutable.
`for c in aCharArray` and `for c in aString` both work. String iteration visits
Unicode scalars.

The runtime stores validated UTF-16 text internally, with immutable values shared
safely between assignments. This is an implementation detail, not a public string
indexing, length, ABI, or on-disk encoding contract. String `.count` and indexing operate on Unicode scalars. No code-unit or grapheme
cluster API is exposed. Text bytes are not charged to buffer-cell budgets; the existing source
size limit, execution-step limits, and host memory limits still apply.

## Output and native execution

Existing `print` handles text automatically. Scalar text prints its content;
text array elements are quoted and escaped, e.g. `["a,b", "line\nnext"]` or
`['A', '😀']`. Strings are not interpreted as format strings. As before, the CLI
prints main's final result with a type suffix. Embedded newlines and zero characters
are preserved in scalar output.

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/text.triad
dotnet run --project src/TRIAD.Cli -c Release -- build examples/triad/text.triad --target MacOS_ARM64 -o ./text-example
./text-example
```

Apple Silicon text programs select NativeAOT, including programs that only allocate
a text buffer. Native output matches the interpreter. The Clang C/LLVM route and
REBEL6/RV32I reject text programs explicitly.

## TIR and API

```text
%message: string = text.const "Hello, 世界!"
%symbol: char = text.const '\u{1F600}'
```

`TextConstOp` produces validated text of the declared type. The parser uses the
same literal rules as TRIAD. Existing SSA uniqueness, dominance, branch-argument,
return-type, memory, and instruction-budget rules apply. Text buffers initialize
to empty strings or the U+0000 char; loads/stores and copies preserve exact values.
No implicit text/numeric conversion is added to `tconvert.checked`.

C# callers use `TirType.Char`, `TirType.String`, and
`TirValue.FromText(type, value)`. Read `TirValue.Text`; `Number` throws for text.
`DisplayValue()` supplies content for output. For compatibility `IsScalar` remains
the integer/bool/trit predicate; `IsText` identifies text and `IsValue` includes all
non-buffer value types. API value equality compares exact text sequences; source
text comparisons use ordinal Unicode-scalar order.

Interpolation, concatenation, comparisons, scalar count/indexing, and string
iteration are now supported; see [string operations](string-operations.md).
Search, slicing, grapheme handling, normalization, rich formatting, and explicit
text conversions remain future work.
