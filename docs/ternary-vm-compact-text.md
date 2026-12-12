# Compact text monitor (Phase 3E.5A)

`--compact-text` implies `--compact-staging`. Earlier flags remain comparison modes.
`TernaryVmBackend.Compile(..., compactText: true)` selects the same lowering.

Extended SYS 13 selectors (family 1), compact heap initialization required:

| Selector | Operation | Inputs | Result |
| --- | --- | --- | --- |
| 733 | Print | r0 handle | no value (r0 clobbered) |
| 734 | Count | r0 handle | r0 scalar count |
| 735 | Index | r0 handle, r2 index | r0 Unicode scalar |
| 736 | Compare | r0/r2 handles | r0 comparison trit |
| 737 | Concat | r0/r2 handles | r0 fresh packed owner |
| 738 | Slice | r0 handle, r2 start, r4 count | r0 fresh packed owner |
| 739 | Display format | r0 scalar, r2 tag | r0 fresh packed owner |
| 740 | Exact format | r0 scalar, r2 tag | r0 fresh packed owner |

r5 is the selector; r1 is zero on success; r3 receives the fixed managed heap ceiling.
r0, r1, r2 and r3 may be clobbered. Other registers are preserved. No caller
heap-end setup or update is required. All non-null input references are validated
against the allocator before output/allocation; malformed, null and stale handles
trap with MemoryBounds. Underlying UTF-9T operations retain their existing
validation and trap behavior. Allocation uses the shared compact generation limit.
The monitor reuses existing text algorithms and packs allocation results within
the same VM instruction. Input ownership counts are unchanged. Fresh results
transfer their owner to the compiler's existing compact slot machinery.

Literal descriptor construction, string forwarding/selection and buffer access
retain their existing bridge paths in this increment. No change to executable
format, stack layout, allocator metadata or earlier monitor selectors. This is
monitor-level fusion, not evidence of lower physical hardware execution cost.
Compare `--compact-staging` and `--compact-text` for all four benchmarks; record
code words, frame words, steps, heap diagnostics and output equivalence.
