# M1J-E compatibility and final validation

The [P5 boundary](ternary-vm-m1a/contract.md) is the directly launched M1
application. Ship its publish directory by itself. The optional TernaryVm
directory preserves legacy v1–4 and the existing expanded v5/v6 research
runner. Each distribution has its own dependencies. The M1 launch requires
no router, shared installation or fallback.

| Image or option | TernaryVm | TernaryVm.M1 |
|---|---|---|
| Legacy v1–4 | Original or packed allocator | Reject |
| Expanded v5/v6 without M1 profile | Existing expanded runner | Reject |
| v5 with profile M1 | Reject | M1 runner |
| Packed allocator on expanded or M1 | Reject | Reject |
| Unknown version | Reject | Reject |

The [M1 loader](../tools/TernaryVm.M1.Core/M1ImageLoader.cs) validates
the version and profile once during admission. The instruction loop has
no legacy version dispatch. Neither runner converts legacy references.
The [verification directory](../verification/m1j-e) contains all new
executable code. No product project references the probe.

## Reproduce

Run in a quiet environment with .NET 10, a runtime supporting JIT
disassembly, and Python 3.9 or later. Use an empty destination name
outside the checkout. Allow several minutes for builds and replay.

```sh
python3 -B -m unittest discover -s verification/m1j-e -p 'test_*.py' -v &&
dotnet test TRIAD.slnx -c Release &&
python3 -B verification/m1j-e/run.py --rounds 8 --out ../TRIAD-M1J-E-results
```

The script produces TRIAD-M1J-E-results.zip with the report, manifests,
fixture diagnostics, deterministic legacy comparison, loop and timing
samples. Keep the full output directory private. It also contains project
source copies, binaries, raw JIT addresses and local SDK paths. A failed
check leaves intermediate diagnostics for inspection. Repeat in a fresh
directory after correcting the cause.

## Evidence and limits

1. **Structural comparison.** Two independent Release builds use the
   project-reference closure and the same Directory.Build.props. The
   second tree builds the optional executable first. Both use framework-
   dependent DLL entry points with no apphost or debug symbols. The
   entire M1 publish tree must match byte for byte, including its runtime
   configuration and dependency manifest. Only the M1 CLI, M1 Core,
   TRIAD.Architecture and TRIAD.Float application assemblies are allowed.
2. **Runtime comparison.** A separate diagnostic launch records loaded
   managed assemblies using a startup hook and collects JIT listings for
   the ownership guest and a 40,002-step countdown. For each pair compare
   module identities, method signatures, instruction mnemonics, named
   application and runtime helper targets, code sizes and exact profiled
   output. The normalized comparison omits operands such as relocated
   addresses and process-specific stack cookies. Raw listings remain
   available. The probe appears only in diagnostic and warm-driver runs.
   This covers exercised paths and managed assemblies. It cannot prove
   equivalence of every possible path or enumerate native libraries.
3. **Legacy comparison.** CLI cases exercise both allocators, v1–4,
   invalid entry points and opcodes, budgets, typed integers, both float
   result formats, bad input, expanded images, M1 examples and cross-
   runner rejection. The [A4 baseline](ternary-vm-m1a/README.md) covers
   v2. Recompile and run seven workloads in three compiler modes with
   each allocator. Check image and output digests, frame sizes, steps,
   traffic, ownership and available metadata counters. Verify final
   live words equal pinned words and reconcile allocator pairs. Compare
   deterministic columns only. This replay uses profiling and disables
   tiering. All 840 original timing rows remain unchanged. There is no
   frozen full RAM snapshot or historical timing baseline for v1, v3
   or v4.
4. **Matched measurements.** Alternate standalone-first and paired-first
   rounds. Each run uses the same image, tiering off and no CLR profiler.
   Startup measures the whole fresh-process help command, including exit.
   It is recorded once per build and round and repeated in both mode
   rows. Process time includes launch, execution and exit. Warm time
   measures eight in-process CLI calls after a correctness check and
   three warmups. It includes image I/O, setup and teardown. J-D has the
   narrower execution-only interval. Managed allocation deltas cover
   the same warm batch on the calling thread. The driver records process
   peak working set where available, including runtime and warmup.
   Compare the median paired percentage changes and first-half to
   second-half drift separately. A timing difference calls for repetition
   with the same settings and investigation if reproducible. No timing
   tolerance or statistical equivalence claim is built in.
5. **Distribution.** Report logical file bytes including separately
   shipped dependencies. Filesystem block sizes and the shared .NET
   runtime are excluded. Optional support requires a second publish,
   release testing and maintenance of both allocators, image parsers
   and the legacy regression corpus. Engineering hours are unmeasured.
   Exclude the optional directory for zero additional installed bytes.

## M1 review checklist

Use the [stage probes](ternary-vm-m1a/contract.md) alongside the full
Release tests. Check the M1B access baseline, C/D memory and retirement
boundaries, E/F ownership and backing lifetimes, G privilege and return
denials, H delegated quotas, I revocation and both exit orders, and
[J-D](ternary-vm-m1j-d.md) vector and traffic results. The P5 report
complements those tests. It does not certify compiler lowering, a guest
operating system, external simulator support or physical processor speed.

See the [M1 acceptance audit](ternary-vm-m1-acceptance.md) for the Mac
comparison, additional capacity and exit checks, and open requirements.
