# R6D two-word Float27

The standalone experimental direct driver can execute software Float27
operations using integer instructions. No floating-point opcode or simulator
arithmetic callback is added. The compiler rounds constants using TRIAD.Float.
Every binary operation is performed by the generated guest instructions.

From the repository root, run the following after installing .NET 10.

```sh
dotnet build src/TRIAD.Cli -c Release
dotnet src/TRIAD.Cli/bin/Release/net10.0/triad.dll emit-native \
    examples/float-thirds.tir --tir --float27 > thirds.tas
```

Omit --tir for TRIAD source. The emitter entry point is
Rebel6Float27.Emit(ValidatedProgram, maxInstructions). Without the flag
the existing native backend and dynamic-array profile remain unchanged.

## Representation

One Float27 value occupies two consecutive four-tryte stack words.
The first stores the signed 18-trit significand m and the second the
signed nine-trit exponent e. A finite value equals m times 3^(e-17).
The finite range of exponents is -9841 through 9840. Zero is (0,-9841).
At exponent 9841, zero significand means NaN and +/-193710244 mean
positive and negative infinity. At exit a1 carries m, a3 carries e,
and a2 carries status. A scalar result clears a3. Both result registers
are zero on a trap. The status remains available in a0 at ECALL.T.

## Arithmetic

Addition aligns magnitudes exactly for gaps below 18 and uses the larger
operand when the smaller is strictly below half a unit. The exact product
uses two base-3^18 limbs. Before carry each limb stays below four times
3^18, inside a signed 24-trit register. Division generates quotient trits
with a remainder. Underflow retains the comparison to half a unit.
At the upper significand boundary the next magnitude is two units away.
Both nearest tie policies use that spacing, including at overflow.
Even-rank ties use the parity of m + (e-Emin)*3^17 for positive magnitudes.

Float27 constants, add/subtract/multiply/divide, predicates, classification,
integer-to-float conversion, three-way selection and block arguments are
supported. Auxiliary scalar operations include constants, checked add/subtract,
scalar conversion and integer comparison for bool, trit and ti<1..12> as
allowed by TIR. The profile rejects other float formats, float-to-integer
conversion, arrays, complex numbers, print and register entry. No coupling
to the separate dynamic heap is implied. SSA values use fixed stack homes
within 1024 trytes. Assembly is limited to 8192 lines. Each TIR instruction
and terminator costs one budget unit, independent of generated instruction
count. This is a correctness experiment with no timing or hardware claim.

## Checks

Run sh verification/r6d/verify.sh with the extracted reference folder to
compare with Linux. Omit the argument for local checks. R6C3 prerequisites
apply. The C# oracle runs the exact-rational TIR interpreter separately
from code generation. Python compares both result registers, status and
the R6C2D profiles in compare, RAM and map modes. The report includes
assembly SHA-256 for each case. Raw TIR or TRIAD, assembly, register dumps
and expected values remain in the temporary build tree. The source and
thirds examples also compare CLI emission to API emission. The direct
driver is experimental. Stock Workbench encoding and physical execution
are unverified.
