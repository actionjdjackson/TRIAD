# TRIAD research questions and evidence

The original backend suite investigates where ternary-specific source and TIR operations may
help, without treating register flip counts as energy. The questions are
hypotheses, not performance conclusions or language/backend commitments.

## Testable questions

1. **Tolerance bands:** Does the banded comparison implement the intended
   inclusive stable region with less dynamic target work than the expanded
   comparison, including the boundary and widened-difference cases?
2. **Three-way selection:** How do three-way decisions behave across negative,
   zero, and positive selectors, and how do their dynamic counts compare with
   equivalent branch-based control flow? Keep eager selection distinct from
   lazy source branches.
3. **Tritwise arithmetic:** What are the operation and code-size costs of the
   seven tritwise operations, and how do their truth tables differ from checked
   integer arithmetic? Use all nine one-trit input pairs before making wider
   claims.
4. **Tree lookup:** What are the costs and target limits of a small lookup
   using typed buffers, comparisons, and control-flow merges? Do not infer
   native REBEL6 buffer support from RV32I spill slots or assembly checks.

## Curated workloads and inputs

| Workload | Checked input distribution and exact result | Features and target eligibility |
|---|---|---|
| Reaction direction | Fixed `forward=103`, `reverse=100`, `tolerance=2` returns `+1`; boundary cases use `forward=97..103` with `reverse=100`, `tolerance=2`, plus zero-tolerance and opposite-extreme inputs. | Source example [reaction-direction.triad](../examples/triad/reaction-direction.triad) and TIR [reaction-direction.tir](../examples/reaction-direction.tir). Scalar and `tcmp.band`; interpreter, RV32I compatibility, direct REBEL6 scalar emission, and MacOS ARM64 are eligible subject to their documented limits. |
| Three-way selection | `select3.tir` compares 7 with 10 and returns `-20`; validation covers all three selector polarities. | TIR `tcmp3`/`tselect3`; source control-flow example [polarity.triad](../examples/triad/polarity.triad). Scalar interpreter and backend paths are eligible. `tselect3` evaluates all alternatives before selection; source branch laziness is a separate workload. |
| Tritwise arithmetic | The representative [tritwise.tir](../examples/tritwise.tir) uses `+1,+1` and returns `-1` from carry-free `trit.sum`. Validation checks all seven operation tables over all nine single-trit pairs; wider generated cases use seed `0x54524954` in [TritwiseTests.cs](../tests/TIR.Tests/TritwiseTests.cs). | TIR `trit.min/max/xor/cons/sum/mul/imp`; currently a TIR workload, not evidence of equivalent source-level built-ins. RV32I and scalar REBEL6 lowering are eligible within documented width limits. |
| Tree lookup | The representative [tree-lookup.tir](../examples/tree-lookup.tir) queries `car` and returns `22`; the TIR workload tests also cover `cat`, `dog`, prefixes, missing keys, duplicates, and Unicode. | TIR typed buffers, loads/stores, comparisons, and loops. Interpreter, RV32I compatibility, and MacOS ARM64 buffer paths are eligible. Direct native REBEL6 rejects buffers. |

These are deterministic examples, not a representative application workload
distribution. The generated inputs and seeds are recorded in the corresponding
test or script. Source arrays are included only where the target support matrix
documents them; the tree example is explicitly a TIR buffer workload.

## Original backend suite: metrics and limitations

The pinned R2R run reports each target's dynamic instruction count and register
write-flip count separately. The latter is a simulator proxy only; it is not a
measurement of physical switching or energy. It also reports emitted RV32I
assembly UTF-8 bytes/lines and **static** spill-slot `lw`/`sw` instructions.
Those are not encoded machine-code size or dynamic spill traffic. Timing,
energy, and dynamic memory-traffic claims are not made by this suite.

Target execution eligibility is not execution evidence. RV32I/R2R results are
compatibility-simulator results; native REBEL6 assembly/encoding validation is
not native execution. The direct REBEL6 backend rejects buffer workloads.
Unavailable tools or target paths must be recorded as unavailable, not counted
as passes.

