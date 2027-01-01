# R6G1+G2 — paired Float27 lowering experiment

**Hypothesis (before implementation):** combining radix-three digit addition and
carry reduction in the exact two-limb product should reduce executed guest
instructions without changing its exact integer coefficient. An equal-exponent
sum may avoid alignment and rounding when its exact result is already
representable. Expect fewer steps for arithmetic-heavy workloads, no reduction
in guest RAM traffic from these arithmetic changes, and possible code-size or
step regressions on paths that take the extra tests but not the fast path.

Baseline: R6F standalone experimental direct-driver profile, including the
archived Linux reports and the same TIR budgets and RAM modes. Keep the default
emitter byte-identical. The experimental flag is `--float27 --optimize-float27`,
optionally with `--dynamic-arrays`. Neither ABI, word width, TIR step charging,
floating-point format nor memory management changes.

Use `sh verification/r6g/verify.sh /path/to/reference-bundle` from the repo.
This replays the R6F chain before generating and executing paired optimized
programs, comparing result/status and all RAM modes. Results are guest
instruction counts, not physical cycles, latency, energy or clock speed.

## Exact arithmetic changes

For a product of unsigned significands, use radix-three digits with the
same base B = 3^18 and two-limb coefficient. After a digit is added,
the low limb is less than 4B; reduce using at most a 2B subtraction
and a B subtraction. Zero and unit coefficients have direct exact
paths. For sums, after ordering by magnitude, skip alignment for a
zero operand or an equal-exponent result that fits the significand.
Smaller exact results still pass through normalization. Otherwise
retain the original exact alignment and rounding machinery. The
quotient algorithm and complex rational comparison machinery are unchanged.

The additional boundary tests exposed a pre-existing R6D shortcut defect:
at magnitude L = 64570082 the distance to the predecessor H at the previous
exponent is 2/3 of the current unit, so the midpoint is 1/3 below L.
An opposite-sign operand with exponent gap 18 can exceed that midpoint.
The optimized profile aligns this special case instead of returning L.
Four explicit cases (both signs and both tie policies) document the
reference mismatch and require the optimized profile to match TIR.
All other reference results must match the interpreter or the existing
five R6F physical-capacity exceptions. The old profile is retained
byte-for-byte as a historical reference, not recommended for this edge.

## Evidence and limitations

The Linux snapshot through R6F (reconstructed from prior patches, no Git
HEAD) produced 508 identical archived default assembly hashes, and
671 paired cases: 326 Float27, 129 complex, 53 wide array/return and
163 additional exact-arithmetic/workload cases. All optimized values,
status codes and RAM counters agreed in compare, RAM and map modes.
The new suite measures static assembly byte size and executed guest
instructions, not timings. Regression cases are retained, including all
cases with increased guest steps. A first candidate report is included
for transparency; the final report reflects the zero/unit and narrow
gap-18 refinements.

| Corpus | Reference steps | Optimized steps | Reduction |
|---|---:|---:|---:|
| Float27 | 45,720 | 43,715 | 4.39% |
| Complex | 10,202,077 | 10,160,972 | 0.40% |
| Wide arrays / returns | 501,415 | 500,328 | 0.22% |
| New boundaries and workloads | 224,554 | 194,395 | 13.43% |

The scalar Mandelbrot escape workload returns 33 in both profiles,
102,886 to 91,870 steps. The complex version also returns 33,
2,588,710 to 2,577,200 steps. The 100-iteration multiplication loop
uses 37,840 to 32,543 steps. The sum loop regressed slightly
(33,296 to 33,496). RAM traffic is unchanged in all cases.
Counts are corpus-specific, not universal speedups.

The standalone assembly still uses software arithmetic; no optimized
floating-point instructions, R6CC integration, extra formats or
physical hardware capability are claimed. Complex exact comparison and
denominator scaling remain the major optimization candidates. The
8192-line limit still applies; code growth can restrict larger programs.
