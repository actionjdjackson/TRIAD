# Minimal typed memory

TIR supports fixed-length, zero-initialized buffers. This document specifies the reference sequential memory model, not a physical address space. The interpreter and Apple Silicon backends implement this model; the separate TernaryVM uses a bounded word-addressed representation and managed lifetime extensions (see below).

## Types and instructions

A `buf<T>` handle refers to one mutable allocation whose length and element type cannot change. `T` must be `bool`, numerical `trit`, `ti<N>` (1–256 trits), `tf<P,E>` (P=2..256, E=2..9), `char`, or `string`. Nested buffers and buffer-valued cells are rejected.

```text
func @memory_demo() -> ti<12> {
entry:
    %capacity: ti<12> = const 4
    %index: ti<12> = const 1
    %value: ti<12> = const 42
    %items: buf<ti<12>> = mem.alloc %capacity
    %length: ti<12> = mem.len %items
    mem.store %items, %index, %value
    %answer: ti<12> = mem.load %items, %index
    ret %answer
}
```

| Instruction | Static contract | Runtime behavior |
| --- | --- | --- |
| `%b: buf<T> = mem.alloc %count` | Count is any `ti<N>`; result is a valid buffer type. | Allocates a fresh buffer, every element zero; checks count and budgets. |
| `%n: ti<N> = mem.len %b` | Input is a buffer; result is `ti<N>`. | Returns the fixed length, with checked result bounds. |
| `%x: T = mem.load %b, %index` | Index is any `ti<N>`; result exactly matches element type. | Bounds-checks and reads the current element. |
| `mem.store %b, %index, %x` | Index is any `ti<N>`; value exactly matches element type. No destination. | Bounds-checks and replaces the element. |

There is no implicit conversion between scalar types or different buffer element types. In particular `buf<trit>` and `buf<ti<1>>` differ. Numeric constants cannot fabricate handles. Arithmetic, comparisons, and `tconvert.checked` cannot consume handles. Programs still return only scalar values.

## SSA, aliasing, and effects

A handle is an SSA value with one definition site; the allocation's contents are mutable. Block parameters and `tselect3` may carry buffer handles of exactly matching types. Passing or selecting a handle does not copy its contents. Multiple aliases observe the same stores.

Every dynamic execution of `mem.alloc` creates a separate allocation. This includes revisiting the same allocation instruction in a loop. A store does not define a new SSA name. All its operands are checked for existence, type, use order, and dominance just like operands of value-producing instructions.

Instructions execute in program order. A load after a store through an alias sees the updated element. Each allocation, length query, load, and store counts as one execution-budget unit. Allocation initialization can take work proportional to its size, so this budget is not a wall-clock bound. Untaken paths do not allocate or perform loads/stores, but all paths must validate.

Future optimizers must account for aliasing, memory effects, and traps. They cannot freely reorder stores and potentially aliasing loads. Even an unused allocation affects budgets and can trap; eliminating it can change the reference behavior. The original reference model has no effect-token IR. The VM backend now uses ownership/liveness analysis and lowering optimizations; these do not authorize arbitrary reordering of reference TIR effects.

## Bounds, budgets, and lifetime

`TirInterpreter.Run` has optional `maxCells` (default **1,000,000**) and `maxAllocations` (default **10,000**) arguments in addition to `maxInstructions`. Both memory limits may be zero but cannot be negative.

The CLI exposes them as:

```sh
dotnet run --project src/TIR.Interpreter -c Release -- examples/memory.tir \
  --max-cells 1000 --max-allocations 10
```

The cell limit counts all allocated elements across all buffers during one run. Empty buffers consume no cells but consume one allocation. No allocation is freed or refunded until the run ends, even if its handle is no longer reachable. Every run starts with fresh memory and budgets; reusing a validated program shares no heap state.

Counts and indices are checked as `BigInteger` before narrowing to host indices. Zero-length allocations are allowed; every index into one is invalid. An index is valid exactly when `0 <= index < length`.

`MemoryTrapException.Code` distinguishes:

- `InvalidAllocationSize`: negative count or a count beyond the host's `Array.MaxLength`.
- `MemoryLimitExceeded`: total cell or allocation budget would be exceeded.
- `IndexOutOfBounds`: negative index or index at/above length.

