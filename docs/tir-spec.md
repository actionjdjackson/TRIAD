# TRIAD Intermediate Representation (TIR) — implemented contract

CX4 adds first-class complex scalar values with one step per executed complex instruction. See [complex scalars](complex-cx3-cx4.md). [CX6E1](complex-cx6e1-source-tir.md) admits both complex formats as homogeneous buffer elements; each executed memory instruction still costs one TIR step. [CX6F](complex-cx6f-acceptance.md) records the end-to-end and exact-budget checks.

**Scope:** Phase 4E documentation consolidation, December 2026. This is an index and summary of the implemented typed SSA representation, not a new language or instruction-set revision. The normative behavior is shared by the IR model, parser, validator, reference interpreter and the linked operation contracts. Target-specific lowerings have additional restrictions.

## Representation and validation boundary

TIR describes one parameterless entry function with labeled basic blocks, typed SSA definitions, block parameters and explicit terminators. The source compiler inlines supported calls and flattens value structs before emitting TIR; TIR is not a general separately linked function/module format. Source nominal enum identity is checked before lowering.

- [`Ir.cs`](../src/TIR.Core/Ir.cs) defines the C# records and type system.
- [`TirParser.cs`](../src/TIR.Text/TirParser.cs) parses textual IR. [TIR-SYNTAX.md](../TIR-SYNTAX.md) documents the original grammar and subsequent syntax extensions.
- [`Validator.cs`](../src/TIR.Core/Validator.cs) is the trust boundary, including for object-built IR. It copies caller-owned collections before validating, so later mutation of the raw program cannot change the validated snapshot.
- [`Interpreter.cs`](../src/TIR.Core/Interpreter.cs) supplies the reference execution model. The interpreter validates raw programs automatically; backends consume validated programs.

```tir
func @compare() -> ti<12> {
entry:
    %a: ti<12> = const 7
    %b: ti<12> = const 10
    %cmp: trit = tcmp3 %a, %b
    switch3 %cmp, less(%a), equal(%b), greater(%a)
less(%low: ti<12>):
    br merge(%low)
equal(%same: ti<12>):
    br merge(%same)
greater(%high: ti<12>):
    br merge(%high)
merge(%result: ti<12>):
    ret %result
}
```

SSA names have unique definition sites; all uses must be defined and dominated by their definitions. Same-block uses must follow their definitions. All blocks must be reachable in the static CFG; entry cannot have incoming edges. Terminators specify successors and exact argument lists; parameter types and arity must match. Edge arguments bind simultaneously, including on self-edges and loop swaps. The `switch3` target order is negative, zero, positive. TIR `tselect3` selects among already-computed operands; lazy source selections instead lower to control-flow branches.

## Types and operation families

| Type | Reference semantics |
| --- | --- |
| `bool` | 0/1, distinct from `trit`; not an ordinary arithmetic operand |
| `trit` | Numerical balanced digit −1/0/+1, distinct from `ti<1>` |
| `ti<N>` | N=1..256; symmetric range ±(3^N−1)/2; checked arithmetic |
| `tf<P,E>` | P=2..256, E=2..9; exact reference rounding and special-value rules |
| `char`, `string` | Unicode scalar and immutable scalar sequence |
| `buf<T>` | Mutable typed allocation with length and capacity; T is a supported non-buffer value type |
| `void` | Return-only completion type; no SSA definitions or parameters |

Explicit conversions preserve the documented type and range checks. There is no implicit widening or reinterpretation of buffer handles. The operation-specific contracts below give exact rules; a target may reject valid TIR outside its supported subset.

