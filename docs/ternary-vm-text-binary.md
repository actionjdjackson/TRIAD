# UTF-9T comparison and concatenation (experimental)

SYS 11 and SYS 12 extend the version-2 monitor. The high trit is +1 and the
low two-trit value is +2 or +3 respectively. Services 1–10 are unchanged.
SYS 13 remains unassigned. Both operands use the existing UTF-9T descriptor.

* SYS 11: r0 left, r2 right, r3 exclusive heap end. Returns ordinal Unicode
  scalar comparison (-1/0/+1) in r0 and zero status in r1. Prefix ordering,
  supplementary scalars, embedded NUL and lack of normalization match TIR.
* SYS 12: same inputs. Returns fresh immutable descriptor pointer in r0,
  new exclusive heap end in r3 and zero status in r1. The compiler copies r3
  to its heap cursor r7. No other registers are modified by the service.
  Even empty results allocate a descriptor. Original operands are preserved.

Both descriptors and payloads are checked; invalid spans trap MemoryBounds,
malformed UTF-9T or unknown tags trap InvalidEncoding. For concatenation,
insufficient RAM traps MemoryBounds before any destination writes. The raw
monitor checks spans, not allocation provenance. Memory is monotonic: dynamic
concatenation consumes RAM, with no reclamation yet. Char comparison lowers
straight to numeric CMP because char words hold Unicode scalar values.

Comparison scans scalar values directly from trits, without UTF-16 conversion.
Concatenation copies each occupied nine-trit lane into its new position and
zeroes unused lanes; the host char array used to build TritNumber contains
trit symbols, not decoded Unicode text. Host counters and scalar arithmetic
remain. Both operands are fully validated, and concat currently repeats
validation in its public helper. This is a correctness baseline, not a speed
claim. Monitor calls each count as one VM step regardless of length. Future
work: aligned word copy, validated views, allocation reclamation, instrumented
trit reads and parallel hardware lane shifters. TextFormatOp, slicing,
text arrays and text returns remain outside this milestone.
