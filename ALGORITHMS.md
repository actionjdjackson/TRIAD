# Algorithms, range operations, and tritwise instructions

These additions build on the existing typed memory model. Partitioning, sorting, and tree insertion are **ordinary TIR programs**, not opaque interpreter commands. Their loops, branches, stores, and allocations remain subject to normal validation and runtime budgets.

## Runnable examples

From the TRIAD directory:

```sh
dotnet run --project src/TIR.Interpreter -c Release -- examples/partition.tir
dotnet run --project src/TIR.Interpreter -c Release -- examples/quicksort.tir
dotnet run --project src/TIR.Interpreter -c Release -- examples/tree-insert.tir
dotnet run --project src/TIR.Interpreter -c Release -- examples/range-order.tir
dotnet run --project src/TIR.Interpreter -c Release -- examples/tritwise.tir
```

The quicksort example sorts `[4,-2,4,0,9,1,-2]` and returns element 6, which is 9. The tree example inserts `cat=11`, `car=22`, `dog=33`, and `ca=44`, then updates `cat=55`; lookup of `cat` returns 55. Range/order returns 0; tritwise returns -1.

`WorkloadPrograms` in `TIR.Text` generates programs for other inputs:

```csharp
var text = WorkloadPrograms.Quicksort([4, -2, 4, 0, 9, 1, -2], resultIndex: 6);
var result = new TirInterpreter().Run(TirParser.ParseAndValidate(text));
```

`Partition(values, pivot, resultIndex)` and `Tree(entries, query, capacity)` expose the other generators. Initialization data is supplied by the host and emitted as constants/stores. The algorithms themselves execute inside TIR. The templates are embedded text resources in `src/TIR.Text/Workloads`.

Regenerate the three generated example files with:

```sh
dotnet run --project tools/ExportExamples -c Release -- examples
```

This overwrites `partition.tir`, `quicksort.tir`, and `tree-insert.tir` in the chosen output directory.

### Three-way partition

The partition loop maintains less/equal/unclassified/greater regions around a fixed pivot. A high-side swap does not advance the scanning position, because the swapped-in element still needs classification. Empty arrays are supported. The operation is not stable: elements within a region may change order.

Tests reconstruct the whole output by running a generated program for each result index. They check the region ordering and the complete multiset of elements, not just a checksum.

### Iterative ternary quicksort

Quicksort reuses the partition loop and stores pending low/high bounds in two index buffers. Only ranges with at least two elements are pushed. The buffers have capacity equal to the input length; pending nontrivial ranges are disjoint, so this is sufficient. The pivot comes from the midpoint of each range. The implementation does not need recursive function calls.

Array elements are `ti<32>`; indices are `ti<12>`. The generator permits up to 265,720 elements, but large inputs will require larger execution/memory budgets and may be impractical as constant-filled source files. Quicksort has no worst-case time guarantee beyond the execution limit.

Programs return one requested element because program returns remain scalar. For an empty array, the generator accepts result index 0 and returns 0 as a documented example convention. Out-of-range nonempty result indices are rejected by the generator. This is not a general buffer-return API.

### Tree insertion

The tree uses zero-initialized buffers for characters, child indices, terminal flags, and values. Node zero is reserved as a null-link sentinel. The root is a one-element buffer, allowing insertion to treat root and child-link updates uniformly.

The insertion loop follows left/right edges at the current key depth, or advances through the middle edge on equality. Missing nodes are created within the preallocated pool. Existing terminal keys are updated without consuming additional nodes. Prefix keys, Unicode UTF-16 code units (including surrogate pairs), and empty/missing queries are handled. Empty insertion keys are rejected, matching the reference library's key restriction.

The pool includes the sentinel. Default capacity is one plus the sum of input key lengths, a safe upper bound even without shared prefixes. Before assigning a node, the TIR code checks that the next free index is below capacity. Insufficient capacity returns **-2**; a missing query returns **-1**. To keep those statuses unambiguous, this example restricts stored values to nonnegative `ti<32>` values. This is an example-level convention, not a special memory-model rule. A pool-full result can occur after earlier insertions; insertion is not transactional. General heap budgets can still trap before the example's capacity check.

Prefix enumeration, deletion, rebalancing, resizing, and a reusable callable tree API remain outside this implementation.

## Numerical range and ordering instructions

| Instruction | Contract |
| --- | --- |
| `%r: trit = tcmp.range %value, %minimum, %maximum` | Three matching `ti<N>` operands. -1 below minimum, 0 inside inclusive bounds, +1 above maximum. |
| `%r: ti<N> = tabs %value` | Exact absolute value of matching `ti<N>`. The symmetric balanced-ternary range makes the minimum's absolute value representable. |
| `%r: ti<N> = tmin %left, %right` | Numerical minimum of matching `ti<N>` operands. |
| `%r: ti<N> = tmax %left, %right` | Numerical maximum of matching `ti<N>` operands. |

