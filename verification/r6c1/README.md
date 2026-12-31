# R6C1 scalar spills

Run `sh verification/r6c1/verify.sh` from the repository root. Optionally
pass the extracted R6C1 folder to compare both reports with Linux.
Override R2R_SOURCE and R2R_BINARY for other installations. The script
requires .NET 10, Python 3.9+, a C++20 compiler and the R6B source layout.
Set TMPDIR to a writable output parent to retain the build and logs.

The direct single-hart emitter keeps the 21-register pool, CFG coloring
and parallel-copy scheduler. It assigns each overflow home its own slot,
without trying to minimize slot count. A frame requires writable space
below sp and uses four trytes per word. The prologue reserves it before
entry checks and the common exit releases it on success and TIR traps.
Scalar VMs and RV32I emission are unchanged. The loader must provide the
stack. The emitter does not check physical memory availability.

The experimental driver handles only word accesses in this private frame.
It rejects out-of-frame and unaligned offsets, uninitialized reads and
an unbalanced sp at exit. It models words in a map, bypassing the legacy
data memory implementation. It also handles cmp.t and sti.t. This tests
instruction semantics independently of RV32I translation. General guest
memory, machine encoding and stock direct execution remain unverified.
See the [ISA](https://github.com/aiunderstand/ternary-workbench/blob/master/docs/rebel6-isa.md)
for load/store operand order and four-tryte words.

The 22 pressure cases compare the interpreter, RV32I, translated REBEL-6
and experimental direct driver against fixed expected values and statuses.
They include four loop rotations, ternary comparisons, negation, four
spilled select inputs, arithmetic and trap cleanup. The report counts
static load/store sites. The 31-value sum occupies 390 assembly lines.
The 32-value sum exceeded the 400-line bound. Other programs may reach
the image cap sooner or later. The register threshold is a property of
simultaneous interference, not total definitions.
