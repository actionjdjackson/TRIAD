# Phase 3E.4 — Compact parallel-copy staging

`--compact-staging` (API `compactStaging: true`) implies compact references and
all prior ownership/spill optimizations. `--compact-references` remains the
Phase 3E.3 comparison mode, with its original two-word staging stride.

The backend reserves one staging word per maximum block parameter in compact
staging mode. Both scalars and packed references fit in one word. Reference
homes, identity elimination, retain-before-replace, permutation handling,
post-edge cleanup and the separate scratch word are unchanged. All sources
are staged before any destination writes. The existing `!compact` guards
prevent the paired-generation loads, stores and clears from touching the next
staging word. Pure scalar programs already use stride one; paired modes still
use stride two. No changes to monitor services or image format are required.

If a compact managed program has H home words and P maximum block parameters,
its stack frame changes from H + 2P + 1 to H + P + 1. The scratch word moves
with the staging boundary. With the current RAM and instruction encoding,
only immediate offsets and frame bounds change; instruction counts and code
word counts are expected to remain unchanged. This is not a change to heap
payload sizes or host-side allocator metadata.

Run TernaryVmCompactCompilerTests and the complete regression suite. The
existing tests compare the interpreter with paired, compact, and compact
staging modes, including duplicate inputs, buffer aliases and no-edge code.
The new mixed-parameter swap loop expects exactly four words saved. Compare
output, return, heap reclamation, instruction count, and contiguous free RAM.

Benchmark the same four workloads used for Phase 3E.3, replacing
`--compact-references` with `--compact-staging`. The ownership-edges benchmark
should shrink from 22 to 18 stack words with 344 code words, 55236 VM steps,
and 3722 largest-free-block words. These are predictions based on the recorded
Phase 3E.3 run, not measured Phase 3E.4 results. No-edge programs should be
unchanged. The stress workload should save one word per maximum block
parameter, without altering allocation or reclamation counts.
