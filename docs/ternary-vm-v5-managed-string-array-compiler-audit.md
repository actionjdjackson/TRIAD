# C4J-D7A — managed string-array compiler integration audit

Baseline: C4J-D6B, including the D6A analyzer corrections. D7A is a
source and contract audit of the reconstructed baseline, not a new
implementation or a runtime verification run. The author reported
passing D6B verification. No source grammar, TIR operation, VM selector,
image format, runtime behavior, or default profile is changed by D7A.

## Current boundary

The protected VM already implements a complete heap and guest-service
foundation for one-dimensional managed arrays of immutable strings.
D4A/D4B implement creation, ownership, access and mutation; D4C/D4D
implement reserve and adaptive growth; D5A/D5B implement shallow copy,
slice and concatenation; D6A/D6B implement topology-preserving deep
copy. See the [guest contract](ternary-vm-v5-string-array-services.md)
and its linked heap contracts. These are modeled VM operations, not
measurements on physical ternary hardware.

Scalar string integration does **not** need to be built again:

- [D2A](ternary-vm-v5-string-ownership-compiler.md) implements
  automatic sharing, counted scalar string homes, edge staging, literal
  caches, optional last-use release and normal-exit teardown.
- [D3A](ternary-vm-v5-string-copy.md) implements scalar `text.copy`,
  including the explicit scalar copy forms and tested ownership
  transfer.
- Both compiler features are opt-in. Scalar-only and raw scalar-array
  profiles must remain compatible. The backend does not yet expose
  the runtime's `enableStringArrays` flag.

The missing layer is the validated, typed translation from
`buf<string>` to managed **parent** and **child** ownership obligations.
The presence of guest services is not evidence of source compilation.

## Layer-by-layer findings

| Layer / file | Existing support | Remaining work or boundary |
| --- | --- | --- |
| `src/TRIAD.Compiler/TriadArrays.cs` and `TriadCompiler.cs` | String array literals, indexing, assignment copies, count, push/pop fallback in ordinary source | Explicit array copy forms are rejected; string push/pop do not use protected growth lowering. |
| `src/TIR.Core/Validator.cs` | Matching string array alloc, capacity alloc, load, store, copy, concat, slice, length/capacity, and typed block arguments | Reserve, in-place push, adaptive push, and scalar pop currently exclude string elements. Extend validation narrowly; mismatched types must remain rejected. |
| `src/TIR.Core/Memory.cs`, `Interpreter.cs` | Immutable host string values in buffers; copy preserves length, capacity and fixed policy; slice/concat create growable exact-length buffers; generic reserve, append and pop helpers | Check adaptive policy parity when admitting strings. Interpreter allocation budgets are cumulative and do not model VM reference counts. Deep identity-copy semantics need explicit treatment. |
| `src/TIR.Core/OwnershipAnalysis.cs` | Classifies string and buffer definitions, allocation/copy/slice/concat, loaded references, selections and block parameters; conservative SSA liveness | No `PopOp` result classification; a future string pop would be mislabeled scalar. Model its transferred owner without confusing it with a borrowed value or fresh allocation. |
| `src/TIR.Core/ProtectedArrayLifetimeAnalysis.cs` | Proof for raw scalar array releases | Explicit scalar/char/float whitelist excludes string arrays. Keep this separation; do not emit raw HFREE for managed parents. |
| `tools/TernaryVm.Backend/TernaryVmBackend.cs` | Expanded v5 scalar string services and ownership; raw protected scalar arrays | Admission and `Define` reject string-element buffers; buffer-result select is not admitted; concat/slice have no expanded lowering. Effect-only instructions bypass result-type admission, so typed operands still need explicit routing. |
| `tools/TernaryVm.Core/ExpandedVmMachine.cs` | Selectors 3663–3675; independent gated runtime string-array profile | No new service is necessary to perform array operations. Profile mismatch detection before any stack/heap allocation remains a design question. |
| `tools/TernaryVm/Program.cs`, additional target emitters | Existing CLI and legacy/typed-entry profiles | Keep unchanged for the initial API-only integration. Other targets must implement or explicitly reject any newly admitted operation; never fall through to a raw buffer representation. |

The existing expanded backend allows parameterless entry and scalar/void
return. String and array entry/return ABI, printing, aggregates, nested
arrays, general cyclic graphs, and trap unwinding are not in the
initial integration. Inlined internal calls remain subject to
existing source value-copy rules.

## Preserve source semantics

The ordinary TRIAD array contract in [arrays.md](arrays.md) copies
values at variable initialization, assignment, function argument and
array return boundaries, and for iteration snapshots.
`CopyIfArray` emits `mem.copy`; raw TIR aliases instead keep a
shared buffer identity. Do not replace source-level copies with
parent aliasing merely because HREF can retain a parent. Shallow
string-array copies have independent mutable parents and shared
immutable child strings. This is distinct from scalar string
assignment, which can share the immutable string itself.