| Family | Contract |
| --- | --- |
| Checked integers, comparison, range, selection | [Text syntax](../TIR-SYNTAX.md), [algorithms](../ALGORITHMS.md), [correctness](../CORRECTNESS.md) |
| Tritwise operations, shifts and digit access | [Digit operations](../DIGIT-OPERATIONS.md) |
| Float arithmetic, predicates, classification and conversion | [TIR floats](tir-floats.md), [float reference](floating-point.md) |
| Buffer allocation, length, load, store, copy, concat, slice and print | [Memory](../MEMORY.md) |
| Unicode literals, concatenation, comparisons, indexing, counting, slicing, explicit scalar copying and formatting | [Text](text.md), [string operations](string-operations.md) |
| Enum membership | [Runtime enum checks](TRIAD-v0.6.3-RUNTIME-ENUM-CHECKS.md) |
| Operand-free return | [Void functions](void-functions.md) |

`enum.checked` is an explicit runtime membership check over a nonempty distinct set of representable integer members; invalid values trap. It does not serialize nominal enum identity. `StoreOp` and `PrintOp` are effect-only instructions with a null destination. `ReturnVoid` is a terminator, not an SSA definition.

## Reference execution and effects

`TirInterpreter.Run` accepts raw or validated IR. Defaults are 100,000 instruction/terminator executions, 1,000,000 cumulative allocated cells and 10,000 cumulative allocations. Memory budgets may be zero. Each run starts with fresh state; aliasing through buffer handles is intentional, whereas copy operations create independent allocations. Untaken paths are validated but not executed. Checked arithmetic, invalid bounds, zero divisors, membership failures and budget exhaustion are observable traps; transformations must not silently remove effects or change required checks.

Source value arrays use copy semantics through lowering; this does not change TIR handle aliasing. [Ownership analysis](tir-ownership-analysis.md) provides reference origins and liveness for the VM backend, with later [ownership slots](ternary-vm-ownership-slots.md), [last-use](ternary-vm-last-use.md) and [parallel edges](ternary-vm-ownership-edges.md) contracts governing lifetime lowering. There is no general TIR free instruction, raw pointer type, or physical memory layout. The reference interpreter's cumulative budgets are distinct from the managed VM's bounded reclaimable heap.

## Execution and research paths

- Reference interpreter: exact arithmetic and TIR semantics, independent of a physical processor.
- [Hybrid ALU runner](ternary-alu-contract.md): routes selected operations through digit-level ALU algorithms while retaining interpreter control flow and other semantics.
- [TernaryVM](ternary-vm-contract.md): lowers the supported subset to encoded 27-trit images, with F27 floats, bounded RAM and documented monitor/ownership extensions. VM steps and TIR steps are different metrics.
- [Conventional and REBEL6 targets](targets.md): independent capability and validation boundaries; no universal target parity is implied.

## Reproduce and extend

```sh
dotnet run --project src/TIR.Interpreter -c Release -- examples/sum.tir --check
dotnet run --project src/TIR.Interpreter -c Release -- examples/sum.tir
dotnet test TRIAD.slnx -c Release
```

When adding an operation, reconcile the IR record, textual parser, validation, reference semantics, compiler emission, each supported backend and regression tests. Unsupported targets must reject rather than approximate the operation. Preserve historical evidence and distinguish new validation runs from existing results. See [research methodology and results](research-results.md) for the Phase 4E architectural baseline; it does not establish full language conformance or native hardware performance.

### Expanded typed buffer reserve

`mem.reserve %buffer,%minimum` is a destinationless mutating effect supported
by the interpreter and expanded v5. See [array growth contract](ternary-vm-v5-array-growth.md)
for capacity, aliasing, resource accounting and trap semantics.

### Experimental adaptive push

`mem.push.adaptive %buffer,%value` mutates a buffer with an exactly matching
registered scalar element operand: `ti<1..27>`, `trit`, `bool`, `tf<18,9>`,
`tf<21,6>`, `char`, or `string`. It has no result. The interpreter
charges one step before any mutation. Spare capacity allows a single append
even for fixed buffers. A full fixed buffer traps with `IndexOutOfBounds`.

