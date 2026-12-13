# Trit shifts, rotations, digit access, and implication

All of these instructions operate on numerical balanced-ternary digits. They do not introduce a logical `tlogic` type, memory mutation, or a hardware instruction encoding.

## Syntax and types

```text
%left: ti<12> = tshl.checked %value, %count
%right: ti<12> = tshr %value, %count
%rotatedLeft: ti<12> = trol %value, %count
%rotatedRight: ti<12> = tror %value, %count
%digit: trit = trit.extract %value, %index
%changed: ti<12> = trit.insert %value, %index, %digit
%implication: ti<12> = trit.imp %antecedent, %consequent
```

Value/result types may be numerical `trit` or `ti<N>` (1–256 trits). Shifts, rotations, and insertion preserve that exact type. Extraction always produces `trit`. The replacement for insertion must be `trit`, not `ti<1>`. Implication takes two inputs of exactly its result type, as with the other `trit.*` operations.

Counts and indices must be `ti<N>` of any valid width; they need not match the value's width. Buffers and logical types are rejected. All operands, including count/index/replacement, receive normal SSA definition, dominance, and use-order validation.

## Digit positions and direction

**Position 0 is the least-significant trit**, with weight 3^0. Position N−1 is the most-significant trit, with weight 3^(N−1).

For example, `7` in `ti<3>` is `(+,-,+)` when written most-significant first:

| Index | Digit | Weight |
| ---: | ---: | ---: |
| 0 | +1 | 1 |
| 1 | −1 | 3 |
| 2 | +1 | 9 |

Left movement sends digits toward larger indices; right movement sends them toward smaller indices. Rotations wrap within the declared width, including leading zeros.

## Shift rules

`%r = tshl.checked %v, %k` is exact multiplication by 3^k followed by a range check. Vacated low positions are zero. If nonzero high digits would be discarded, it throws `OverflowException`. For k ≥ N, only an input of zero succeeds, producing zero.

`%r = tshr %v, %k` discards the k least-significant digits and fills high positions with zero. For k ≥ N, the result is zero. There is no sign extension.

This right shift is **not truncating integer division**. For example, `2=(+,-)` shifted right once is `1`, whereas truncating `2/3` is `0`. Likewise `-2` shifted right once is `-1`.

Counts must be nonnegative. TIR deliberately rejects negative counts rather than copying stdTernary's direction-reversal convention. No count is masked to a machine-word width. Huge counts are handled by the rules above without computing an enormous power or allocating an array proportional to the count.

## Rotation rules

`trol` and `tror` rotate all N positions left or right by `k mod N`. Counts must be nonnegative. No trits are lost, and rotation never overflows. Rotating by zero or a multiple of N preserves the value; a left rotation followed by a right rotation by the same count restores the original value.

For a one-trit type, every nonnegative rotation count preserves the value. By contrast, a right shift of one or more positions yields zero, and a checked left shift of a nonzero trit overflows.

## Extract and insert

`trit.extract` returns the digit at the requested index. `trit.insert` returns a new scalar value with exactly that digit replaced; all other digits remain unchanged. It does not change the original SSA value or any memory.

Indices must satisfy `0 <= index < N`; they do not wrap. Bounds are checked using `BigInteger` before conversion to a host index. Inserting an already-valid trit cannot overflow, including replacement at the highest position.

For `7=(+,-,+)`, extracting index 1 yields −1. Inserting zero at index 1 gives `(+ ,0,+)=10`.

## Implication

`trit.imp` implements the exact table used by `stdTernary.Trit.IMP`: **max(−a,b)**. On `ti<N>` it applies independently to all N digits, including leading zeros, with no carry.

| Antecedent a | Consequent b | Result |
| ---: | ---: | ---: |
| −1 | −1 | +1 |
| −1 | 0 | +1 |
| −1 | +1 | +1 |
| 0 | −1 | 0 |
| 0 | 0 | 0 |
| 0 | +1 | +1 |
| +1 | −1 | −1 |
| +1 | 0 | 0 |
| +1 | +1 | +1 |

This is one explicitly selected implication table, not an implicit claim that all ternary logic systems share it. It remains a numerical digit operation in TIR.

## Traps, cost, and API

`DigitTrapException.Code` is `InvalidDigitCount` for a negative shift/rotation count or `DigitIndexOutOfBounds` for an invalid extraction/insertion index. Checked left-shift overflow uses `OverflowException`. These are runtime traps (CLI exit code 1); constant invalid counts/indices can pass `--check`, just like constant zero divisors. Untaken instructions do not trap.

Every operation consumes one instruction-budget unit. Internal work is bounded by the value width (at most 256 trits), not the numerical count. This is a semantic instruction count, not a native cycle count.

C# IR nodes are `TritShiftOp` with `TritShiftKind.LeftChecked/Right/RotateLeft/RotateRight`, `TritExtractOp`, `TritInsertOp`, and `TritwiseOp` with `TritwiseKind.Implication`.

## Example and verification

```sh
dotnet run --project src/TIR.Interpreter -c Release -- examples/digit-motion.tir
```

The example exercises every new instruction and returns `10 : ti<3>`.

Tests compare shifts and rotations with independent digit-array operations for every width, using zero, one, boundary, beyond-width, and huge counts. Digit extraction/insertion is checked at every position for every width, including round trips. Tests also cover loop visits, malformed syntax/types/names, budgets, signed values, and the implication truth table through both object-built and parsed IR.

The optional stdTernary comparison covers 2,160 nonnegative 32-trit shift cases (135 values × 8 counts × 2 directions), including overflow outcomes. Existing single-trit comparisons now include `IMP`. Negative counts are intentionally outside that equivalence claim. Rotations and digit access are tested against independent references, not claimed as stdTernary APIs.

The historical digit-operation milestone recorded 222 passing cases and 13 optional stdTernary cases; these are not current solution totals. See the local HTML reports under each test project's `TestResults` directory.

## Distinguish digit operations from VM field routing

TIR `trit.extract` and `trit.insert` address individual numerical digits under the contracts above. The standalone [field ALU](docs/ternary-alu-trit-fields.md) instead routes nonempty contiguous fields and packs/unpacks fixed-width vectors. Its checked insert rejects nonzero discarded high digits. The [version-3 VM](docs/ternary-vm-trit-fields.md) exposes `TEXTRACT` and `TINSERT` on 27-trit registers, with independent instruction encoding and traps. [Compact reference routing](docs/ternary-vm-compact-field-routing.md) additionally interprets centered residues; extracting a valid pattern alone does not authenticate an allocation. These extensions do not change TIR shift, rotation or implication semantics. Their logical routing widths are not hardware cycle counts.
