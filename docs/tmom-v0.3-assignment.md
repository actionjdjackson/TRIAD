# TMOM v0.3 — reference assignment and explicit copying

Decision record: 2026-12-20. Author-approved language direction, **not yet
implemented**. Baseline: C4J-A source archive
`TRIAD-M1D-F3C-E3D-C4J-B1-base.zip`. This is a separate design checkpoint;
it does not change C4J-B1's scalar-string ABI or claim that the C4J-A baseline
supports these operators.

## Approved decisions

- Strings are immutable; ordinary assignment shares their backing object.
- Mutable arrays have reference semantics: mutation through one alias is
  observable through another alias of the same array object.
- `=` is ordinary assignment; value types retain their value semantics.
- `:=` explicitly copies the right-hand value, equivalent to `.copy()`.
- `::=` explicitly deep-copies the right-hand value, equivalent to
  `.deepCopy()`.
- The compiler infers borrowing, ownership transfers, and last-use reclamation
  when their safety is provable, using runtime ownership management otherwise.
  These optimizations cannot invalidate a source-level live reference.

This supersedes the *future language direction* of source-array value copying
on ordinary initialization and assignment. Existing implemented contracts in
[arrays.md](arrays.md), [language-spec.md](language-spec.md), and
[tir-spec.md](tir-spec.md) remain descriptions of the baseline until the
semantic migration is verified. Do not retroactively reinterpret older research
results or silently enable the new semantics for legacy targets.

## Proposed surface grammar

Use the existing declaration syntax, not an unimplemented type-first syntax:

```triad
var a: [string] = ["Hello", "World"];
var b: [string] = a;
var c: [string] := a;
var d: [string] ::= a;
b[0] = "TRIAD";
print(a[0]); // TRIAD
print(b[0]); // TRIAD
print(c[0]); // Hello
print(d[0]); // Hello
```

The two explicit operators are statement-level assignment forms (also allowed
as declaration initializers); they are not infix expressions or compound
arithmetic operators. Lex contiguous `::=` before `:=`, and both before
individual colon/equal tokens. Preserve the typed declaration colon and
ternary selection `selector : negative : zero : positive`. Declaration
initialization and subsequent assignments must follow the same copy policy.

For an already-declared mutable binding, `b := a;` has the intended meaning
of `b = a.copy();`; it is not a type declaration. Method receivers and RHS
expressions evaluate once. Copies are completed before publishing a new
destination value. If the destination is an indexed element, retain the
existing capture/evaluation order whenever that form is enabled.

| Value | = | := / copy() | ::= / deepCopy() |
| --- | --- | --- | --- |
| bool, trit, integer, float, char | Value | Value | Value |
| string | Share | Distinct nonempty immutable object | Same as copy |
| numeric/char array | Share array | Independent array | Independent array |
| string array | Share array | Independent array, shared string objects | Independent array, duplicate nonempty strings |

Canonical empty-string handle zero is unchanged; it cannot have distinct
allocated copies. Zero-length arrays remain real array objects with identity
and capacity policy, not a string sentinel. All explicit array copies
preserve element type, logical length, capacity and growable/fixed policy
where the target supports these properties. Copying unused capacity must not
expose stale or uninitialized elements.

For value structs, reference-containing structs, nested arrays, identity
inspection, cyclic graphs and generic copying, defer semantics until their
separate contract is reviewed. For a future graph-deep-copy API, preserve
internal alias topology rather than duplicate a shared child once per edge;
canonical empty strings remain the exception. No public handle exposure
or identity-comparison operator is introduced here.

## Source audit and migration blockers

The C4J-A archive has an explicit source-array value-copy contract. In
`src/TRIAD.Compiler/TriadCompiler.cs`, CopyIfArray is called for local
initializers, assignments, argument passing and return values.
`TriadArrays.cs` implements CopyIfArray by emitting mem.copy, recursively
handling flattened structs. It also uses CopyIfArray for iteration snapshots.
Do not globally replace that helper: snapshot copies and value-struct
contracts need separate treatment.

The current lexer has individual colon and equals tokens, but neither new
assignment token. ParseStatement requires "=" for declarations and knows
ordinary, compound and increment/decrement assignment. Update the token
pattern, declaration/update parsing, indexed/field/destination paths and
counted-for clauses deliberately; preserve diagnostics for invalid combinations.
The existing type/member binder does not recognize string/array copy methods.

Ordinary ArrayValue push/pop uses mem.concat or mem.slice and *rebinds the
named local*. Merely deleting mem.copy would therefore make indexed writes
alias but make resizing break aliases. The expanded VM experimental adaptive
path already uses mem.push.adaptive and certain mem.pop operations with
stable handle identity. Extend that model to all supported resizing/mutation
operations, including bulk push/pop, and implement equivalent behavior in
the interpreter and each supported backend. Raw TIR mem.copy must continue
to mean an independent allocation; raw TIR buffer aliasing already exists.

Existing tests in TriadArrayTests assert assignment independence, independent
push results, immutable array contents, parameter/return copies and snapshot
iteration. Keep legacy expectations under old mode; admit new-mode equivalents
only when migration rules are settled. Existing benchmark sources may also
depend on implicit copies; archive legacy runs unchanged.

## Additional language decisions requiring review

1. **let and immutable parameters.** Recommended: let prevents rebinding and
   mutation through that binding (read-only view), but an independent var
   alias may mutate the same array. This deliberately changes the old guarantee
   of immutable contents. Alternatively enforce deep immutability, which would
   constrain mutable aliases. Confirm before adopting either policy.
2. **Calls and returns.** Recommended: share array identity on input/return,
   with read-only parameter bindings and explicit .copy() for isolation.
   This is a separate migration from assignment and needs confirmation.