Allocation checks negative counts first, then budgets, then the host array-length cap. `mem.len` uses `OverflowException` when its result type cannot hold the length. Memory traps produce CLI exit code 1; static validation and syntax errors produce exit code 2. `--check` validates without allocating memory.

Budgets are logical cells/allocations, not bytes. The interpreter and NativeAOT backend store typed `TirValue` cells containing `BigInteger` integers or immutable `TernaryFloat` values; host memory exhaustion is still possible if callers configure unrealistic limits, and is not converted into a deterministic TIR trap. No free, resize, raw pointers, address arithmetic, null buffer handles, cross-run handles, concurrency, or nested buffers are supported.

## C# API notes

```csharp
var type = TirType.Buffer(TirType.Ti(12));
var allocation = new AllocOp("%items", type, "%capacity");
var length = new LengthOp("%length", TirType.Ti(12), "%items");
var store = new StoreOp("%items", "%index", "%value");
var load = new LoadOp("%answer", TirType.Ti(12), "%items", "%index");
```

`TirType` now has an optional `ElementType`; existing two-argument construction remains valid. For compatibility, `IsScalar` denotes integer/trit/bool values; `IsFloat` denotes floats. `IsText` denotes char/string. `IsValue` combines all valid non-buffer element types. `TirValue` represents non-buffer values (including floats, text and void results); runtime handles are private to the interpreter. `TirInstruction.Dest` is nullable: both `StoreOp` and `PrintOp` have no destination. Consumers must account for effect-only instructions. The validator rejects stores with a manually supplied destination.

## Examples and tree workload

```sh
dotnet run --project src/TIR.Interpreter -c Release -- examples/memory.tir
dotnet run --project src/TIR.Interpreter -c Release -- examples/tree-lookup.tir
```

Expected outputs are `42 : ti<12>` and `22 : ti<12>`.

The tree example builds fixed buffers for characters, left/middle/right links, presence flags, and values. It contains `cat -> 11`, `car -> 22`, and `dog -> 33`; the default query is `car`. Queries are stored as UTF-16 code-unit integers. Lookup is iterative: left/right keep the current query position, while equal/middle advances it. Tests cover all three stored keys and two missing keys.

Node index **0** is the tree's empty-link sentinel; actual nodes start at 1. Zero initialization therefore supplies empty child links automatically. The memory model itself still considers index 0 a normal in-bounds cell. The sample returns -1 for missing keys, a sample-specific convention rather than a general optional-value type. This is prebuilt lookup with three-character queries, not a complete reusable tree library; that file remains a fixed fixture. The newer `tree-insert.tir` and `WorkloadPrograms.Tree` add fixed-pool insertion and variable-length queries; prefix enumeration remains future work. See [ALGORITHMS.md](ALGORITHMS.md).

Memory tests additionally cover every scalar width, zero initialization, exact stored bounds, store order, length conversion, aliasing through parameters and selections, fresh loop allocations, cumulative budgets, empty-buffer loops, repeated runs, huge indices/counts, malformed types/instructions, and SSA/dominance failures.


## Float buffers

`buf<tf<P,E>>` uses the same four memory instructions, aliasing rules, bounds,
allocation budgets, and SSA validation as integer buffers. Every cell initially
contains canonical zero in exactly its declared float format. A store replaces
one cell without changing any other cell or re-rounding the value; a load preserves
its encoding. Finite values, subnormals, NaN, and both infinities are permitted.
Both precision and exponent width must match: `tf<18,9>` cannot be stored in
`buf<tf<18,8>>` or `buf<tf<12,9>>` without an explicit `fconvert` first.

```text
%items: buf<tf<18,9>> = mem.alloc %count
mem.store %items, %index, %third
%value: tf<18,9> = mem.load %items, %index
```

