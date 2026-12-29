# CX5B · Digit-level complex arithmetic and VM integration (proposal)

[CX5B1](complex-cx5b1-alu.md) now implements the standalone digit-level arithmetic.
[CX5B2](complex-cx5b2-vm.md) implements the approved raw version-6 guest contract.
[CX5B3](complex-cx5b3-compiler.md) implements explicit expanded-v6 scalar compiler lowering.
CX5A concerns NativeAOT host execution only. CX5B should preserve the
[CX1](complex-numbers-cx1.md) once-rounded mathematical contract, even at
overflow, cancellation, subnormal and exact midpoint boundaries.

## Recommended order

| Gate | Work | Acceptance |
|---|---|---|
| CX5B1 | Standalone digit-level complex arithmetic, using existing balanced-trit primitives and exact intermediate products/sums | Both F27 formats and tie modes; independent CX2 oracle; exceptional values; operation-level digit metrics |
| CX5B2 | Approved aligned pair ABI, raw decoder/assembler/runtime and result metadata | Explicit author approval, oracle replay and raw encoding/fault checks |
| CX5B3 | Expanded-v6 compiler lowering and VM execution using the verified digit implementation | Source/TIR/VM differential, raw malformed encodings, overlapping operands, cyclic pair copies, memory pressure and TIR/VM budgets; unchanged legacy images |
| CX6 | Protected multiword arrays | Separate layout and transaction approval; no use of reserved tags until then |

CX5B1 may use host storage for the *digit vectors*, as the existing ALU does;
it must not use host BigInteger, floating point, the reference complex
implementation or arbitrary-precision rationals to perform the calculation.
That library and the independent Python oracle are test references only.

## Exact intermediates

Both F27 formats represent a finite component as a signed P-trit significand
and integer radix-3 exponent. Form the products with 2P-trit significands,
retain their unrounded exponents, align them and add/subtract before final
normalization. Divide the exact signed numerator by the exact positive sum of
squares using radix-3 quotient/remainder and final tie detection. Handle the
approved special-value cases before finite digit arithmetic.

The alignment span can be much greater than two words: for
`tf<18,9>`, the difference between the largest and smallest possible product
exponents is 39,362 trit positions (twice the finite exponent span). With two
18-trit significands and a carry, a direct dense aligned sum has a bounded
but substantial workspace. `tf<21,6>` has a much smaller exponent span.
Start with a bounded, exact digit implementation and measure occupied digit
positions, products, shifts, carries, comparisons and division steps.
A sparse or truncated implementation is a future optimization requiring an
equivalence proof, especially for cancellation and rounding near ties.

The existing scalar F27 multiply and divide round their results, so chaining
them to evaluate the complex formula is not generally equivalent. In
particular, (M,M)/(M,M) for the largest finite M must give (1,0).

## Guest representation options for CX5B2

| Option | Advantages | Costs |
|---|---|---|
| Register-pair arithmetic extension | Natural two-word operands; measurable register/spill traffic; no heap identity | Requires an encoding allocation and register-pair/aliasing rules; nine writable registers limit simultaneous live values |
| Stack-addressed arithmetic extension | Smaller register pressure | More guest transfers, validation and failure-atomic memory writes |
| Monitor arithmetic service | Straightforward fixed register call contract | Extra SYS surface; risks confusing a host reference implementation with digit-level execution |

Recommend **register pairs** with real followed by imaginary in two
canonical 27-trit words, plus ordinary contiguous two-word compiler spills.
Audit the existing decoder/reserved encodings first; no opcode number, SYS
selector or result format number is assigned here. Constructors and
projections may lower to word copies where appropriate; equality must remain
NaN-aware. Specify simultaneous operand capture and publication before
supporting overlapping pairs. A failed operation must preserve both result
words, other registers, faulting PC, SP and memory under the agreed trap
contract. A scalar word transfer must not be treated as a pair transfer.
Return metadata and both result registers must be versioned or capability
gated; the existing scalar return convention must be unchanged.

Compare one TIR step per complex instruction with actual VM attempted steps,
separately counted digit work and actual modeled word transfers. Scratch
storage used by the functional digit ALU is not a guest heap allocation;
any modeled hardware workspace and its high-water mark must be accounted for
explicitly. No performance, area, power or physical timing inference follows
from these functional counts.

Complex external entry parameters and protected heap element types remain
gated. Do not make an implicit target fallback or change legacy opcodes,
tags, selectors, compiler defaults or array-identity semantics.