For a full growable buffer, try capacity 1 from zero, otherwise 3×, 2×,
then 1.5× rounded up. Clamp to 387,420,486 (387,420,485 for strings) and skip duplicates and sizes
that do not grow. Choose the first replacement that fits Array.MaxLength
and the remaining cell budget while the old capacity is still charged.
If none fits, trap with `MemoryLimitExceeded` and leave storage unchanged.
On success, release the old cell charge and append once on the same buffer.
Aliases see the mutation. Independent copies retain their prior contents.
Capacity depends on available resources. The interpreter models cells only.
See the [adaptive push design](ternary-vm-v5-adaptive-push.md) for VM constraints.

### Managed string-array effects (C4J-D7C-1)

`mem.reserve`, `mem.push.inplace`, `mem.push.adaptive` and `mem.pop`
now admit matching `buf<string>` operands in validated TIR, in addition
to their existing supported types. Reserve expects an integer minimum;
push requires an exact string operand; pop produces a string result
and removes the final element. Reserve and push mutate the existing
parent, so TIR aliases observe the change. Fixed arrays allow reserve
no-ops and spare append, but never growth. Empty pop traps.
`mem.slice` and `mem.concat` already validate and create independent
growable exact-length buffers. The expanded v5 managed profile now
lowers them through its typed construction services.
See [C4J-D7C-1](ternary-vm-v5-managed-string-array-growth-compiler.md)
for the ownership/target boundary; no source growth-policy change.

### Managed string-array deep copy (D7D-B2)

`%b: buf<string> = mem.deepcopy %a` requires a `buf<string>` operand.
It creates a fresh parent with the same length, capacity and fixed or
growable policy. Only live cells contribute edges. Each distinct nonempty
child identity maps to one fresh child and empty stays canonical.
`mem.copy` retains the same children. Both operations read their source
without consuming it and count as one instruction each.

The interpreter charges the parent against the usual allocation and cell
limits. It tracks immutable strings by host reference while copying.
Host string identities are private and have no source-level comparison.
The expanded VM uses its existing protected heap limits and transactional
deep-copy service. See [target support](targets.md#string-array-copies).

### Experimental typed-array snapshots and identity profile (D7E-4B2/D7E-4E4E)

`mem.snapshot` accepts matching buffers of registered primitive scalar types
and strings, and in CX6E1 both complex formats. The result is independent, with the same length, capacity and
fixed/growable policy. The operation borrows the source and consumes one TIR
step. It is an eager shallow copy in the interpreter and NativeAOT; the
identity-enabled expanded VM initially shares backing through a separate
identity and detaches on successful shared writes. Strings retain their
existing child-edge ownership rules. The source-level identity profile is
opt-in; default array assignments and managed-string behavior are unchanged.
See the [compiler contract](ternary-vm-v5-string-array-identity-compiler.md).

### Experimental typed-array bulk mutation

C4J-D7C-2B-2C1 adds `mem.push.many %destination,%incoming,policy`
(an effect borrowing matching supported buffers) and
`%suffix: buf<T> = mem.pop.many %source,%count` (a fresh suffix buffer).
Registered primitive scalar buffers, strings, and (CX6E1) the two complex buffer types are supported; see the [bulk TIR
contract](ternary-vm-v5-managed-string-array-bulk-tir.md) for checked
policies, host budgets, target flags and ownership. Neither changes default
source lowering.

## ARRAY-CAP1 fixed length

`mem.alloc.length %initialized, %length` returns a typed buffer.
Both operands are integers. Validate 0 ≤ initialized ≤ length before
allocation. Allocate length cells, all initially live and defaulted.
The frontend then stores the explicit prefix in source order. The
capacity and length are both fixed. Copies carry both constraints.
A nonempty push or nonzero pop traps with IndexOutOfBounds. A reserve
above length also traps. Existing mem.alloc.fixed continues to allow
length changes within capacity. See [ARRAY-CAP1](array-cap1.md).
