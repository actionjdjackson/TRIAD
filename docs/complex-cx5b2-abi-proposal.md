# CX5B2 · Approved guest contract

The author approved explicit image version 6, aligned register pairs,
and pair result metadata on December 27, 2026. The raw execution contract
is implemented in [CX5B2](complex-cx5b2-vm.md). Compiler lowering and
source-to-VM verification are implemented in [CX5B3](complex-cx5b3-compiler.md). The original design rationale follows.

## 1. Instruction space and capability

The current primary opcode table occupies IDs 1–26; ID 0 is invalid.
The FLOAT primary (26) already has function IDs 1–11 and an explicit
format field (v4 and expanded v5). Function IDs 14–21 are unassigned;
13 is the all-zero function field and remains reserved. There is no need
for a new SYS 13 selector or to consume primary ID 0.

Reuse the existing 27-trit FLOAT layout:

```text
opcode(3) | function(3) | rd(2) | ra(2) | rb(2) | mode(2) | format(1) | reserved(12)
```

Approved function assignments:

| ID | Mnemonic | Destination | Source A | Source B | Mode |
|---:|---|---|---|---|---|
| 14 | CADD | pair | pair | pair | tie 0/1 |
| 15 | CSUB | pair | pair | pair | tie 0/1 |
| 16 | CMUL | pair | pair | pair | tie 0/1 |
| 17 | CDIV | pair | pair | pair | tie 0/1 |
| 18 | CNEG | pair | pair | unused | 0 |
| 19 | CCONJ | pair | pair | unused | 0 |
| 20 | CABS2 | scalar F27 | pair | unused | tie 0/1 |
| 21 | CCMP | scalar bool | pair | pair | 0 equal / 1 unequal |

Keep current format IDs 0 = tf<21,6> and 1 = tf<18,9>; mode and register
selectors retain their current encoding. Inactive fields and reserved trits
must remain literal zero. A constructor/projection on validated values
needs ordinary word moves/copies rather than a new arithmetic function.

**Approved capability:** explicit image version 6 for the expanded
memory engine with the same memory geometry as v5, enabling complex FLOAT
functions and pair result metadata. Do not enable them in normal v5 or
legacy v1–v4. This avoids silently changing the behavior of formerly
invalid instructions, including dynamically fetched code. Existing
programs continue to produce byte-identical images by default. Older
loaders already reject unsupported image headers.

Alternative: keep the v5 header and require an explicit serialized feature
declaration. This also needs reviewed assembler, loader, runtime, result
and decoder checks (not just a compiler flag). The current v5 loader has
no feature declaration; it calls the v4 decoder in the expanded engine.
An unmarked runtime opt-in alone does not let an image declare the required
instruction capability. This alternative was not selected.

## 2. Register pairs and results

Use **aligned, consecutive pairs**, with the real word first:
r0:r1, r2:r3, r4:r5, r6:r7. A pair operand field names its even base
using the existing register encoding. Reject r1/r3/r5/r7/r8 as pair
bases. r8 remains the compiler's integer TIR-budget counter; all pair
operands exclude it. Scalar destination fields retain the ordinary register
rules (the compiler does not allocate r8 as a result).

This permits a binary operation to consume two pairs and write a third,
or overwrite a source pair. The restricted pair bases simplify
validation and avoid partial pair-to-pair overlaps. A scalar result
may overlap either source component after input capture. A less
constrained alternative is any contiguous pair, allowing more placements
but requiring partial-overlap rules and protection of the budget register
in the compiler.

Decoded instruction fields and profile/mode validity are checked first.
Capture and strictly decode left real, left imaginary, right real, right
imaginary in that order (only active operands). Any invalid component,
including noncanonical raw zero, traps InvalidFloatEncoding with no
destination writes. Bad pairs, mode, format or reserved bits trap
InvalidEncoding; unassigned/gated functions trap InvalidOpcode.
Encode both result words and prepare the metric update before publishing
either result. Successful operations modify only their destination word(s)
and advance PC once; failed operations preserve all registers, SP,
memory and faulting PC. Valid floating exceptions produce the approved
NaN/infinity encodings, not integer divide-by-zero/overflow traps.
Every attempt consumes one machine step. No heap allocation.

A pair return leaves real in r0 and imaginary in r1 on HALT. Use
explicit image metadata `result complex` or `result complexp` only when
the complex capability is enabled. Raw and existing scalar results still
use r0; the CLI must never infer a pair from bits or read r1 as part of a
scalar result. Both return words must pass the declared format's strict
decoder before display.

## 3. Compiler and metrics boundary

Begin with expanded scalar source/TIR lowered to the new explicit
capability, not legacy targets. Preserve the TIR budget in r8. Complex
homes occupy two contiguous ordinary spill words (real then imaginary);
staging size is measured in words, not parameter count. At branches,
capture every source word for all parameters before publishing any
destination home, including pair cycles and mixed scalar/pair edges.
Test both formats, unary/binary operations, selection, loops, returns,
and actual emitted image/VM results. Unsupported profiles reject rather
than silently substitute. Initial pair compiler homes can use unique
word offsets; do not enable new slot-reuse optimization until verified.

Individual LDSP/STSP accesses retain the existing instruction-level
transaction rules. A compiler sequence of two writes can fault after the
first write has succeeded; at a trapped machine snapshot earlier completed
instructions remain visible. No claim of pair-atomic memory writes or
resumable source-level multiword stores under frame exhaustion is made.
A transactional pair memory operation would need a separate design
decision. CX6 still owns protected arrays and multiword transactions.

Accumulate complex ALU digit metrics separately from scalar FLOAT metrics:
sum algorithm counts, max the individual-vector high-water fields.
Do not double-count a complex operation in scalar totals. Count all
actual guest instructions and word transfers at their existing definitions;
a pair move is two word moves. Do not count the standalone digit vectors
as guest heap space or physical cycles.

Complex print/text conversions, typed external complex entry arguments,
protected complex arrays and native direct targets remain gated. Do not
assign a selector merely for convenience. Complex printing may be revisited
with expanded console/monitor design. The CX5B3 acceptance programs can
return pairs, equality results or scalar projections without new I/O.

## Acceptance before implementation is complete

- Raw codec/assembler round trips for every function/format/mode, invalid
  bases/unused bits, invalid secondary ID, and pre-capability rejection.
- Register overlap, strict component validation order, no partial
  publication, trap PC/register/memory preservation and budget resumption.
- Differential results against all independent oracle rows; compiler
  differential loops, mixed scalar/pair parallel copies, wide offsets,
  near frame exhaustion, and result metadata validation.
- Unchanged legacy images, default semantics, protected layouts, tags and
  selectors. Re-run the full Release suite and report skipped simulators.

The raw encoding assignments are approved and implemented in CX5B2.
The compiler-specific acceptance items are handled in [CX5B3](complex-cx5b3-compiler.md).