Run the complete three-thirds example from the repository root:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/float-buffer-thirds.tir --tir
dotnet run --project src/TRIAD.Cli -c Release -- build examples/float-buffer-thirds.tir --tir --target MacOS_ARM64 -o ./float-buffer-thirds
./float-buffer-thirds
```

Both executions return `1 : tf<18,9>`. Any float-buffer allocation selects the
NativeAOT backend, even when the program only queries its length and returns an
integer. The C/LLVM backend and REBEL6/RV32I still reject float buffers. This is
TIR support also backs [source arrays](docs/arrays.md), whose assignments copy values.
Logical cell budgets count a float cell as one cell regardless of its format;
they are not byte or BigInteger-work limits. Sharing immutable initial zero values
does not alias the mutable cells of separate buffers.


## Complex buffers (CX6E1)

`buf<complex>` and `buf<complexp>` contain immutable, exactly typed numerical
pairs. New cells contain two canonical finite zeros in their declared component
format. Copy, store, load and pop preserve both components without rounding.
The interpreter and exported NativeAOT runtime count each pair as one logical
cell, not two guest words; allocation, replacement staging and instruction
budgets otherwise retain the established rules. Adaptive and geometric growth
candidates use the protected two-word capacity limit. See the
[CX6E1 contract](docs/complex-cx6e1-source-tir.md) for source semantics and
target boundaries. [CX6E2](docs/complex-cx6e2-compiler.md) adds expanded-v6 protected guest lowering
with two-word backing elements and one-word identity handles. [CX6F](docs/complex-cx6f-acceptance.md) checks host budgets, guest reclamation, and compiled logical-exhaustion transactions.

## Copy, concatenate, slice, and print

Source arrays use these additional validated TIR operations:

```text
%copy: buf<ti<12>> = mem.copy %source
%combined: buf<ti<12>> = mem.concat %left, %right
%suffix: buf<ti<12>> = mem.slice %source, %start, %count
print %combined
```

Each buffer operation returns a fresh allocation; its result element type must
exactly match every input buffer. `mem.slice` accepts integer start/count operands
and requires `0 <= start <= length` and `0 <= count <= length - start` before
allocation. Negative/invalid ranges raise `IndexOutOfBounds`. Zero-length slices
are valid, including at the end. BigInteger bounds are checked before host-index
narrowing. Copy/concat/slice charge their new cells and allocation to cumulative
budgets. Internal cell copies preserve exact values and do not round floats.

`print %value` is a no-result effect accepting any scalar or buffer. It writes
one newline-terminated value without a type suffix. Buffers use bracketed,
comma-separated elements. Validation checks names, dominance, and the absence of
a destination before any output occurs. Each of these operations counts as one
TIR step; internal copying/printing is not separately budgeted. Output already
written before a later runtime trap is retained.

`TirInterpreter.Run(..., output: writer)` directs output to a supplied `TextWriter`;
when omitted, output goes to `Console.Out`. NativeAOT uses standard output. Programs
with these operations select NativeAOT on Apple Silicon; other native emission
paths reject them. See [source array semantics](docs/arrays.md) for value copying,
resizing, mutability, and snapshot iteration.


Text buffers initialize to U+0000 (`char`) or the empty string (`string`). Text
payloads are immutable and may be shared safely when cells are copied. Replacing
a cell does not mutate any shared text payload. Buffer budgets count cells, not
text bytes. See [text values](docs/text.md).

## TernaryVM memory and ownership extension

The [VM contract](docs/ternary-vm-contract.md) specifies 4,096 guest words of 27 trits, code/stack boundaries and a separate managed heap. Unlike cumulative interpreter allocation budgets, VM managed allocations can be reclaimed and reused through its ownership protocol. This is target lowering, not a new TIR `free` instruction or a promise that all interpreter budget failures match finite VM heap exhaustion.

See [ownership analysis](docs/tir-ownership-analysis.md), [managed heap](docs/ternary-vm-managed-heap.md), [compact references](docs/ternary-vm-compact-references.md) and [compact buffers](docs/ternary-vm-compact-buffer.md) for supported scalar tags, checked allocation identity and independent copies. The compact monitor does not support reference-containing buffer payloads. The [packed allocator](docs/ternary-packed-allocator-vm.md) is selectable without changing guest layout or ABI; protected metadata is separate from guest RAM. The [research baseline](docs/research-results.md) reports logical guest/metadata traffic separately from host allocations. Consult the [target matrix](docs/targets.md) before assuming a reference memory operation is available on a backend.
