# R6E complex scalar arithmetic

The experimental REBEL-6 Float27 emitter accepts complex values internally.
Keep the existing standalone result convention by returning a component
with .real or .imag, a squared magnitude, a boolean or a small integer.
A direct complex return is rejected. The profile excludes complexp, arrays,
print and register entry. It adds no opcodes or simulator callbacks.

From the repository root, use .NET 10 and the R6D simulator prerequisites.

```sh
dotnet build src/TRIAD.Cli -c Release
cli=src/TRIAD.Cli/bin/Release/net10.0/triad.dll
dotnet "$cli" run verification/r6e/orbit.triad
dotnet "$cli" emit-native verification/r6e/orbit.triad --float27 > orbit.tas
```

The first run executes in the reference interpreter. To execute the assembly
and compare it to the reference, use sh verification/r6e/verify.sh with the
extracted reference folder as its argument. Omit the argument for local
checks. This wrapper runs R6D and its predecessors first. It writes
complex/report.json and one directory per case with inputs, emitted assembly,
interpreter expectations and register dumps for all three memory modes.

## Arithmetic

The [CX1 rules](../../docs/complex-numbers-cx1.md) govern all operations.
Each complex stack home uses four words in real then imaginary order,
each component stored as a signed significand and exponent. Block edges
move all four words in parallel with the other arguments. Each complex
operation consumes one TIR step. Stack and code limits are inherited from
R6D. Shared helper loops use scratch registers through X127.

For a finite component the emitter represents the result as N/D. N is
a signed sum of two exact products. D is one or the positive sum of the
two squared divisor components. Each product uses two base-3^18 limbs and
its own power of three. The guest compares 2*N with q*3^(e-17)*D to find
the sign, exponent and significand and test the rounding midpoint. It sorts
the four terms by exponent and accumulates signed limbs from high to low.
With B = 3^18, each original product coefficient is bounded by H squared
where H = (B-1)/2. A denominator coefficient multiplied by q up to B+1
has magnitude below B^3/4. The sum of all four absolute coefficients
is below B^3. Once the prefix dominates that bound the remaining terms
cannot change the sign. A zero prefix can skip an arbitrary exponent gap.
This avoids rounding finite products before combining them. Special values
follow the per-term rules, including the zero and infinite divisor cases.

The tests cover both tie policies, cancellation, extreme scales, exceptional
values, projections, equality, loops and budget exhaustion. The orbit example
returns the first escape iteration for one point. Its guest instruction
count includes software arithmetic and is not a physical timing estimate.
