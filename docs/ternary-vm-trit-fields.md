# Phase 3E.6B — Trit-field instruction extension

Version 3 inherits every version-2 feature and adds one opcode family (ID 13,
previously reserved). The assembler selects version 3 automatically only when
TEXTRACT or TINSERT occurs; explicit 1 or 2 rejects those mnemonics. Existing
compiler output remains at versions 1/2. A v1/v2 machine still rejects opcode 13,
including in code written at runtime. The new loader accepts all three profiles.

## Instruction layout

27 trits, offsets from the most-significant printed end (consistent with existing
instruction codec). This is separate from operand field positions, which count
from the least-significant trit of the register value.

| Offset | Width | Encoding |
|---|---:|---|
| 0 | 3 | opcode 13 (000) |
| 3 | 1 | -1 extract, +1 insert, 0 reserved |
| 4 | 2 | destination register minus 4 |
| 6 | 2 | source register minus 4 |
| 8 | 3 | start minus 13 (0..26) |
| 11 | 3 | width minus 14 (1..27) |
| 14 | 13 | all zero |

TEXTRACT rd, rs, start, width: copy selected trits of rs to the low end of rd,
zero all remaining rd trits. TINSERT rd, rs, start, width: replace the selected
field of the old rd with low trits of rs, requiring all higher rs trits to be
zero. This is a read-modify-write destination, including when rd == rs. Both
instructions read old operands, write only rd, and advance PC by one on success.
No memory or other registers change. Each instruction counts as one attempted
VM step; arithmetic ALU metrics are unchanged by these routing operations.

Require start + width <= 27. Unknown function traps InvalidOpcode; nonzero
reserved fields or impossible ranges trap InvalidEncoding. Checked insertion
overflow traps ArithmeticOverflow without changing registers, memory or PC.
Encoding API rejects unused operands. The existing assembler has no general
disassembler; FormatField provides a canonical rendering of this extension.

Packing/unpacking are compositions, not new mnemonics in this increment:

    LI r0, 0
    TINSERT r0, r1, 0, 8
    TINSERT r0, r2, 8, 19
    TEXTRACT r3, r0, 0, 8
    TEXTRACT r4, r0, 8, 19

These produce centered signed field values, not unsigned decoded heap handles.
No reference codec or compiler integration changes yet. Compare hardware costs
of fixed wiring vs variable immediate routing separately from guest step counts.