Reversed range bounds throw `InvalidRangeException` when the instruction executes. Static validation checks types and SSA; it does not reject constant reversed bounds. CLI runtime-trap handling returns exit code 1. No floating-point semantics are introduced. Each operation consumes one instruction step.

## Tritwise instruction semantics

These operations are numerical digit operations, not a new logical `tlogic` type. They accept either `trit` or `ti<N>`. Operands and result must match exactly; `trit` and `ti<1>` remain distinct. For integers, apply the single-digit table independently at each of N balanced-ternary positions, including leading zeros. **No carries pass between positions.**

```text
%r: ti<12> = trit.sum %left, %right
%n: trit = trit.neg %digit
```

| a | b | `trit.min` | `trit.max` | `trit.xor` | `trit.cons` | `trit.sum` | `trit.mul` |
|---:|---:|---:|---:|---:|---:|---:|---:|
| -1 | -1 | -1 | -1 | -1 | -1 | +1 | +1 |
| -1 | 0 | -1 | 0 | 0 | 0 | -1 | 0 |
| -1 | +1 | -1 | +1 | +1 | 0 | 0 | -1 |
| 0 | -1 | -1 | 0 | 0 | 0 | -1 | 0 |
| 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| 0 | +1 | 0 | +1 | 0 | 0 | +1 | 0 |
| +1 | -1 | -1 | +1 | +1 | 0 | 0 | -1 |
| +1 | 0 | 0 | +1 | 0 | 0 | +1 | 0 |
| +1 | +1 | +1 | +1 | -1 | +1 | -1 | +1 |

`trit.neg` maps -1 → +1, 0 → 0, +1 → -1. On whole integers this equals arithmetic negation. All these digit operations produce representable results without overflow. Each consumes one instruction-budget unit, although its reference implementation takes work proportional to the width.

Names intentionally distinguish numerical and digitwise operations:

- `tmin(2,1)` is **1**, but `trit.min(2,1)` on `ti<2>` is **-1**: `2=(+,-)` and `1=(0,+)`.
- `tadd.checked(1,1)` on `ti<2>` is **2**, but `trit.sum(1,1)` is **-1**.
- `trit.mul` is digitwise multiplication, not full integer multiplication.
- `trit.xor` follows this library's specific table: for one digit it equals `-a*b`. No universal three-valued XOR convention is assumed.

Shifts, digit extraction/insertion, rotations, and implication have since been added with explicit contracts in [DIGIT-OPERATIONS.md](DIGIT-OPERATIONS.md).

## Verification and external provenance

The historical algorithm milestone recorded **222 passing self-contained test cases**. New tests include partition region/multiset checks; whole-array quicksort comparisons with an independent sort; duplicate/prefix/Unicode tree cases and capacity exhaustion; inclusive and invalid ranges; abs/min/max at every width; all single-trit truth tables; and independently generated digit vectors across all 256 widths.

The corresponding optional `stdTernary` run recorded **13 passing cases**, including the previous eight arithmetic cases plus:

1. Quicksort compared with both `stdTernary.TernaryAlgorithms.TernaryQuicksort` and an independent sort.
2. Insert/update/lookup compared with `stdTernary.TernarySearchTree`.
3. Every single-trit binary table compared with `Trit.MIN/MAX/XOR/CONS/SUM/MULT`.
4. Packed 32-trit AND/OR/XOR compared with digitwise min/max/xor.

The reference project now compiles unmodified library `.cs` files from the supplied checkout, excluding the executable/benchmark `Program.cs` and demonstration `ConverterExamples.cs`. This makes the algorithms available without adding BenchmarkDotNet. Source files are linked, not copied or edited. The exact files, hashes, and clean revision are in `tests/TIR.Differential.Tests/algorithm-baseline.json`.

These are bounded correctness comparisons, not a proof, a performance benchmark, or a native-code backend. Reports are generated under each test project's `TestResults` folder. See [CORRECTNESS.md](CORRECTNESS.md) for test commands.

## Relationship to digit-level execution research

The operations above define TIR-level numerical and digitwise semantics. The standalone [balanced-ternary ALU](docs/ternary-alu-contract.md) models arithmetic directly on digit vectors; the hybrid runner delegates only its documented operation subset. The [field ALU](docs/ternary-alu-trit-fields.md) and [version-3 VM routing instructions](docs/ternary-vm-trit-fields.md) are separate multi-trit field operations, not new names for these TIR instructions. Backend availability is documented in [targets](docs/targets.md). The historical test counts are not current solution totals; rerun the suites in [CORRECTNESS](CORRECTNESS.md) for current evidence.