For the historical backend run, RV32I and REBEL-6 counts are from the pinned R2R
compatibility simulator. Native REBEL6 execution is not validated, direct
REBEL6 tree-buffer lowering is unsupported, and the macOS ARM64 native run was
not run on the x86_64 host. The generated report records its host and tool
revisions so these results are not mistaken for native execution.

## Reproduce the original backend suite

From the repository root, using .NET 10:

```sh
dotnet build TRIAD.slnx -c Release
dotnet test TRIAD.slnx -c Release
python3 -m unittest discover -s tools/backend -p 'test_*.py'
python3 tools/backend/run_experiment.py --output TestResults/backend
python3 tools/backend/check_ternary.py --output TestResults/ternary-backends
python3 tools/backend/check_frontend.py --output TestResults/frontend-control
```

On Apple Silicon macOS only, also run
`python3 tools/backend/check_macos.py --output TestResults/macos-arm64` for
native ARM64 execution evidence. Do not treat this check as run on other
architectures.

The backend scripts require the pinned, unmodified external checkouts described
in their `PIN` constants; `check_ternary.py` additionally requires the pinned
Workbench CLI. `run_experiment.py` writes a machine-readable report including
input hashes, tool revisions, simulator counts, assembly-text size, and static
spill accesses. Its report is written under ignored `TestResults/`. The source
and TIR integration reports are generated by the other scripts. If an external
simulator or native target is not available, report its metrics as unavailable.

Committed historical reports are available for the [backend baseline](../tools/backend/baseline-report.json),
[ternary backend checks](../tools/backend/ternary-backend-report.json), and
[source frontend checks](../tools/backend/frontend-control-report.json), with
a [macOS ARM64 report](../tools/backend/macos-arm64-report.json) when available.
Regenerate them for the current checkout before using them as current
performance evidence.


## Virtual processor and packed metadata research (Phase 4E)

The separate [VM research suite](ternary-vm-research-suite.md) evaluates seven workloads, three cumulative compiler modes and two allocators. The December 2026 [baseline](research-results.md) provides bounded empirical answers, not universal conclusions.

| Question | Current evidence | Next experiment |
|---|---|---|
| Do compact references always reduce total work? | No: last-use stress reduces guest transfers 5.35% but increases combined packed-model transfers 12.89%. | Isolate size/diagnostic calls and remove redundant retrieval. |
| Can bulk monitor operations reduce modeled work? | Copy stress reduces combined transfers 80.04% and guest steps 92.68% within the packed allocator. | Measure payload traversal and monitor costs separately; compare alternative hardware implementations. |
| Is descriptor movement the dominant bottleneck? | Last-use stress shifts 300,000 descriptors per mode, but other metadata operations account for much more traffic. | Measure one optimization at a time, including live-span checks and diagnostic scans. |
| Is worst-case metadata reservation representative? | Peak active storage is at most 37 words across this suite, far below reservation. | Evaluate fragmentation-heavy and capacity-bound workloads before changing provisioning. |
| Does digit-level work predict physical cost? | Not established: routing widths and limb conversion widths overlap; logical counters are not cycles. | Define candidate device/circuit models and calibrated latency, area and energy estimates. |
| Does packed metadata accelerate the binary host simulator? | Most paired configurations are slower; traversal has timing anomalies. | Repeat targeted runs with reversed order and controlled host conditions. |

Additional open questions include whether specialized field routing and metadata arithmetic can reduce critical-path cost, how native three-state storage can preserve reliable state and protection, and how a common IR can map operations to heterogeneous radices without changing semantics. These remain research objectives, not demonstrated hardware capabilities.

Use identical executable images for allocator comparisons; compare guest output and result across different compiler images rather than demanding identical RAM layouts. Preserve raw timing samples and all drift warnings. Original allocator metadata is unmeasured. Never add overlapping routing and conversion counters as independent cycles or infer energy from trit/register flips. See [research results](research-results.md) for the full provenance and reproduction command.
