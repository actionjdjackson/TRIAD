# C4J-D7C-2B-1 — copy-based bulk source compatibility

Baseline: author-verified D7C-2A (all requested Release tests passed;
exact counts were not supplied). The author approved compatibility first,
before a separately reviewed atomic bulk-mutation design.

## Hypothesis and scope

A restricted, statically proven `ti<40>` length subtraction can be
represented exactly in the existing signed 27-trit VM word. This should
enable existing source concat/suffix-pop lowering with no changes to
source semantics, TIR arithmetic, guest ABI, capacity semantics or heap
transactions. Every admitted subtraction must agree with the reference
integer operation, including negative remaining lengths that cause
the existing slice service to reject an excessive count. Normal exits
should reclaim both input and construction-result owners. These are
predictions, not execution evidence.

The default compiler and the three fixed-factor and adaptive compiler
modes still use `mem.concat` for array-valued push and two `mem.slice`
operations for bulk pop. The latter returns the removed suffix in its
original order and rebinds the receiver to the prefix. Each construction
is a separate protected transaction; the pair is not a new atomic bulk
mutation. Constructed parents have exact-length growable capacity,
including for zero-count pop as in the existing lowering. No in-place
bulk capacity retention is claimed. The default scalar pop's existing
load/slice lowering can also benefit from the count proof.

## Exact bounded-count proof

The expanded backend, only when managed string arrays are enabled, admits
a `tsub.checked` of type `ti<40>` whose left operand is a direct
`mem.len` of a validated string-element buffer. The right operand must
have a successful-value interval [m, M] such that, with L the logical
address-space word count and W = (3^27 - 1)/2,

- M <= W
- L - m <= W
- m <= M

Every successful length is in [0,L], so the exact difference lies in
[-M,L-m] and fits the signed word. L is a conservative bound rather than
a particular allocation length, even for a sparse or relocated array.
Constants have singleton intervals; lengths and capacities have
nonnegative intervals bounded by L; text counts by 3L (three UTF-9T
units per word, at least one unit per scalar). Successful checked
integer conversions preserve the value, so intersect their source and
destination representation intervals. Other supported scalar
definitions and block parameters use their declared signed range.
The proof walks conversion definitions iteratively and uses the full
validated definition/type map, independent of block enumeration order.
It does not assume values from unexecuted branches or prior lengths.

A proven subtraction emits the existing checked word SUB and CHK 27.
Its TIR result remains ti<40>; the exact mathematical value in the word
is not narrowed modulo a word, clamped, or silently retyped. A negative
count can make the difference larger than the length, and an excessive
count can make it negative; those values must reach the existing
slice bounds checks rather than being converted to an unrelated
arithmetic overflow. The largest positive word count is admissible;
the most negative word count is not (length minus it may overflow a
word). Conservative rejection also applies to unconstrained signed
ti<27> counts and impossible conversion intervals. Narrow computed
counts such as ti<12>, exact word-sized constants and count queries can
be admitted. General wide comparisons, addition, arbitrary subtraction,
wide block parameters and wide return types remain rejected. Raw scalar
array behavior and non-expanded backends are unchanged.

## Proposed acceptance gates

Seven tests check all five source compiler choices, including the
ordinary copy-based default, for self-concat, nested suffix extraction
and reappend, old captured parents, zero/full pop, copy isolation,
Unicode, and negative/excessive count traps. Direct validated TIR tests
check the largest positive signed-word count and the conservative
negative bound, and reject unrelated wide subtraction, raw-array
length subtraction, unproven full-width counts, and general wide
addition. Test a bounded 100-iteration self-concat/suffix-pop workload
on one heap page; expect profile on/off equivalent instruction counts,
complete normal-exit reclamation and a conservative 150-word live
logical heap bound, not a measured exact peak.

No new guest selector or runtime code was added. D7C-2B-2 will require
a separate reviewed design for in-place bulk push/pop, growth based on
total required length, capacity preservation and failure atomicity.

Run on the author's machine:

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArrayBulkCompilerTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmManagedStringArray
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

The workspace does not have a .NET SDK. Patch applicability, interval
modeling and static inspection are not live execution evidence.

### Subsequent heap increment

[C4J-D7C-2B-2A](ternary-vm-v5-managed-string-array-bulk-mutation.md)
adds the protected heap-only atomic bulk transactions; guest and
source lowering remain unchanged.

[C4J-D7C-2B-2C2](ternary-vm-v5-managed-string-array-bulk-source.md)
adds separately enabled atomic bulk source paths; this copy-based
compatibility path remains an available research control.
