# Packed trit representation evaluation

This is the issue #16 research result, not a language, compiler, or backend
decision. The experiment compares the proposed two-bit mapping with an unpacked
byte-per-trit baseline. Its implementation and reproduction details are in the
[packed research tool](../tools/TernaryAlu.PackedResearch/README.md).

## Correctness and storage

Both representations passed **89,408 cases each** against the digit-level ALU
and exact TIR interpreter. This includes exhaustive values and operand pairs at
widths 1–4, all seven ALU operations, all six derived Boolean comparisons,
reserved-code and partial-byte tests, and generated boundary/sign/zero cases
through width 256 using seed `0x5041434b`.

Payload sizes, excluding object/runtime overhead:

| Width (trits) | Unpacked bytes | Two-bit bytes |
|---:|---:|---:|
| 1 | 1 | 1 |
| 3 | 3 | 1 |
| 4 | 4 | 1 |
| 5 | 5 | 2 |
| 32 | 32 | 8 |
| 256 | 256 | 64 |

The candidate uses one quarter as many payload bytes for widths divisible by
four. For other widths it rounds up to a whole byte, so very small values may
not save space.

## Conversion and operation costs

On the measured macOS ARM64 host with .NET 10.0.15, the candidate’s encode/decode
round-trip was slower than the unpacked baseline at every sampled width:

| Width | Unpacked median ns/round-trip | Two-bit median ns/round-trip |
|---:|---:|---:|
| 1 | 29.6 | 56.9 |
| 4 | 35.4 | 94.4 |
| 5 | 37.7 | 104.2 |
| 32 | 111.3 | 478.8 |
| 256 | 917.3 | 1373.9 |

Each median is from five 20,000-iteration samples after 2,000 warm-up
iterations; the JSON report includes all samples. These measurements include
allocations and are sensitive to runtime and host noise. They are evidence
about this implementation and method, not a general timing guarantee. Both
formats visit the same number of trits during conversion (`2N` per round-trip).
The implementation uses general-purpose `TritNumber` creation and validation;
it does not use a specialized packed arithmetic kernel.

The simulator’s digit/carry operation counters are identical for the two
representations because both are decoded before entering
`BalancedTernaryAlu`. They measure ALU algorithm work, not packed operation
cost, target instructions, cycles, switching, or energy. No machine-code size
or packed-operation timing was produced.

## Recommendation

Keep the two-bit encoding as a **candidate serialization/storage format only**.
It offers clear payload savings for medium and large widths, but this evaluation
does not establish an execution benefit: conversion is slower in the measured
workload, and arithmetic remains unpacked. Do not adopt it as TRIAD’s official
representation or add it to a backend based on these results. If packed
arithmetic is considered later, measure it as a separate implementation and
compare full operation results, code size, and timing against this baseline.

The unpacked byte representation remains the preferred simulator working
format because it matches the digit algorithms directly and avoids conversion.
The two-bit mapping was not rejected as a storage format; its invalid-code
handling and measured payload savings may be useful for serialized data where
space matters more than conversion cost. A denser base-243-per-byte layout was
not evaluated.

Regenerate current host results from the repository root:

```sh
dotnet run --project tools/TernaryAlu.PackedResearch/TernaryAlu.PackedResearch.csproj -c Release -- --output TestResults/packed-representation/report.json
```

The generated report records exact tool/source hashes and the runtime host.
For the recorded run, its base revision is `0c21600` and its worktree was
modified; the report includes hashes for the evaluator, codecs, ALU, and TIR
oracle sources. Compatibility simulator results and native target execution
are not involved.
