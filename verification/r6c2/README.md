# R6C2A/B standalone REBEL-6 buffers

Run `sh verification/r6c2/verify.sh` from the TRIAD root. Optionally
pass the extracted patch folder to compare the three reports with Linux.
R2R_SOURCE and R2R_BINARY override the R6C1 defaults. Use Python 3.9+,
.NET 10 and C++20. The R6B build modifies a disposable simulator copy.
See arrays/sum for the four-way comparison of the example that returns 120.

## Layout and limits

The loader supplies an aligned stack pointer and writable space below it.
Programs using memory reserve 65536 trytes at the top of their frame
above any spill slots. The arena has 16384 four-tryte words. Each
allocation stores a length word followed by that many zeroed elements.
The budgets are 6384 cumulative elements and 10000 headers, matching the
RV32I defaults. Even empty arrays get distinct headers. X60 points to the
next free word, X61 and X62 count remaining cells and headers, and X63 is
scratch. Scalar-only programs retain their previous frame and code.

Allocations check sizes and budgets before writing. Negative sizes trap
with status 8 and either budget exhausted traps with 9. Both indexed
operations check 0 <= i < length before touching the element at
header + 4*(i+1). Invalid indices trap with 10. Narrow mem.len overflow
uses status 1. Internal loops and checks consume no additional TIR budget.
Block arguments and tselect3 preserve identity. Allocations live until exit.

## Scope

This covers validated TIR mem.alloc, mem.len, mem.load and mem.store with
bool, trit and ti<1..12> elements and ti<1..12> counts and indices.
The existing 400-line limit remains. Register entry, wide source indices,
copy, growth, floats and complex elements are outside this memory subset.
The experimental driver models initialized words with a map, checks
arena versus spill addresses and verifies sp restoration. Guest code
performs per-array checks and zero filling. The driver does not establish
stock simulator support, machine encoding correctness or physical timing.
