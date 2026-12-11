# Packed trit representation research

This standalone experiment evaluates the issue #16 two-bit-per-trit candidate
against the unpacked byte-per-trit representation used by the digit-level ALU.
It does not add packed arithmetic to the simulator, compiler, or any backend.

## Reproduce

From the repository root with .NET 10:

```sh
dotnet run --project tools/TernaryAlu.PackedResearch/TernaryAlu.PackedResearch.csproj -c Release -- --output TestResults/packed-representation/report.json
```

The command fails on a representation round-trip mismatch or any discrepancy
against both `BalancedTernaryAlu` and the exact `TirInterpreter`. It writes a
machine-readable report containing the TRIAD revision, source hashes, host,
correctness counts, storage sizes, simulator operation counters, and conversion
timings. Generated reports belong under ignored `TestResults/`; regenerate for
each checkout and host.

## Representations

- **Unpacked baseline:** one signed byte per trit: `0xff` = -1, `0x00` = 0,
  `0x01` = +1. Payload size is `N` bytes.
- **Two-bit candidate:** `-1 = 10`, `0 = 00`, `+1 = 01`, and `11` is invalid.
  Trit 0 (least significant) occupies the lowest two bits of byte 0; each next
  trit uses the next higher pair. Payload size is `ceil(N/4)` bytes. Unused
  high pairs in a partial final byte must be zero.

Payload sizes exclude object headers and allocator metadata. Both decoders
reject invalid codes and incorrect payload lengths.

## Evidence and limits

The validation exhausts all values and operand pairs for widths 1 through 4,
including all arithmetic operations, three-way compare, and the six derived
Boolean comparisons. It also checks extrema, zero divisors, sign combinations,
and deterministic generated inputs at widths 8, 19, 32, 33, 64, 127, 128, and
256 using seed `0x5041434b`.

Operation counters are the digit/carry metrics from the unpacked ALU, after
decoding. They are reported separately for each representation, but are
expected to match because this experiment does not implement packed arithmetic.
Conversion work is reported as trit visits, not machine instructions. Timing
measures only encode/decode round trips on pre-encoded input, includes
`TritNumber` and byte-array allocations, and excludes ALU execution and initial
input encoding. It uses 2,000 warm-up iterations and five 20,000-iteration
samples; the median is reported. Timing is informational and host-dependent.
Machine-code size, packed arithmetic cost, native execution, switching, and
energy are unavailable.

See the [evaluation and recommendation](../../docs/packed-representation-evaluation.md).
