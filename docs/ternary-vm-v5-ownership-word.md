# C4J-D1A — checked ownership word (standalone primitive)

Baseline: C4J-A source archive, with the TMOM v0.5 protected ownership
proposal as design context. This bounded checkpoint implements the
previously selected M1A P2 positive 27-trit ownership counter and a
pure transition planner. It deliberately does not change the C4J-A
three-word string representation, array layout, VM service dispatch,
or compiler lifetime behavior while C4J-B/C4J-C are still pending.

## Contract

The immutable input is the current live ownership metadata word, with
exactly 27 balanced trits and value in 1..3,812,798,742,493. The initial
word represents 1. Zero and negative words are malformed *live counts*.
An empty string's null reference is not a count word; null-handle no-op
behavior belongs to a later service layer.

Plan receives the entire signed operation, before narrowing, and checks
it before validating the live input count. This is the proposed HREF
count transition in isolation, not a complete HREF call.

| Input operation | Preconditions | Plan |
| --- | --- | --- |
| -1 | count > 1 | Write count-1 |
| -1 | count = 1 | Reclaim; no replacement word |
| 0 | valid count | None; no write |
| +1 | count < maximum | Write count+1 |
| +1 | count = maximum | ArithmeticOverflow; no plan |
| outside -1..1 | any count | InvalidSystemCall; no plan |
| valid operation | malformed count word | InvalidEncoding; no plan |

The transition uses the existing checked balanced-ternary ALU, and
validates sign by scanning the highest nonzero digit. The returned plan
is immutable and has no effect on the input. The final release cannot
publish a live count of zero. A later heap layer must preflight typed
kind, identity, frame effects and child obligations, then perform the
write or final destruction without guest interleaving. It must reject
stale handles; re-running a pure plan on the same word does not represent
a second valid release. No handles are validated or generations advanced
by this code. No physical metadata word is yet placed in heap memory.

## Hypothesis and limits

A positive single-word count using checked digit-level adjustment is
sufficient for all single-owner and shared-owner transitions in a flat
acyclic string/array graph. Compiler-proven borrowing and transfers can
use no adjustment. This checkpoint measures neither runtime speed nor
physical circuit cost. The future heap integration must account for the
new protected metadata word and all new modeled memory traffic.

## Validation

The targeted MSTest suite covers initialization, full-width range,
carry/borrow boundaries, 5,000 deterministic random positive counts with
all three operations, malformed count widths/signs, full signed invalid
operations and precedence, pure failure plans, and a multi-owner trace.
The numeric oracle decodes balanced digits independently of the VM
integer conversion and digit-level ALU under test. These tests have been
authored, not executed on the design environment (no .NET 10 available).

Run on an installed .NET 10 SDK:

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmOwnershipWordTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test TRIAD.slnx -c Release
```

Do not label D1A verified or enable reclaiming code until live results
are recorded. D1B must integrate the approved protected placement/kind
model and failure preflight; D2 must add scalar operations and raw
service isolation; later steps handle string-array edges and compiler
ownership analysis.
