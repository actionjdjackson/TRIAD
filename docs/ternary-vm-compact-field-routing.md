# Phase 3E.6C — Shared compact-reference field routing

CompactHeapReference.PackFields constructs independent centered 8- and
19-trit fields and calls TritFieldAlu.Pack. UnpackFields calls the shared
TritFieldAlu.Unpack and converts each field to an unsigned host scalar.
PackArithmetic and UnpackArithmetic remain independent whole-word oracles.
The existing monitor already calls PackFields/UnpackFields, so heap, text
and buffer services inherit the change without a new ABI or compiler flag.
Version 1/2 images do not acquire permission to execute version-3 opcodes.

The public digit factory copies and validates its input. Field routing
uses no whole-word integer conversion or string construction; host scalar
conversion still uses division/remainder on encoding and multiply/add on
decoding. The ALU routines allocate immutable host objects. In particular,
Unpack now materializes two fields; host allocation/time may increase.
This is a shared functional datapath model, not a host speed optimization.

The version-3 guest can construct the identical representation using
TINSERT and recover centered fields using TEXTRACT. The fields are not
unsigned integers: negative address residues require adding 6561, negative
generation residues require adding 1162261467. A well-formed word is not
proof of a live allocation; the existing monitor validates generation and
allocation identity. The null and reserved-address rules are unchanged.

Tests cover arithmetic-oracle equivalence, boundary residues, instruction
interoperability, stale handle rejection, and the digit factory contract.
Run the full regression suite and all seven benchmarks with --compact-buffer.
No emitted guest code, image profile, guest instruction count, heap footprint
or output change is expected. Benchmark host elapsed time and allocations
separately in Phase 3E.7. No claim of native hardware timing or energy gain.
