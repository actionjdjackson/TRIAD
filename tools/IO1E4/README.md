# LANG-IO1E4 — supplemental execution verification

This is a verification-only package: no compiler, runtime, simulator, or historical benchmark changes. Run from the TRIAD repository after applying IO1E1. Use the existing IO1E1 runner first, without the optional Workbench argument:

```sh
dotnet build src/TRIAD.Cli -c Release
dotnet build tools/TernaryVm -c Release
dotnet test tests/TernaryVm.Tests --filter FullyQualifiedName~MonitorEntryTests
dotnet test tests/TIR.Tests --filter FullyQualifiedName~EntryNativeBackendTests
python3 -B tests/cli/verify_io1e.py --arm64 --out TestResults/io1e4-backends-r1
```

Expected baseline: 86 VM probes, 9 native ARM64 probes, and one R2R assembly emission check. NativeAOT requires the ARM64 .NET 10 SDK on Apple Silicon, Xcode command line tools, and its publish dependencies. Python may be x86 under Rosetta. The baseline script stops at a failed test; send the command log and any error rather than treating a partial run as a pass.

Unzip the supplemental package to Downloads and run:

```sh
python3 -B "$HOME/Downloads/IO1E4/verify_io1e4.py" \
  --base TestResults/io1e4-backends-r1 \
  --out TestResults/io1e4-supplemental-r1
```

Expected supplemental counts: vm 146, vm_rejection 5, arm64 108 (259 total). The 146 VM cases include 81 comparisons, 27 lazy selections (outcome tests, not execution traces of unselected instructions), 9 negations, 10 domain tests, 11 four-argument tests, and 8 trace/transport tests. ARM64 runs 86 checked addition/domain/transport cases against the baseline executable, 13 float/text cases against a new executable, and 9 typed-array/budget cases against a new executable. The native float display oracle is deliberately limited to observable decimal output; it does not establish every internal bit/trit or independently validate the shared float runtime. The baseline mixed-type program compares outputs to the interpreter and covers all entry spellings and arrays. Counts between suites overlap; 354 combined test invocations does not mean 354 unique semantic contracts.

The supplemental runner checks the baseline manifest and CLI hashes, checks native Mach-O ARM64 architecture, builds each new program once, invokes artifacts in a separate working directory, logs inputs/stdout/stderr/exit status, and checks artifact hashes. It stops on infrastructure errors and records completed semantic probes even if some fail. No interpreter fallback. It does not test encoded REBEL-6 machine code or physical ternary hardware. VM monitor inputs remain a count followed by signed decimal lines; extra lines beyond the frame are not an argument-count error.

After success, run:

```sh
dotnet test
python3 -B tests/cli/verify_io1d.py
zip -r "$HOME/Desktop/TRIAD-IO1E4-R1.zip" \
  TestResults/io1e4-backends-r1 TestResults/io1e4-supplemental-r1
```

Send the evidence archive and the full .NET test totals. Do not overwrite earlier evidence directories. If either run fails, keep the directory and send its `commands.jsonl` (and `cases.jsonl` if present) plus the terminal error. Use new `-r2` directories for retries. These are newly authored tests, not execution-verified by the authoring environment, which lacks a .NET SDK and macOS.