Explicit scalar copy operators `:=`, `::=`, `.copy()` and
`.deepCopy()` intentionally reject arrays today. Any later array
extension must avoid both accidental extra copies at assignment
boundaries and changes to existing ordinary assignment. Evaluate
the operand once. Deep copying must preserve duplicate-handle
topology, not merge merely equal text, and leave zero strings
canonical. A source-visible identity contract for host backends
must be reviewed rather than inferred from host string interning.

Current string-array pushes fall back to one-element temporary
allocation and concat (or direct concat for an array argument).
Pop falls back to length arithmetic, load/slice, and rebinding.
The fallback uses `ti<40>` count subtraction; expanded v5 only
admits a restricted, one-word-representable subset of wide count
definitions, not general wide arithmetic. Merely adding slice and
concat selectors will not make all existing source pop/iteration
programs compile. Audit count lowering and preserve checked bounds;
no blanket acceptance of wide arithmetic.

Protected growth options currently select supported integer,
floating-point and char cases. Do not silently switch the default
string-array source policy. A later opted-in string growth profile
must preserve argument-before-mutation order (including
`a.push(a.pop)` and `a.push(a)`), snapshot iteration, checked
bulk-pop counts and fixed-capacity behavior. In particular, replacing
an array via an exact-length slice versus mutating its length in
place has different capacity/policy semantics. Keep that decision
separate from the initial compiler integration.

## Proposed managed-home contract (for D7B review)

Generalize the D2A expanded owning-home predicate to scalar strings
and admitted managed string-array parents, based on their validated
types and explicit compiler profile. Do not enable legacy paired or
compact-reference paths, infer managed kind from numeric bits, or put
a managed parent through the existing raw protected-array address/tag
helpers. A null home is no ownership obligation; a live array,
including a zero-length array, has a nonzero parent identity. Empty
string elements are zero.

| TIR operation | Guest lowering | Result / source obligation |
| --- | --- | --- |
| `mem.alloc`, `mem.alloc.capacity`, `mem.alloc.fixed` | HSANEW 3664: r0 length, r2 capacity, r3 +82/-82 | Fresh parent in r0; initialize/install once. |
| `mem.len`, `mem.capacity` | HSAINFO 3665: r0 parent | Borrow parent; select r2 or r3, check result width. |
| `mem.load` | HSALOAD 3666: r0 parent, r2 index | Owning child in r3; transfer to result home, no additional retain. |
| `mem.store` | HSASTORE 3667: r0 parent, r2 index, r3 string | Borrow existing roots, service retains independent child edge before replacing old edge. |
| `mem.push.inplace` | HSAAPPEND 3668: r0 parent, r2 string | Borrow child, service adds one edge. |
| `mem.pop` | HSAPOP 3669: r0 parent | Removed edge transferred to r3; install as owning child, no additional retain. |
| `mem.reserve` | HSARESERVE 3670: r0 parent, r2 minimum | Borrow parent; identity and children unchanged. |
| `mem.push.adaptive` | HSAPUSHADAPT 3671: r0 parent, r2 string | Borrow both; separate adaptive profile gate. |
| `mem.copy` | HSACOPY 3672: r0 source | Fresh parent in r0; original source root remains accounted for. |
| `mem.slice` | HSASLICE 3673: r0 source, r2 start, r3 count | Fresh growable exact-length parent. |
| `mem.concat` | HSACAT 3674: r0 left, r2 right | Fresh growable exact-length parent. |
| Future explicit array deep copy IR | HSADEEPCOPY 3675: r0 source | Fresh parent with independent nonempty child graph; defer IR design. |
| `tselect3` and parallel block arguments | HREF 3663 | Borrow before retaining; acquire every nonidentity incoming obligation before releasing any overwritten homes. |

A fresh or transferred owner is installed directly after preserving
it across old-home release; a borrowed selection must retain before
replacement. The VM's successful load and pop have already acquired
or transferred the returned obligation. Treating either result as
borrowed leaks a count; treating a selected borrowed owner as fresh
risks premature reclamation. Install result owners before clearing
operand homes, including the last parent that reaches a child.

Each executed definition can overwrite a permanent home on a
backedge. Reuse D2A's demand-zero homes, safe replacement, staged
parallel edges, one-word roots, literal cache policy, and scalar/void
exit-save scratch. Parent aliases add parent obligations, not child
edges. A final parent release visits the remaining live child edges
inside the heap; the compiler must not release those edges
individually. Dropping direct child roots and dropping parent roots
in either order is safe if every obligation was counted correctly.
Do not assume arbitrary trap unwinding or a guest instruction-budget
stop can discard transient roots: the former remains terminal and
the latter may resume.

