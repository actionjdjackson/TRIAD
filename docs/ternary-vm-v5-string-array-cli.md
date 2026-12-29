# D7E-4B3a experimental CLI

The hypothesis is that the existing identity API can run unchanged through
the CLI, with explicit selection at both compile and run time. A failed
write to shared storage should leave both aliases and the snapshot intact.
No performance or resource equivalence is assumed.

From the repository root, use a fresh output path.

```sh
dotnet run --project tools/TernaryVm -c Release -- compile main.triad -o demo.tvm --expanded-v5 --string-array-identities
dotnet run --project tools/TernaryVm -c Release -- run demo.tvm --string-array-identities
```

```triad
var a: [string] = ["A"];
var b: [string] = a;
let saved: [string] ~= a;
b[0] = "B";
return a[0] == "B" && saved[0] == "A";
```

Expected raw result is 1. The compile switch selects the B2 source rules
for the entry file and imports. TIR files retain their explicit operations.
The flag enables string services, ownership, managed arrays, identities,
adaptive push and bulk mutation together. These are existing machine-wide
capabilities, including adaptive push for supported scalar arrays in TIR.
Last-use reclamation stays at its default. No capability is encoded into
the image. Running without the flag can trap at the first protected service.
The option requires v5 and cannot be repeated. Benchmark mode is unchanged.
See the [B3b receiver rules](ternary-vm-v5-string-array-identity-compiler.md#d7e-4b3b-captured-receivers)
for nested mutation. The identity profile also accepts string-array TIR `mem.slice` and `mem.concat` through selectors 3693 and 3694.
