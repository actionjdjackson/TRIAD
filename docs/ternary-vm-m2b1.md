# M2B1 · Local protected buffers

The [M2A](ternary-vm-m2a.md) compiler now accepts one ordinary mem.alloc
and up to one mem.copy in a single parameterless returning block.
The scalar path remains available for loops. No new M1 selector, image
format, language syntax or guest privilege is introduced.

## Example

```triad
var a: [ti<12>] = [10, 20];
a[1] = 32;
return a[0] + a[1];
```

The source binding creates an independent copy in TIR. The compiler
preserves it even if the original will never be read again. The sample
halts with 42 in 184 guest instructions. The emitted image has 196 words.
The distinction matters because the copy loop executes more than once
and error paths are skipped on success.

## Contract

- The supported elements are bool, trit, ti<1> through ti<27> and the two
  existing single-word float formats. Accesses use validated TIR types.
  The processor sees only the existing reference-free type 27 word object.
- A buffer's numeric stack home stores its immutable length. A direct
  .count result fits one word even when TIR uses ti<40>. General 40-trit
  arithmetic remains outside this target.
- Object creation uses SYS 13/4378. MoveOwner (4381) transfers the first
  owner to r7 and the optional copy to r6. No tagged word is spilled.
  Ordinary MOV borrows a token for ObjectLoad (4382) or ObjectStore (4383).
  No direct payload loads or stores are emitted.
- The first object begins at word 4,374, the first page boundary beyond
  the shared emitter's 4,096-word limit. The second starts just after the
  first object's words. Adjacent objects may share a page. No padding
  frames are reserved. The M1 arena enforces mapping conflicts and quotas.
- Empty buffers need no owner. Negative lengths trap InvalidAllocationSize.
  Out-of-range accesses trap IndexOutOfBounds before a service call.
  The allocation or copy may fail with MemoryLimitExceeded.
- A successful return releases the copy and then the original via 4380
  before loading the scalar result. A trap preserves the faulting state.
  Exiting the context reclaims surviving owners. The copy counts as one
  TIR instruction. The VM step budget separately covers the copying loop.
- Programs requiring a second allocation, additional copies, buffer
  selection, branch-carried ownership, growth, capacity declarations,
  strings, complex values or reference elements are outside this subset.

## Reproduce

Run from the repository root with .NET 10 and Python 3.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~M2' &&
python3 -B verification/m2a/check_guest.py &&
python3 -B verification/m2b1/check_guest.py &&
dotnet test TRIAD.slnx -c Release
```

The tests compare scalar results with the interpreter, inspect peak live
handles during instruction execution, check cleanup before successful
exit and after faults, and exercise both metadata implementations.
The CLI probe independently checks the encoded selectors and rejects
raw memory instructions. The small-memory run deliberately traps.