Keep the optional last-use pass off for initial correctness testing.
Once all origins and uses are classified and tested, apply the
existing SSA liveness rules conservatively to both kinds of home.
Do not apply raw static HFREE, unproven transfer elision, or
copy-on-write inference to managed array parents.

## Profile decision required before D7B

Proposed compiler API: an appended, default-false
`enableStringArrays` flag requiring `expandedV5`,
`enableStringServices` and `enableStringOwnership`; adaptive
push still requires its existing independent gate. Do not add an
image flag or change CLI defaults in this first increment.

D2A emits HREF(null, mode 0) before frame creation and TIR step
accounting; this proves the scalar ownership service is present.
It cannot distinguish the scalar-only ownership runtime from
the array-enabled runtime: both accept HREF on zero.
HSAINFO(null) is not a successful no-op probe.

Two possible policies for author review:

1. Retain the scalar HREF probe. Require matching compiler/runtime
   flags in the caller and let the first HSA service fail closed with
   InvalidSystemCall on a scalar-only runtime. No new ABI, but earlier
   stack/heap work may have occurred; the scalar early-failure guarantee
   does not extend to an array capability mismatch.
2. Preserve early rejection by adding an explicitly approved
   nonallocating array capability mechanism (a successful gated
   probe or separately specified image/loader capability contract).
   This has an ABI/format or loader compatibility cost and requires
   its own guest/profile tests before compiler lowering. Merely
   issuing an invalid-null array call cannot implement it.

Recommendation: option 1 for the explicitly opted-in API research
profile unless the author requires strict pre-frame rejection.
No profile policy is implemented by this audit.

## Revised implementation and verification order

| Increment (proposed) | Scope and exit gate |
| --- | --- |
| D7A | This audit, typed ABI map, source-semantics and profile review. Doc-only patch. |
| D7B | Conservative managed parent roots plus alloc/capacity allocation, info, load, store, shallow copy, and typed block/selection edges. Test direct TIR and basic source arrays, zero/empty, overwritten homes, duplicate aliases, exit cleanup, profile rejection and mixed raw/managed arrays. No growth semantics changes. |
| D7C | Narrow validator and origin extensions for string reserve/in-place/adaptive push/pop; interpreter differential; add concat/slice; opt-in source growth and bounded-count lowering after policy review. Test fixed/full, empty pop, nested argument evaluation, bulk operations, traps and allocation failures. |
| D7D | Explicit shallow/deep array copy forms and any dedicated deep-copy TIR operation, with host/target behavior reviewed. Test identities, duplicate topology and independent parent contents, evaluation once, no redundant copies. |
| D7E | Last-use for managed parents and children, then separately evaluate any proven transfer optimizations. Compare conservative and optimized results and high-water marks. |
| D7F | Full cross-layer differential/stress evidence, opt-in/default compatibility and documented limitations; tag only after the author verifies. |

Tests should use the existing scalar compiler suites
(`ExpandedVmStringOwnershipCompilerTests`,
`ExpandedVmStringCopyCompilerTests`, `ScalarCopyTests`) and
heap/guest suites (`ExpandedVmManagedStringArrayTests`,
`ExpandedVmManagedStringArrayGrowthTests`,
`ExpandedVmManagedStringArrayCopyTests`,
`ExpandedVmManagedStringArrayDeepCopyTests`,
`ExpandedVmStringArrayServiceTests`) as regression gates.
Add managed compiler-specific tests rather than treating guest
service tests as compiler coverage.

Include exact scalar/char/float/void returns, empty parents that
contain no scalar string SSA definitions, repeated loaded/pop child
roots surviving parent removal, self-store, duplicate/cyclic edge
copies of parents, branch-specific dead roots, literal cache roots,
and a one-page bounded loop. Inspect live managed objects/words
and ownership edge counts as well as content and traps. Check
profileGrowth on/off, machine pause/resume in ownership staging,
and TIR versus VM budget distinctions. Compare interpreter
values/traps under equivalent admitted operations, not its
cumulative host allocation budget with the VM's reusable heap.

Hypothesis for future bounded-loop evidence: with fixed-sized
parents/children and a finite number of counted homes, replacing
old owners should bound live managed storage across iterations;
last-use reclamation may reduce that high-water mark further.
Measure these hypotheses after implementation, not in D7A.
No quantitative performance prediction is asserted here.

## D7A validation status

Static inspection of the D6B baseline and patch whitespace/application
checks only. This document changes no executable file. The .NET SDK
was not available in the audit workspace; the author can repeat the
usual targeted and full Release tests on the development machine.
No additional test pass, benchmark, commit, or tag is claimed.
