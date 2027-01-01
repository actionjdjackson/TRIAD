# R6C2D native simulator RAM

From the TRIAD repository root run `sh verification/r6c2d/verify.sh`.
Pass the extracted R6C2D folder to compare source, assembly, results and
memory profiles with Linux. The prerequisites and R2R_SOURCE/R2R_BINARY
overrides are the same as R6C2C.
The original simulator source and installation are untouched. The build
copies the source into a new output tree and extends that copy.

## Word transfers

- `lw.t rd, rs1, offset` loads a 24-trit word from the data address
  rs1 + offset into rd.
- `sw.t rs1, rs2, offset` stores the 24-trit value in rs2 at that address.
- A tryte contains six balanced trits, so the word contains four trytes.
  The low-order tryte comes first. Each signed tryte ranges from -364 to 364.

The legacy REBEL-6 ExecutableProgram has a tryte vector, storeToHeap
and loadFromHeap. The direct driver now calls these APIs. It checks the
data address before passing it to the legacy writer/reader, which convert
an address to an index by subtracting the code footprint. The copied
vector implementation also checks actual index ranges.

The existing compiler still reserves 65536 trytes for its bump arena
when buffers are present, with up to 1024 spill trytes underneath.
The driver enforces the fixed frame, alignment, separation of spills
and array arena, data bounds, and stack collision with code/static data.
It rejects uninitialized reads and requires sp restoration at exit.
The compiler supplies per-array length checks and memory-limit traps.
A memory guard exits the experimental driver with code 86.
This is distinct from a TIR status trap. This restricted driver does
not implement unrestricted architectural data addressing, a general
heap allocator, virtual memory or hardware protection.

## Verification modes

R6D_MEMORY=compare (default) writes both the legacy tryte vector and
the previous independent word map. Every write verifies all four
trytes against balanced base-729 decomposition. Every load decodes RAM
and checks it against the map before using the RAM value. Extra
verification reads do not count as guest reads.
R6D_MEMORY=ram uses only the RAM as the value store and
R6D_MEMORY=map uses only the map. Both enforce the same access checks.
All 234 four-way differential cases use compare mode. The memory-using
cases additionally run in RAM-only and map-only modes with equal
result, status, steps and memory counters. Cases without a reserved frame have no
memory transfers. Probes include full-width limits, 137 seeded and
boundary values, adjacent-word preservation and seven failing-guard
cases in each mode.

The profile records executed word loads and stores, split by region,
the number of distinct initialized word addresses and the peak reserved
frame in trytes. Allocations are monotonic within a run. Distinct
initialized words count touched storage, not RSS or physical area.
The fixed reservation is separate from the touched count. A word
transfer corresponds to four simulated tryte transfers. Host execution
time is not a physical timing measurement. The earlier report's
assembly hashes and TIR results are kept intact.

Upstream stock execution and direct physical machine encoding remain
unverified. No TRIAD compiler or TIR semantics change is included.
