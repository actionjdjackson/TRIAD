# TMOM v0.4 — mutability-aware assignments and parameter copy modes

Author-approved language direction, 2026-12-20. This supplement resolves
the immutable-binding and parameter-passing design questions in
[TMOM v0.3](tmom-v0.3-assignment.md). It is not implemented syntax or runtime
behavior. C4J-A and the pending C4J-B scalar-string ABI remain unchanged.

## Assignment

For mutable array objects, an ordinary assignment between bindings follows
this matrix:

| Source binding | Destination binding | Ordinary assignment |
| --- | --- | --- |
| var | var | Share array identity |
| var | let | Independent immutable snapshot |
| let | var | Independent mutable array |
| let | let | Share immutable array identity |

A let array guarantees immutable contents, not merely a read-only handle
to mutable storage. It cannot observe later mutations through a var alias.
A var destination initialized from a let array cannot mutate the original.
For the currently supported flat arrays, the automatic copy duplicates
array storage and shares immutable string children; it does not recursively
duplicate immutable strings. Ordinary assignment of immutable scalar strings
continues to share their backing objects irrespective of binding mutability.
Value scalars retain value semantics.

Explicit := and ::= retain the approved v0.3 shallow/deep-copy meanings;
an explicit copy can directly initialize the destination without a second
automatic boundary copy. A compiler may avoid an implicit copy only when
it proves that the observable independence, mutability, ownership and
applicable allocation/budget semantics are preserved. In particular, a
fresh allocation with no surviving aliases can be transferred. This does
not authorize silently eliminating required explicit-copy effects.

```triad
var m: [ti<12>] = [1, 2];
var alias: [ti<12>] = m;
let frozen: [ti<12>] = m;
var thawed: [ti<12>] = frozen;
let shared: [ti<12>] = frozen;
alias[0] = 9;
thawed[0] = 7;
print(m[0]);      // 9
print(frozen[0]); // 1
print(shared[0]); // 1
print(thawed[0]); // 7
```

## Parameter declaration modes

A parameter's copy policy and mutability are independent. Use the existing
name/type separator colon, followed by an optional prefix colon modifier
in the *parameter declaration* context:

| Declaration | Copy mode | Access |
| --- | --- | --- |
| items: T | Default sharing/borrow | Read-only |
| var items: T | Default sharing | Mutable |
| items: :T | Explicit shallow copy | Read-only |
| var items: :T | Explicit shallow copy | Mutable |
| items: ::T | Explicit deep copy | Read-only |
| var items: ::T | Explicit deep copy | Mutable |

These spellings are proposed source syntax approved for implementation;
they are not new TIR types. The parser must distinguish the parameter
separator from the modifier and preserve typed declarations, :=, ::= and
three-way selection. Exact whitespace/token normalization should be tested.
A default read-only parameter may borrow mutable array storage without
allocating an immutable snapshot merely to read from it. It is a read-only
view, not the same guarantee as an immutable let local.

For default mutable parameters, share mutable caller storage; when the
argument is an immutable array, establish independent mutable storage
according to the assignment boundary rule. Explicit parameter copy modes
always perform the requested copy independently of caller mutability.
The function can therefore require copying at its boundary, and the
caller can explicitly request a copy with .copy() or .deepCopy() at the
call site regardless of the function's policy.

```triad
func modify(var items: [ti<12>]) {
    items[0] = 99;
}
func modifyCopy(var items: :[ti<12>]) {
    items[0] = 99;
}
var numbers: [ti<12>] = [1, 2, 3];
modifyCopy(numbers);
print(numbers[0]); // 1
modify(numbers);
print(numbers[0]); // 99
```

The preview uses the approved parameter notation; it must not be presented
as runnable on the C4J-A source snapshot.

## Safety and remaining details

A read-only view must not become a route for modifying a protected immutable
source or for using a dangling borrowed reference. A conservative initial
lowering should copy when a read-only view is converted to mutable storage
or to a guaranteed immutable snapshot unless a compatible capability and
lifetime are proven. Escaping read-only views require retained ownership,
a safe transfer or an independent copy; bare borrowing cannot allow use
after final release.

Still to settle explicitly before implementation: mutable parameter rebinding
versus caller rebinding (recommended: local rebind, not out/ref semantics);
the exact policy for array returns and returned borrowed views; evaluation,
allocation accounting and fault precedence for parameter copying; migration
mode/target capability gating; value structs and nested mutable graphs.
Do not infer deep-freeze behavior for unsupported recursive types from the
flat-array rule. No new SYS selector, object tag or handle layout is assigned.

## Acceptance additions

- Verify all four ordinary assignment combinations, including reassignment
  of an existing var and mutation through multiple var aliases.
- Verify immutability in both directions after copying; include push/pop,
  reserve/relocation, clear, shallow copies and string children.
- Verify all six parameter combinations for mutable and immutable callers,
  including duplicate argument identities, temporaries, and read-only
  parameter diagnostics on attempted mutation.
- Verify ordinary read-only calls do not require a snapshot when a borrow
  is safe, but no returned/escaped value outlives its valid owner.
- Verify explicit copies at either call site or parameter boundary execute
  their specified copy operation once, with no redundant automatic copy.
  If both caller and callee explicitly request copies, both requests retain
  their specified effects.
- Verify lexical/parse ambiguity: typed declarations, ternary colon selection,
  parameter separators, := and ::=; unsupported forms fail clearly.
- Verify existing language/VM behavior stays unchanged until the new source
  semantics mode is selected and validated.

The baseline compiler and tests are unchanged. No .NET 10 execution tests
were run for this design supplement.