3. **Compatibility gate.** Recommended: introduce an explicitly selected
   research/source semantics mode until interpreter, Expanded VM and supported
   native targets agree. Exact version/flag spelling is not assigned.
4. **Copy observation and budgets.** Explicit nonempty string copying requires
   a distinct modeled object even though text equality is content-based.
   Do not optimize away a required copy allocation or modeled exhaustion
   without a separately reviewed effect/budget contract. Reference-count
   inspection is diagnostic only; no user-visible reference count promised.

Retain snapshot semantics of for-in, source evaluation order, lazy control
flow, bounds checks, immutable text and distinct scalar types. Describing
these proposals is not approval of new struct or function-call semantics.

## Protected ownership and lifetime rules

C4J-A specifies strings as generation-checked 27-trit references,
canonical zero for empty, object marker 83, and string-array element tag
82 reserved. Keep that representation and the already approved C4J-B1/B2
construction/count/index/comparison/concat/slice selectors (3655–3661).
No new selectors or metadata words are allocated by this document.

Begin scalar integration with stack-staged validated UTF-9T and execution-
lifetime caching of literals; cached handles must remain pinned or otherwise
owned for the lifetime of the cache. Do not free them merely because a
source variable dies. Reclamation of other strings is enabled only after
relevant ownership proofs and runtime enforcement exist.

Use existing SSA reference-origin and liveness analysis as inputs, not as a
release schedule. An owning container edge is distinct from an SSA reference.
For each of the following operations, obtain all required validation,
ownership and storage before publishing effects:

- Load: borrow when the lifetime of the containing owner is guaranteed;
  establish ownership when the reference escapes or survives a mutation.
- Store: retain or transfer the incoming object before releasing the old
  object; self-assignment must not free the object. Zero is a no-op owner.
- Push: establish ownership of the new live element before publishing length.
- Pop: transfer the removed edge to the caller if needed, otherwise release it.
- Copy/slice/concat: each independently stored edge owns a reference to its
  child; duplicate handles in distinct slots count as distinct edges.
- Deep copy: create and validate all required child duplicates and the
  independent parent; clean up unpublished allocations on failure.
- Reserve/relocation: preserve parent identity, transfer existing edges
  without retaining/releasing twice, and maintain generation checks.
- Clear/array release: release exactly the live child edges, not spare capacity.
- Static last use: release only an object whose identity, aliases, container
  edges and escape status are proven safe across CFG paths and loop instances.
- Runtime shared owner: count actual ownership obligations, not all live
  source-level names. Protect metadata against overflow, underflow, raw guest
  corruption and unauthorized frees.

No direct/free or retain/release ABI is selected here. Design ownership
metadata, state transitions, raw-service restrictions, trap precedence and
failure atomicity before enabling reclamation. Do not use a hidden host-only
reference count as the authoritative modeled VM state.

## Sequencing and acceptance gates

1. C4J-B1/B2: finish scalar string operations with execution-lifetime
   retention. Keep approved SYS 13 interface and C4J-A baseline invariants.
2. C4J-C: protected string-handle arrays, tag validation, stable parent
   identity, scalar and bulk mutation, independent shallow/deep copies.
   Any initial execution-lifetime implementation must state its limitations.
3. TMOM syntax/semantics migration: lexer, bound copy operations, explicit
   source mode, identity-preserving mutation, copy effects and target
   support gates. Add TIR operations only where existing operations cannot
   express the required behavior, with validator, parser, interpreter and
   each backend's support/rejection decision.
4. C4J-D: shared runtime ownership, pinned literals, retain/release,
   failure-atomic operations and conservative static reclamation.
5. Differential verification against the reference interpreter; run full
   regression tests, constrained-heap experiments and profiling on/off.
   Compare execution-lifetime allocation, conventional reference counting
   and hybrid management using equivalent semantics and workload outputs.

## Acceptance examples (future tests, not executable on C4J-A)

Use typed source declarations shown above. Add tests for each of these:

| Case | Required result |
| --- | --- |
| b = a; b[0] = new | a observes replacement |
| b = a; b.push(x); b.pop() | a observes each length/content change |
| b := a; b[0] = new | a unchanged; initial child objects shared |
| b ::= a; b[0] = new | a unchanged; distinct nonempty child allocations |
| b = a.copy() / a.deepCopy() | same copy semantics as shorthand |
| a := a / a ::= a | valid replacement after copy; no early free |
| empty string/copy/deep copy | canonical zero |
| empty array copy | independently mutable parent |
| source RHS effects | exactly once, in specified order |
| invalid index/type/immutable receiver | diagnostic or existing specified trap |
| supplementary Unicode, embedded NUL | identical scalar sequence in copy |
| alias survives pop/store/clear/array release | child remains accessible |
| duplicate child references | correct edge multiplicity and final release |
| growth/frame exhaustion/fault | no premature release or published partial copy |
| branches, loops, select, return escapes | safe borrows/transfers and final release |
| pinned literal cache | no stale handles or duplicate on repeated literal |
| for-in mutation | original snapshot visited in order |
| unsupported target | diagnostic before image publication |
| ternary selection and typed colon | existing syntax and semantics unchanged |

Handle identity checks must use protected runtime/unit diagnostics, not a new
source-level identity feature. Distinguish raw C4J-A regression evidence from
new results. Required validation on a .NET 10 environment:

```sh
dotnet test tests/TIR.Tests -c Release --filter 'FullyQualifiedName~TriadArrayTests|FullyQualifiedName~StringOperationTests|FullyQualifiedName~OwnershipAnalysisTests'
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test TRIAD.slnx -c Release
```

No tests of the new behavior have executed as part of this design record.
The source snapshot has no Git metadata and the design environment lacks
.NET 10. This document is not an implementation or verification artifact.
