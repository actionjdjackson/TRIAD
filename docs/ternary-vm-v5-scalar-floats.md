# M1D-F3C-E3D-C4H-A — Expanded v5 scalar floating point

This is the first typed-array prerequisite after C4G-E. It reuses the existing
v4 floating-point instruction encoding, canonical 27-trit word codec and
digit-level arithmetic. No new float format, selector, header tag, image
version, language semantics, or allocator operation is introduced.

## Scope and prediction before implementation

The parameterless, explicitly selected expanded-v5 target should execute
`tf<18,9>` (the existing default source `float`) and `tf<21,6>` scalars
with exactly the same encoded results and traps as the v4 VM and the typed
TIR interpreter. Both formats are admitted because the existing FCVT
instruction converts between them. The architecture is not being extended
to `tf<15,12>` or arbitrary formats here.

Reuse the same floating-instruction implementation in both VM engines so
rounding, malformed-word validation, operand aliasing, and error precedence
cannot diverge between separate copies. Float instructions need no heap
allocation or page attachment. Compiled float values and block arguments
occupy one ordinary stack spill word. The existing result-format metadata
in the v5 image envelope describes a float return; the host inspects r0
after HALT with that format's strict codec. No monitor or CLI dispatch is
added. Legacy versions retain the existing decoder and version gates.

Every executed FLOAT (including FCHK) costs one attempted VM step. Validate
the complete encoded instruction first, then the input words before
register publication; successful checks leave registers unchanged. Failed
decode, invalid float encoding, nonfinite integer conversion or finite
integer overflow must leave all registers, SP, memory and faulting PC
unchanged. The existing TIR budget and checked narrow integer conversion
rules remain in force. The cumulative float ALU work counters follow the
existing legacy definition and are exposed separately from heap growth
diagnostics in expanded v5. Neither instruction counts nor ALU work
count physical cycles.

Floating-point arithmetic division by zero follows floating-point
infinity/NaN rules, not the integer divide-by-zero trap. Canonical float
zero is the existing nonzero packed exponent/significand word, not an
uninitialized integer-zero register.

## Not in this checkpoint

Float buffers, capacity allocation, typed push/pop, reserve and adaptive
array relocation remain unsupported for floats in expanded v5. Integer
and bool/trit buffer support is unchanged. Text, FIELD, print, typed
entry, native execution, other target profiles, and multiword formats
remain outside this milestone. Later typed-array work must explicitly
address canonical zero initialization of live float cells (including
demand-zero pages), spare capacity, signed expanded-array tags, validation,
and atomic publication under physical-frame pressure.

## Acceptance

Run `dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmScalarFloat`,
then `dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~Float`,
then `dotnet test -c Release`. The differential fixtures compare results
with TRIAD.Float and the prior VM, including both formats and tie policies,
special values, subnormal/overflow cases, destination aliasing, conversions,
classifications, raw traps, budget resumption, compiler-generated spill
frames, and fail-closed unsupported types. Do not infer a performance
improvement or array support from these correctness tests.

## Subsequent extension

C4H-B extends the selected expanded-v5 target to protected float allocation,
indexed access and copy using an array-only zero sentinel. See
[protected float arrays](ternary-vm-v5-float-arrays.md); the scalar encoding
and original C4H-A acceptance remain unchanged.
