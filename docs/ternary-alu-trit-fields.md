# Phase 3E.6A — Digit-level field routing

`Triad.TernaryAlu.TritFieldAlu` operates on immutable `TritNumber` values,
with widths 1–256. Positions start at zero at the least significant trit.
The implementation uses existing internal digit spans and the digit constructor;
it does not parse strings or convert whole words to host integers. Host arrays,
index arithmetic, allocation and constructor validation remain software work.

| Operation | Contract |
| --- | --- |
| Extract(word,start,width) | Same width as word; selected digits at positions 0..width-1, other digits zero |
| Insert(word,value,start,width) | Same width as word; replace field with low digits of value, zero-fill short inputs, reject nonzero excess digits |
| Pack(low,high) | Concatenate exact widths; combined width <= 256 |
| Unpack(word,lowWidth) | Two nonempty exact-width fields, low then high |

Extract/insert ranges must be nonempty and in bounds. Negative trits are
copied unchanged; zero extension preserves a balanced field's signed numeric
value. No unsigned residue mapping is implied. Invalid ranges throw
ArgumentOutOfRangeException; non-fitting insertion throws ArgumentException.
Inputs are immutable. Pack/unpack are inverses; inserting an extracted field
back into its original position is identity. All 27-trit patterns are permitted,
including patterns that are invalid as heap handles: provenance and centered
residue interpretation belong to the codec, not the ALU.

For fixed start and width, a hardware design could route digits by wiring;
variable ranges would require selection/multiplexing and range checks. A checked
insert additionally requires a nonzero reduction over discarded digits. Pack
and unpack with fixed widths can be modeled as wiring or composed from field
routing primitives. This is an executable semantic model, not RTL or measured
hardware timing. No instruction encoding, VM execution, compiler lowering,
heap codec or benchmark changes are made in this phase. Phase 3E.6B must decide
fixed register width, operand encoding, traps, and whether pack/unpack deserve
separate instructions. Phase 3E.6C can integrate the codec and compare against
its arithmetic implementation without weakening generation validation.

Tests cover exhaustive words and replacement fields through width five, every
supported width and split, the 8/19 compact layout, and invalid inputs. The
string oracle is confined to tests and independent of the routing implementation.
