# R6C2C direct source arrays

From the TRIAD root run `sh verification/r6c2c/verify.sh` with the R6B
source layout, C++20, .NET 10 and Python 3.9+. Pass the extracted R6C2C
folder to compare against Linux. R2R_SOURCE and R2R_BINARY override the
Mac defaults. The script builds both tools before running any cases.
The compiler and simulator can also be used separately. For example,

```sh
dotnet build src/TRIAD.Cli -c Release &&
dotnet src/TRIAD.Cli/bin/Release/net10.0/triad.dll emit-native verification/r6c2c/sum.triad 1000 > sum.tas
```

Look under
build/source/sum for the emitted TIR, assembly and simulator transcripts.
The indexed update changes 30 to 50. Iterating the four elements returns
120. The source suite checks that direct CLI assembly matches the assembly
run by the R6B driver. Each case checks a fixed value/status and compares
the TIR interpreter, RV32I, translated and experimental direct execution.
The direct path does not translate through RV32I. The other paths serve as
controls. The simulator still models initialized words in a map.

## What fits

The ordinary source profile supports bool, trit and ti<1..12> array
literals, indexed loads and stores, assignment copies and for-in snapshots
when the lowered program stays within the existing instruction subset
and 400-line cap. Each mem.copy consumes a fresh header and its element
count in the R6C2A/B arena. The compiler saves the old pointer before
writing the destination, even if register allocation reused the same home.
It then copies the source once, with no intermediate zeroing pass. Raw
block arguments still transfer references. An empty copy consumes a header.

The frontend uses ti<40> counts. The direct standalone backend permits
these only internally in buffer programs. Literals fit ti<12>, lengths
are bounded by 6384 and conversions from narrow values are exact. Block
arguments, selection and negation cannot increase maximum magnitude.
Addition requires a literal unit operand and subtraction requires a literal
unit on the right. The TIR budget allows at most one million steps, so
the maximum possible magnitude is 265720 + 1000000, within 24 trits.
Narrow conversions retain checks. Unsupported wide operations are rejected
before emission. This does not enable arbitrary ti<40> arithmetic or returns.

Capacity, growth, slicing, float and complex elements, and general register
entry with arrays are outside this subset. The experimental simulator does
not establish independent instruction encoding or upstream RAM support.
