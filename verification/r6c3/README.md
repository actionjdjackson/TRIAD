# R6C3 dynamic scalar arrays on experimental REBEL-6

Use the CLI from the repository root with .NET 10.

```sh
dotnet build src/TRIAD.Cli -c Release
cli=src/TRIAD.Cli/bin/Release/net10.0/triad.dll
dotnet "$cli" run verification/r6c3/alias.triad --dynamic-arrays
dotnet "$cli" emit-native verification/r6c3/alias.triad --dynamic-arrays > alias.tas
```

The example returns 42. The first command after building uses the interpreter.
The second emits assembly for the experimental R6C2D direct driver.
The same flag works with emit-tir. The API is NativeRebel6Backend.EmitDynamic
on validated TIR. For source, use TriadCompiler.CompileWithArrayIdentities.
The default CLI and Emit API keep the R6C2D behavior.

## Scope

Standalone scalar arrays of bool, trit and ti<1..12> support runtime capacity,
reserve, adaptive and in-place pushes, bulk append, scalar and bulk pop,
snapshots, slices, concatenation and copying. Named bindings share via =.
Use := or .copy() to get independent contents and preserve capacity and policy.
The integer form ti<12>[n] grows, [n!] caps capacity and [n=] sets length,
zero-filling the tail. Fixed length permits indexed writes and rejects length
changes. The existing bounded ti<40> index subset can also return counts and
capacities. General wide arithmetic, text, floats, complex arrays and register
entry are outside this profile. Dynamic emission allows up to 8192 assembly
lines. It uses the experimental simulator and does not validate stock encodings.

## Storage and limits

The emitted code uses the existing 65536-tryte arena plus up to 1024 spill
trytes. A 5120-tryte table has 256 stable descriptors of five words each.
Two 6384-word banks hold payloads. Remaining space is unused. Descriptors
hold length, capacity, policy, address and a temporary mark. Only active cells
are read. The emitter derives roots from register allocator liveness before
each allocation or growth, including spilled values and outgoing arguments.
Marks deduplicate aliases. Collection copies active cells to the alternate
bank, reserves space for each live capacity and recycles dead descriptors.
This is a bounded array heap. No general malloc or new system calls are used.

At most 10000 new arrays may be allocated per execution. Growth stages a
replacement while the old capacity is still charged. Adaptive growth tries
3x, 2x and rounded-up 1.5x, starting at one for an empty scalar push.
Reserve requests an exact minimum. Inactive cells do not need initialization
until exposed. TIR budget checks still charge each instruction and terminator
once. Generated copy loops consume simulator steps. Invalid size, capacity
exhaustion and bounds violations use statuses 8, 9 and 10 respectively.

The interpreter retains all allocations. Equal numeric cell budgets can
therefore produce different observable capacities and exhaustion results.
The temporary case checks 4 with interpreter retention and 6 with native
reclamation. The reuse case checks retained exhaustion and a native result
of 300. Both also check the logical result against a larger interpreter budget.
Do not assume equivalence under memory pressure. Compaction can increase
transfer counts and no performance improvement is claimed.

## Reproduction

Run sh verification/r6c3/verify.sh with the extracted reference folder as
its argument, or omit the folder for local checks. The R6C2D prerequisites
and R2R_SOURCE and R2R_BINARY overrides apply. The script builds a temporary
driver, runs previous checks and emits dynamic/report.json. Each new case
checks the source interpreter, explicit expectations and three simulator
memory modes. Profiles include assembly hashes, guest instruction counts,
word loads and stores split by region, distinct initialized addresses and
peak reserved frame trytes. Counts include heap metadata and copying.
