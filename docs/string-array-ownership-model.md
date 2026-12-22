# D7E-2 — Proposed ownership rules for named string arrays

For the opt-in source implementation of these rules, see [D7E-4B2](ternary-vm-v5-string-array-identity-compiler.md).
The following describes the original standalone experiment.

This standalone experiment follows [D7E-1](ternary-vm-v5-managed-string-array-last-use.md).
The [current compiler](arrays.md) still copies ordinary array assignments.
The CLI rejects `~` today. This proposal uses `~=` for a snapshot and
leaves `==` and `<=>` unchanged. It introduces no source mode, VM selector,
heap layout or change to the existing default.

## Assignment and mutation

An array identity groups the names that must observe the same edits.
Each identity refers to one storage object. Independent identities may
temporarily read the same storage. Consider this proposed syntax.

```triad
var a: [string] = ["A"];
var b: [string] = a;
var c: [string] ~= a;
let saved: [string] = b;
b[0] = "B";
a.push("C");
```

Both a and b now contain ["B", "C"]. Both c and saved still contain ["A"].
An edit through c would also leave a, b and saved unchanged.

| Binding from an existing name | Identity | Initial storage | Immutable string children |
| --- | --- | --- | --- |
| `var` from `var` with `=` | Same | Shared | Same |
| Either binding is `let` with `=` | New | Shared | Same |
| `~=` | New | Shared | Same |
| `:=` | New | Independent | Same |
| `::=` | New | Independent | One fresh clone per distinct nonempty child |

A binding can be declared immutable with any of these forms. An existing
immutable binding rejects mutation and reassignment. Rebinding a mutable
name changes that name alone. For example, after `b ~= b`, b has its own
identity and a retains the earlier one. Destroying a binding removes only
that name. The last name disappearing ends the modeled identity.

1. Evaluate inputs before changing the receiver. Read all source cells for
   an append before writing, including when the source is an alias.
2. Reject invalid indices, negative counts and over-pops before detaching.
   Appending an empty array and popping zero leave storage unchanged.
3. If another live identity uses the storage, prepare private storage for
   the writer. Multiple names for one identity do not force a copy.
4. When capacity is insufficient, grow and detach in one replacement.
   Publish through the writer's identity only after preparation succeeds.
   All intentional aliases follow that replacement.
5. Scalar pop returns the final element. Bulk pop returns the suffix in
   its original order. The model compares returned values and does not
   bind a new suffix array. Explicit deep copies keep repeated edges,
   distinguish equal text in distinct objects and preserve canonical empty.

## Reproduce

From the repository root with Python 3.10 or newer, run

```sh
python3 -B scripts/check_string_array_ownership.py
```

The script checks storage and child identities, drops the last snapshot,
injects failure on replacement and exercises all 32 combinations of source
mutability, destination mutability, operator and writer. An independent
oracle represents values as tuples and propagates edits through explicit
alias sets. It has no shared-storage logic. Every step compares values,
alias groups, permissions and results or errors.

A Python 3.12.16 run with seed 71202, 1,000 traces and 100 steps per trace
matched on 73,739 accepted operations and 26,261 expected rejections.
The model classified 6,788 updates as detachments (including simultaneous
growth), 9,317 as growth alone and 20,504 as in-place edits. These counts
describe the generated cases. They do not estimate production costs.

## Boundary for D7E-3

The model scans live names and uses exact-fit growth and Python scratch
lists. It models replacement failure only. It cannot establish guest
allocation costs, frame availability, reference overflow or VM atomicity.
Do not use the total HREF count as a snapshot count. Temporary owners,
multiple bindings and separately writable identities have different roles.

Before selecting a representation, demonstrate the same observations for
indexed writes, push, pop and rebinding when a backing array moves. The
current fallback may rebind a single name on growth, so simply removing
`mem.copy` would break aliases. Keep function boundaries, iteration snapshots,
primitive arrays and the existing compilation mode unchanged. A future
opt-in implementation must compare the interpreter and VM with these cases
and test failure before publication under actual heap pressure.
