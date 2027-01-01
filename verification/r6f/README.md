# R6F complex returns and multiword arrays

Use the existing experimental R6D profile for standalone complex returns.
The real significand and exponent are in a1 and a3. The imaginary
significand and exponent are in a4 and a5. Status remains in a2 and
is copied to a0 on exit. Both result pairs are cleared on a complex
returning program's trap. On success a zero component is (0,-9841).
The result type determines which registers to read.

Enable both profiles when using arrays. From the repository root run

```sh
dotnet build src/TRIAD.Cli -c Release
cli=src/TRIAD.Cli/bin/Release/net10.0/triad.dll
dotnet "$cli" run verification/r6f/product.triad --dynamic-arrays
dotnet "$cli" emit-native verification/r6f/product.triad --float27 --dynamic-arrays > product.tas
```

The interpreter prints 11 - 2i. The second command emits assembly for
the R6C2D experimental driver. The C# API is Rebel6Float27.Emit with
dynamicArrays set to true for an array program. Use the compiler's
array identity profile for this mode. The regular CLI remains unchanged.

## Memory

R6C3's heap now also serves the combined profile. A scalar, Float27 and
complex element occupy one, two and four words respectively. During
collection a live descriptor's mark carries its element width. The
collector copies active words and reserves the entire capacity in the
new bank. The source still sees counts and capacities in elements.
The active bank has 6384 words shared among all arrays, at most 3192
floats or 1596 complex elements alone. Growth must fit the old and new
allocations during replacement. The retaining interpreter budgets logical
elements, so exhaustion may differ. Fixed length uses canonical zeros,
permits indexed writes and rejects pushes and pops that change length.

The combined profile keeps the R6D 1024-tryte stack and 8192-line assembly
limits. It uses X140 through X151 for memory operands and saves persistent
heap registers across complex operations in X160 through X167. Bounded
ti<27> and ti<40> indices use the existing unit-step checks. The profile
does not support floatp, complexp, text, nested arrays, printing or returning
an array. It provides no new hardware instructions or timing guarantees.

## Verification

Run sh verification/r6f/verify.sh with the extracted reference directory.
The wrapper also runs R6E and earlier checks using the same simulator
prerequisites. The wide directory holds sources, assembly, reference
values and register dumps. The suite compares both result pairs and status
in comparison, RAM and map modes. Five physical-capacity cases deliberately
expect native status 9 where the interpreter succeeds. The other cases
compare directly against the interpreter. The report includes assembly
hashes, instruction counts and memory profiles. No stock hardware execution
is claimed.
