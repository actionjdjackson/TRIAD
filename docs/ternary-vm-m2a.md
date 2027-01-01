# M2A · Scalar compilation for M1

A parameterless TRIAD program can now target the protected M1 runner.
For a Release build from the repository root, try the following.

```sh
dotnet build tools/TernaryVm -c Release &&
dotnet build tools/TernaryVm.M1 -c Release &&
dotnet run --no-build -c Release --project tools/TernaryVm -- compile verification/m2a/sum.triad -o sum.tvm --m1 &&
dotnet run --no-build -c Release --project tools/TernaryVm.M1 -- run sum.tvm --metadata modeled --profile-metadata
```

The loop adds 1 through 24. Expect `HALT result=300 steps=1171` with
the current emitter. Steps count executed guest instructions. They do
not estimate processor cycles or include metadata traffic.

## Scope

The compiler accepts unannotated source or validated .tir input. It
uses the existing scalar emitter for checked word arithmetic, comparisons,
block transfers, stack slots, edge copies and budget checks. Supported
types include bool, trit, ti<1> through ti<27> and the two existing
27-trit floating formats within the emitter's operation subset. Existing
bounded wide bookkeeping rules still apply. Raw results use r0.
Floating results use the M1 format header. No service binding changes.

The backend checks TIR operations before emission and rejects system calls,
absolute loads and stores, and unexpected traps in the emitted instructions.
Only the M1 runner executes the resulting profile. The default compile path
is unchanged. Arrays, strings, complex operations, printing and runtime
entry arguments remain outside this target. No interpreter fallback occurs.

Use --tir-budget during compilation for TIR steps and --max-steps on
the runner for machine instructions. The first exhausted limit determines
the fault. Other VM profile and ownership options cannot be mixed with --m1.

## Verification

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~M2ScalarTests &&
python3 -B verification/m2a/check_guest.py
```

The tests compare interpreter results with M1 register words and check
stack restoration, step parity, overflow, division by zero, budgets and
unsupported input. The command-line checks also exercise failed compilation
with an existing output file. The next integration question is how to
transport and release owned objects across generated control flow.
