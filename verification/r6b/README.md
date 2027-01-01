# R6B experimental direct execution

Run from the TRIAD root on macOS with .NET 10, Python 3.9 or later and a
C++20 compiler. Use a new output directory per run. The default baseline
binary is TestResults/backend/R2R. Override it with run.py's --r2r option.

```sh
B=$(mktemp -d "$HOME/Downloads/TRIAD-R6B.XXXXXX") &&
dotnet build tools/BackendExperiment -c Release &&
python3 -B verification/r6b/build.py "$HOME/Desktop/R2R-current-source" "$B/build" &&
python3 -B verification/r6b/boundaries.py "$B/build" &&
python3 -B verification/r6b/run.py "$B/build" &&
echo "$B/build/results/report.json"
```

The build copies selected C++ sources and headers into the output tree.
It checks for specific legacy source fragments before changing the copy.
The original simulator installation and source stay untouched.
The driver passes native assembly directly from the parser to the REBEL-6
assembler and simulator. It bypasses RV32I translation. The experimental
copy dispatches add.t and sub.t using signed balanced reduction modulo
3^24 and implements only the exit convention for ecall.t with a7 = 93.
The boundary probe checks both signs. Other simulator behavior is inherited,
including legacy immediate widths. No physical encoding or timing claims
follow from running the simulator's internal instruction representation.

The 127 cases come from tools/backend/check_ternary.py. Each uses the same
TIR and budget for both emissions. The interpreter supplies the reference
value and trap status. RV32I and translated REBEL-6 return a1 and gp.
Direct execution returns a1 and a2, with a0 checked independently at exit.
The report records pairs in [value, status] order. The checker retains
assembly, transcripts and per-case inputs on disk. A failed run may leave
partial output. Only a complete run writes report.json.

The experiment covers scalar programs. Arrays, complex numbers and stock
direct native execution remain unverified. The baseline binary is hashed
separately because it can differ from the provided source snapshot.
