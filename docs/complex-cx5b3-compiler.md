# CX5B3 · Expanded-v6 complex scalar compiler

The expanded-image compiler now lowers validated source/TIR complex values
into the [CX5B2 version-6 guest contract](complex-cx5b2-vm.md). This is
opt-in; compile with `--expanded-v6` or pass `expandedV6: true` to
`TernaryVmBackend.Compile`. Default and expanded-v5 compilation retain
their existing single-word representations and reject complex TIR.

## Run a complex program

```triad
func main() -> complex {
    let z: complex = 3 + 4i
    let w: complex = 1 - 2i
    return z * w
}
```

From the repository root:

```sh
dotnet run --project tools/TernaryVm -c Release -- compile examples/triad/complex-vm.triad -o /tmp/complex-vm.tvm --expanded-v6
dotnet run --project tools/TernaryVm -c Release -- run /tmp/complex-vm.tvm
```

Expected HALT result: `11 - 2i`. Compiling a typed `.tir` file uses the
same backend. Pair result metadata is emitted automatically from the return
type; there is no need to edit the image.

## Spill and execution contract

- A scalar SSA home is one ordinary stack word; a complex SSA home is two
  contiguous words (real followed by imaginary). The initial implementation
  assigns unique homes; it does not reuse scalar or complex spill slots.
- All edge staging is measured in words. Every incoming word is captured
  before any destination home is replaced, including cyclic/duplicate
  pair arguments and edges mixing scalars and either complex format.
- Constructors and projections use ordinary word transfers; arithmetic,
  conjugate, negation, squared magnitude and equality/inequality use
  CADD/CSUB/CMUL/CDIV/CCONJ/CNEG/CABS2/CCMP. The compiler chooses the
  format from validated operand types; complexp uses format 0, complex
  uses format 1. Intermediate arithmetic is performed by the digit-level
  complex ALU, not evaluated in the source compiler or reference interpreter.
- A binary instruction reads r0:r1 and r2:r3, with the result in r0:r1
  (or scalar r0). Unary instructions read r0:r1. r8 remains the TIR
  budget; each executed TIR instruction and terminator uses one budget unit
  regardless of the number of emitted VM instructions. The guest VM limit
  still counts individual instructions and can resume between them.
- Pair return metadata declares `result complex` or `result complexp`.
  A scalar projection or comparison returns its normal scalar metadata.
  The CLI validates both words and displays the pair only if the image
  declares a pair result. The stack is released on normal return.
- Stack words, including both pair components and all staging, use the
  existing demand-zero stack geometry. Each LDSP/STSP retains its own
  instruction-level transaction semantics. A two-word store is **not**
  atomic as a pair: under frame exhaustion the first word may have been
  successfully stored before the second traps.

## Verification

The compiler tests check source expressions, loops and inlined functions
for both formats; mixed-width cyclic edges, distinct selection arms, mixed
complex formats, multi-page stage offsets and exact TIR limits; arbitrary
VM instruction-limit resumption; and exact physical frame exhaustion
during a compiler-generated pair store. All 172 independent CX2 rows,
covering both tie modes and both formats, are independently replayed as
typed programs that return the 1,892 expected packed result words. The
interpreter is checked as a second reference. Pair CLI metadata and scalar
result reporting are included.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~ExpandedVmComplex|FullyQualifiedName~ComplexTargetTests|FullyQualifiedName~ExpandedVmCompilerTests'
dotnet test TRIAD.slnx -c Release
```

## Deliberate scope

At CX5B3, the initial v6 compiler was parameterless and scalar-only: integer, bool,
trit, char, supported F27 formats and complex scalars. It does not combine
with v5 protected heap/array/string profiles, typed external arguments,
legacy slot reuse or guest complex print/text. Even ordinary array programs
continue to use their previous v5 compiler profile. The v6 raw VM retains
its approved v5 memory capabilities, but that does not imply compiler
support. No selectors, type tags, memory geometry, instruction layouts
or default source semantics are changed. [CX6E2](complex-cx6e2-compiler.md) now supports protected
multiword complex arrays under the explicit identity capability. NativeC11, RV32I and direct REBEL6
remain unsupported for complex scalars.

Complex metrics continue to be separate from scalar floating-point metrics.
VM instruction counts and spill-word footprints are modeled guest measures,
not physical cycles or native processor benchmark results.
