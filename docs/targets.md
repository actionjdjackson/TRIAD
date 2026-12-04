# Compilation targets

A file can select one execution target before its function and algebra declarations:

```triad
@target(REBEL6);

func main() -> trit {
    return 103 <=> 100;
}
```

The exact, case-sensitive names are `REBEL6` and `RV32I`. `RISCV` is not an alias:
this implementation supports a bounded RV32I input dialect for the existing R2R
toolchain, not every RISC-V profile or a general operating-system ABI.
`REBEL6` selects direct assembly for the pinned Workbench ISA. Native assembly
and encoding checks exist; native execution remains unverified.

`@target(Name);` applies to the entire compilation. It requires a semicolon and
may appear only once, before declarations. It is not a function or block attribute.
It can coexist with `@algebra(Name)`: algebra chooses operator meaning; the target
chooses an implementation without changing checked arithmetic or type semantics.

From the repository directory:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- emit-asm examples/triad/target-rebel6.triad
dotnet run --project src/TRIAD.Cli -c Release -- emit-asm examples/triad/target-rv32i.triad
dotnet run --project src/TRIAD.Cli -c Release -- emit-asm examples/triad/diamond.triad --target RV32I
```

Files without the annotation remain portable. Assembly emission requires a source
target or `--target REBEL6|RV32I`. Matching selections are accepted; conflicting
selections fail. Existing `emit-native` and `emit-r2r` commands remain shorthand for
REBEL6 and RV32I and enforce the same conflict checks. The optional positional
instruction budget remains supported alongside `--target`.

`check`, `run`, and `emit-tir` also validate any selected target. `run` still uses
the reference TIR interpreter: a target annotation does not launch a simulator.
The generated TIR text contains no target metadata; retain the source annotation
or choose the target again when using a standalone TIR file.

Capability checks use the actual emitter, including its type, instruction,
register-capacity, and assembly-size restrictions. Only the lowered program is
checked for target support; unused function bodies are source/type checked but
are not emitted. Current assembly targets support scalar bool, trit, and ti<1..12>
and the instruction subset below. Selecting a target never silently substitutes an
approximate operation or suppresses an error. There is no mixed-target linking or
automatic fallback to another architecture.

## Instruction coverage

Both targets now support these operations for scalar widths up to 12 trits:

| TIR operation | Lowering / behavior |
|---|---|
| `const`, checked add/subtract/negate/convert | Register arithmetic with destination bounds checks |
| `tcmp3`, `tselect3`, branches and block arguments | Signed comparisons and parallel edge copies |
| `tcmp.band` | Exact difference in a wider machine register; inclusive band; rejects negative tolerance |
| `tcmp.range` | Inclusive endpoints; rejects minimum greater than maximum |
| `tabs`, `tmin`, `tmax` | Whole-value signed ordering |
| `trit.neg` | Whole-value negation, equivalent to negating every balanced digit |
| `trit.min/max/xor/cons/sum/mul/imp` | Per-digit balanced-ternary truth tables |
| `tshl.checked`, `tshr` | Checked multiplication by powers of three; balanced right shift with zero fill |
| `trol`, `tror` | Fixed-width rotation; nonnegative count reduced modulo width |
| `trit.extract`, `trit.insert` | Least-significant digit has index zero; bounds checked |

`BandedComparison` now works with either target. For example:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- emit-asm examples/triad/reaction-direction.triad --target REBEL6
```

The shared lowerings use add/subtract and branches, not binary bitwise operations.
The band difference may reach ±531440 for ti<12> operands; this fits both RV32I's
32-bit registers and native REBEL6's 24-trit registers. No ti<12> bound check is
applied to that internal difference. Arithmetic remains checked where TIR requires it.

Digit operations use bounded software loops. Balanced division extracts digits
with remainders -1, 0, or +1, rather than binary shifts or truncating signed division.
This implementation favors correctness over speed: extraction can take many machine
instructions for large magnitudes, and rotation-count reduction uses repeated
subtraction. Each TIR instruction still consumes exactly one TIR budget unit; the
finite internal lowering steps do not consume extra units. All input widths remain
bounded to 12 trits, including counts and indices.

The RV32I backend reserves two extra scratch registers when tritwise binary
operations occur, leaving 19 SSA/parallel-copy registers instead of 21. Native
REBEL6 uses two extended scratch registers and retains its 21-register allocation
limit. Both retain the 400-line assembly cap. Larger programs are rejected before
output; register allocation with spilling and larger branch layouts remain future work.

Ordinary integer multiply/divide/remainder, typed memory, and widths above 12 trits
remain unsupported by these assembly backends and produce explicit errors.
`trit.mul` is a per-digit logical operation, distinct from integer `tmul.checked`.

## Runtime status and verification

R2R returns status in `gp` and value in `a1`. Native REBEL6 uses `a2` and `a1`,
with its exit status also copied to `a0`. A trapped result is zero.

| Status | Meaning |
|---|---|
| 0 | Success |
| 1 | Checked overflow |
| 2 | TIR execution limit |
| 3 | Negative tolerance |
| 4 | Invalid range |
| 5 | Negative digit shift/rotation count |
| 6 | Digit index outside the value width |

Traps occur only on executed paths, after the instruction-budget check. Unit
checks compare emitted instruction semantics with the interpreter, including
exhaustive small-width tables and 12-trit extremes. `tools/backend/check_ternary.py`
checks both pinned R2R simulators and native assembly encoding/decoding. The native
instruction-semantics test harness is not an ISA simulator; actual native REBEL6
execution remains unverified. The retained report is
[ternary-backend-report.json](../tools/backend/ternary-backend-report.json).

## Apple Silicon

The appropriate native architecture for an Apple Silicon Mac is ARM64 with the
macOS ABI. A future TRIAD profile should describe both, for example
`@target(MacOS_ARM64);` (proposed, not implemented). This is a separate backend
from REBEL6 and RV32I. See Apple's [Apple silicon documentation](https://developer.apple.com/documentation/apple-silicon).
Until that backend exists, use `triad run` with an ARM64 .NET runtime for local
reference execution; assembly emitted for REBEL6/RV32I is cross-target output.
