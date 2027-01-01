# Compilation targets

Complex scalars run on the TIR interpreter and have NativeAOT lowering (see [CX5A](complex-cx5a-nativeaot.md) for the execution evidence and platform boundary). C11, RV32I and direct REBEL6 paths still reject complex operations. [CX5B2](complex-cx5b2-vm.md) enables raw complex instructions in explicitly selected expanded-v6 images, and [CX5B3](complex-cx5b3-compiler.md) lowers parameterless complex scalar source/TIR to that profile. Default/v5 VM compilation still rejects complex operations; guest complex output remains deferred. [CX6D](complex-cx6d-guest.md) enables raw protected complex array guest operations under v6 plus the existing identity runtime flag; [CX6E1](complex-cx6e1-source-tir.md) supports typed source/TIR complex arrays in the interpreter and NativeAOT route; [CX6E2](complex-cx6e2-compiler.md) connects source/TIR complex arrays to expanded-v6 with the existing identity compiler/runtime capability. [CX5B1](complex-cx5b1-alu.md) supplies a standalone digit-level complex ALU; hybrid TIR execution still uses the reference interpreter for complex operations. [CX6F](complex-cx6f-acceptance.md) records independent generated cross-backend verification and the actual NativeAOT platform gate.

A file can select one execution target before its function and algebra declarations:

```triad
@target(REBEL6);

func main() -> trit {
    return 103 <=> 100;
}
```

The exact, case-sensitive names are `REBEL6`, `RV32I`, and `MacOS_ARM64`. `RISCV` is not an alias:
this implementation supports a bounded RV32I input dialect for the existing R2R
toolchain, not every RISC-V profile or a general operating-system ABI.
`REBEL6` selects direct assembly for the pinned Workbench ISA. Native assembly
and encoding checks exist for the historical subset. R6B and [R6C1](../verification/r6c1/README.md)
exercise direct assembly in an experimental R2R build. Stock direct execution remains unverified.

## Current capability matrix

Conventional backend matrix retained from the December 10, 2026 source/test audit. The separate software research paths below are updated December 12, 2026. Status terms are deliberate: **Executed** means a corresponding
runtime/integration test ran; **Emitted only** means code was produced and
validated as assembly/encoding but not run; **Rejected** means the path diagnoses
the feature as unsupported; **Unverified** means no execution evidence exists.
Subsets in a cell are intentional; support on one path does not imply support on
another.

| Feature | TIR interpreter | MacOS_ARM64 C11 | MacOS_ARM64 NativeAOT | RV32I / R2R compatibility | Direct native REBEL6 |
|---|---|---|---|---|---|
| Scalars and control flow | **Executed**; source/TIR integer widths through `ti<256>`, bool, trit, and void | **Executed**; bool, trit, and integer widths through `ti<12>`; **Rejected** above `ti<12>` | **Executed**; integer widths through `ti<256>` and float-bearing programs within documented limits | **Executed**; basic scalar operations through `ti<19>`, software scalar operations through `ti<12>`; **Rejected** for wider operations/results; includes void returns | **Emitted only**; bool, trit, and `ti<1..12>` subset; **Rejected** above `ti<12>` |
| Typed buffers and source arrays | **Executed**; TIR buffers and documented source-array subset | **Executed** for typed TIR buffers of bool, trit, and `ti<1..12>`; **Rejected** source-array lowering | **Executed**; source arrays, text/float arrays, and documented TIR buffer subset | **Executed**; buffers and source arrays of bool, trit, and `ti<1..19>`; counts/indices through `ti<40>` | **Experimental** typed TIR allocation, length, load and store for bool, trit and `ti<1..12>`. [R6C2C](../verification/r6c2c/README.md) adds copy, source literals and iteration. Slices remain unsupported |
| Ternary floating point | **Executed** | **Rejected** | **Executed** | **Rejected** | **Rejected** |
| Complex scalars | **Executed** | **Rejected**; use NativeAOT | CX5A lowering; exported C# executed on .NET, native Apple Silicon evidence pending | **Rejected** | **Rejected** |
| Complex arrays | **Executed**; CX6E1 | **Rejected**; use NativeAOT | CX6E1 generated C# lowering; see platform verification boundary | **Rejected** | **Rejected** |
| Text and output | **Executed** | **Rejected** | **Executed** | **Rejected** | **Rejected** |
| Value structs and statically resolved protocols | **Executed** | **Emitted only** when lowered operations fit the C11 subset | **Executed** when lowered operations fit the NativeAOT route | **Executed** when lowered operations fit the shared scalar subset | **Emitted only** when lowered operations fit the native scalar subset |
| Machine execution status | **Executed** by definition | **Executed** on Apple Silicon | **Executed** on Apple Silicon | **Executed** through both pinned compatibility simulators when configured | **Unverified**; Workbench assembly/encoding checks are not execution |

Evidence: [MacOS C11 tests](../tests/TIR.Tests/MacOSArm64BackendTests.cs),
[MacOS typed-memory tests](../tests/TIR.Tests/MacOSArm64MemoryTests.cs),
[NativeAOT tests](../tests/TIR.Tests/NativeAotBackendTests.cs),
[float target tests](../tests/TIR.Tests/FloatTirTests.cs),
[RV32I/R2R tests](../tests/TIR.Tests/Rebel6Rv32CompatBackendTests.cs) and
[R2R backend tests](../tests/TIR.Tests/R2RBackendTests.cs), and
[struct tests](../tests/TIR.Tests/TriadStructTests.cs),
[protocol tests](../tests/TIR.Tests/TriadProtocolTests.cs), and
[native REBEL6 tests](../tests/TIR.Tests/NativeRebel6BackendTests.cs). The
RV32I-to-REBEL6 execution test requires `TRIAD_R2R_SIMULATOR`; a missing-tool
skip is not execution evidence. Native assembly evidence is summarized in
[`NATIVE-BACKEND.md`](../NATIVE-BACKEND.md).

Historical full Release validation (December 10 audit, not a fresh run on the current checkout): **807 TIR tests and 52
floating-point tests passed (859 total), with no failures or skips**, with
`TRIAD_R2R_SIMULATOR` set. `dotnet build TRIAD.slnx -c Release` completed with
zero warnings or errors. This snapshot includes uncommitted issue #6 RV32I
source-array changes at HEAD `1ad4c70`; it is not a claim about a clean commit
or universal backend parity.

## Separate software research execution paths

These are explicit tool entry points, not additional legal `@target` names. The hybrid runner is not a machine backend; the VM compiler rejects source target annotations rather than overriding them.

| Capability | Hybrid TIR ALU runner | TernaryVM |
|---|---|---|
| Execution | Validated TIR interpreter with selected digit-level arithmetic backends | Encoded 27-trit machine images from assembly or supported source/TIR |
| Integers | Digit-level arithmetic within ALU limits; other semantics use interpreter | Checked scalar bool/trit and supported `ti<1..27>` operations; bounded wide bookkeeping exceptions |
| Floating point | Digit-level float binary arithmetic with reference-format adapters | F27 (`tf<21,6>`) only; not arbitrary source formats |
| Text and buffers | Interpreter semantics; not a separate machine memory layout | UTF-9T text, documented scalar buffers and compact monitor operations; no general reference-containing buffers |
| Ownership and metadata | Interpreter memory model | Managed heap, compact references, optional packed allocator and associated instrumentation |
| Evidence | [ALU tests](../tests/TernaryAlu.Tests) | [VM tests](../tests/TernaryVm.Tests), [Phase 4E results](research-results.md) |

See [ALU contract](ternary-alu-contract.md), [VM contract](ternary-vm-contract.md), [compact text](ternary-vm-compact-text.md), [compact buffers](ternary-vm-compact-buffer.md) and [packed allocator integration](ternary-packed-allocator-vm.md) for the exact boundaries. Support in the interpreter or ALU does not guarantee VM lowering, and none of these paths proves physical ternary execution. The Phase 4E experiment does not revalidate the conventional backends or direct native REBEL6 execution.

```sh
dotnet run --project tools/TernaryAlu.Runner -c Release -- run examples/ternary-vm/float-thirds.triad
dotnet run --project tools/TernaryVm -c Release -- compile examples/ternary-vm/buffer-copy-stress.tir -o /tmp/triad-copy.tvm --compact-buffer --tir-budget 5000000
dotnet run --project tools/TernaryVm -c Release -- run /tmp/triad-copy.tvm --max-steps 30000000 --packed-allocator --profile
```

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
target or `--target REBEL6|RV32I|MacOS_ARM64`. Matching selections are accepted; conflicting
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
are not emitted. Native REBEL6 supports scalar bool, trit, and ti<1..12>; RV32I supports basic operations through ti<19>, with software scalar operations limited to ti<12>
and the instruction subset below. Selecting a target never silently substitutes an
approximate operation or suppresses an error. There is no mixed-target linking or
automatic fallback to another architecture.

### Isolated protected M1 research executable

[M1G-B2A](ternary-vm-m1g-b2a.md) introduces a separate
`tools/TernaryVm.M1` executable for encoded `TRIADVM 5` images with the
exact `profile M1` marker. [M2A](ternary-vm-m2a.md) adds an opt-in
`compile --m1` path for parameterless scalar TRIAD and TIR programs.
[M2B1](ternary-vm-m2b1.md) adds one local word buffer and an optional
independent copy in a straight-line program.
[M2B2](ternary-vm-m2b2.md) adds opt-in block-local buffer reclamation
with --m1 --last-use-reclamation. M1 runs the isolated private paged-memory model,
integer instructions, both existing scalar FLOAT formats, CopyWords and
[M1G-B2B](ternary-vm-m1g-b2b.md) eight reviewed owned-page and
reference-free word-object services, with checked budget and private-stack
protection. The earlier expanded-v5/v6 and legacy routes remain distinct.
The M1 processor uses exact host-reference arithmetic; digit-level
arithmetic remains an independent comparison, not a dependency or timing
model. Complex instructions in M1, guest graph layouts and ownership spills,
general managed M1 compiler lowering and a guest OS remain open. [M1H-A](ternary-vm-m1h-a.md) enforces local page quotas
on existing mappings and allocations. The kernel and scheduling harness
configure delegation. [M1H-B](ternary-vm-m1h-b.md) lets a scheduled
Supervisor assign quotas to its named targets. The standalone runner
admits a User and retains its default global limit.
[M1I-A](ternary-vm-m1i-a.md) lets the trusted multi-context kernel
share dedicated non-executable pages with per-mapping permissions.
[M1I-B](ternary-vm-m1i-b.md) exposes consent-based one-writer sharing
and sequence checks to guests over kernel-provisioned links.
[M1J-A](ternary-vm-m1j-a.md) adds isolated protected metadata codecs
and storage. [M1J-B](ternary-vm-m1j-b.md) adds optional live modeled
paging via `--metadata modeled` and word counters via `--profile-metadata`.
Host pages remain the default. [M1J-C1](ternary-vm-m1j-c1.md) extends
modeled mode to handle slots, descriptors, owner counts, pins and owning fields.
[M1J-C2](ternary-vm-m1j-c2.md) adds protected quota, delegation, shared
mapping and publication records with separate control and sequence counters.
[M1J-C3](ternary-vm-m1j-c3.md) adds execution counters for processor
state, service frames and stack reference tags.
[M1J-D](ternary-vm-m1j-d.md) measures execution separately from loading,
observation and validation in an isolated test harness.
[M1J-E](ternary-vm-m1j-e.md) publishes the M1 runner alone and with the
optional legacy runner in a sibling directory. The M1 launch stays direct.
[M1J-F](ternary-vm-m1j-f.md) adds delegated placement via SYS 13
selectors 4392 and 4393. The CLI runs one user context. Provisioning a
supervisor and a subordinate requires the kernel harness.

## Instruction coverage

All three targets support these operations for scalar widths up to 12 trits:

| TIR operation | Lowering / behavior |
|---|---|
| `const`, checked add/subtract/negate/convert | Register arithmetic with destination bounds checks |
| `tmul.checked`, `tdiv.checked`, `trem` | Checked integer product; quotient truncates toward zero; remainder has the dividend's sign; zero divisor traps |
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
finite internal lowering steps do not consume extra units. For these scalar
lowerings, input widths, counts, and digit indices remain bounded to 12 trits.
The separate RV32I buffer path supports counts and indices through `ti<40>`.

RV32I shares one emitter between target compilation and the compatibility harness,
with 20 reusable registers (18 when binary tritwise operations need extra scratch),
plus [bounded stack spilling](rv32-stack-spilling.md) under register pressure.
Native REBEL6 shares the allocator and parallel-copy scheduler, using 21 registers.
R6C1 adds bounded scalar stack spills to direct REBEL6. Native emission retains its 400-line cap; RV32I uses nearby conditional-branch stubs, a 64-block limit, and a 40,000-line
jump-reach cap.
See [RV32I consolidation](rv32-consolidation.md).

### String-array copies

The interpreter and NativeAOT C# emitter support `mem.deepcopy` on
`buf<string>`. Expanded v5 requires string services, ownership and managed
string arrays. It uses HSACOPY (3672) for shallow copies and HSADEEPCOPY
(3675) for deep copies. Neither operation needs the bulk mutation option.
Legacy VM, RV32I, R2R and native REBEL-6 reject managed deep copies.
The [D7E-4B2 identity profile](ternary-vm-v5-string-array-identity-compiler.md)
adds `mem.snapshot` (HIASNAPSHOT 3690, with an eager HSACOPY fallback).
The interpreter and NativeAOT also implement this operation eagerly;
pre-expanded VM, RV32I/R2R and native REBEL6 reject it.
The D7E-4E4E extension admits all registered primitive arrays in the same
opt-in source/TIR profile, including typed adaptive push and bulk push/pop.
The interpreter and NativeAOT use eager value snapshots; expanded-v5 uses
the protected HIA identity/COW services. This does not change default source
assignment or add array-identity support to C11, RV32I/R2R or direct native
REBEL6.

### RV32I array storage

The shared RV32I emitter supports `mem.alloc`, `mem.len`, `mem.load`, and
`mem.store` for `buf<bool>`, `buf<trit>`, and `buf<ti<N>>` where `1 <= N <= 19`.
It also lowers source-array `mem.copy`, `mem.concat`, and `mem.slice` operations,
so RV32I supports source arrays of those element types, including indexing,
count, push/pop, and snapshot iteration. `ti<1..40>` counts, indices, and
`mem.len` results use paired 32-bit stack words; other RV32I program results
remain limited to `ti<1..19>`. Memory and copying instructions consume one TIR
step each, matching the interpreter; their internal initialization/copy loops
do not consume extra steps. The backend uses a 65,536-byte stack-relative arena,
with default compile-time budgets of 6,384 cells and 10,000 allocations; their
sum must not exceed 16,384. Both `R2RBackend.Emit` and
`Rebel6Rv32CompatBackend.Emit/Compile` accept `maxCells` and `maxAllocations`.
Allocation, bounds, and `mem.len` overflow traps use statuses 8, 9, 10, and 1
respectively. See the [RV32I buffer contract](rv32-buffer-contract.md) for
layout, limits, and exact trap ordering.

For example, the following TIR round-trip is supported by RV32I:

```tir
func @buffer_roundtrip() -> trit {
  entry:
    %one: ti<12> = const 1
    %zero: ti<12> = const 0
    %value: trit = const -1
    %buffer: buf<trit> = mem.alloc %one
    mem.store %buffer, %zero, %value
    %result: trit = mem.load %buffer, %zero
    ret %result
}
```

See the source example [rv32-arrays.triad](../examples/triad/rv32-arrays.triad).
In contrast, `buf<tf<3,2>>`, `ti<41>` counts/indices, and unsupported wide
scalar operations are rejected by this RV32I subset before assembly is emitted.
[R6C2A/B](../verification/r6c2/README.md) supports standalone direct REBEL6
TIR buffers for bool, trit and ti<1..12>. [R6C2C](../verification/r6c2c/README.md) adds
mem.copy and a bounded subset of internal ti<40> indices. The source
frontend can emit literals, indexed updates and element iteration for this
subset. The default emitter still excludes general wide results and array growth.
[R6C2D](../verification/r6c2d/README.md) uses the legacy simulator RAM for
direct word transfers, with checked frame regions and a separate comparison mode.
[R6C3](../verification/r6c3/README.md) adds opt-in standalone dynamic arrays
via `--dynamic-arrays` for bool, trit and ti<1..12>. Named arrays can share
storage and explicit copies remain independent. The native heap reclaims
dead arrays, so capacity and exhaustion may differ from interpreter retention.

MacOS_ARM64 also supports typed buffers as described below. RV32I `ti<N>` return
values remain limited to widths through `ti<19>`; scalar widths above 12 trits
remain unsupported by direct native REBEL6 and MacOS_ARM64's C11 path.
`trit.mul` is a per-digit logical operation, distinct from integer `tmul.checked`.

## Checked scalar arithmetic

Both backends lower `*`, `/`, `%` and their compound assignments through existing
TIR `tmul.checked`, `tdiv.checked`, and `trem` instructions. They use software
add/subtract/branch sequences, requiring no RISC-V multiply/divide extension.

Multiplication accumulates doubled positive chunks and checks each chunk and sum
against the destination's maximum magnitude. An overflowing mathematical product
traps before a machine register could overflow; the intermediate is at most twice
the destination maximum. The final sign follows the operands. Zero and negative
operands retain ordinary integer behavior.

Division and remainder divide magnitudes using doubled divisor chunks. The quotient
truncates toward zero, and a nonzero remainder has the dividend's sign, with
`a = (a / b) * b + (a % b)`. For example, `-7 / 3` is `-2` and `-7 % 3` is `-1`.
Both operations trap on zero divisor. Balanced integers have symmetric bounds,
so minimum divided by -1 is representable. The quotient and remainder cannot
exceed the input magnitude for a valid nonzero divisor.

The chunk loops use only the four existing scratch registers and logarithmically
sized doubling runs, rather than one iteration per multiplier or quotient unit.
They preserve the one-step-per-TIR-instruction budget rule, including trap ordering
and untaken branches. The existing register and assembly-size caps still apply.

[scalar-arithmetic.triad](../examples/triad/scalar-arithmetic.triad) computes a
factorial in a loop, then divides and takes a remainder, returning `-3`:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/scalar-arithmetic.triad
dotnet run --project src/TRIAD.Cli -c Release -- emit-asm examples/triad/scalar-arithmetic.triad --target RV32I
```

## Runtime status and verification

The following register conventions apply to the research backends. R2R returns status in `gp` and value in `a1`. Native REBEL6 uses `a2` and `a1`,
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
| 7 | Division or remainder by zero |
| 8 | Invalid allocation size |
| 9 | Memory budget or arena exhausted |
| 10 | Buffer index out of bounds |

Traps occur only on executed paths, after the instruction-budget check. Unit
checks compare emitted instruction semantics with the interpreter, including
exhaustive small-width tables and 12-trit extremes. `tools/backend/check_ternary.py`
checks both pinned R2R simulators and native assembly encoding/decoding. The native
instruction-semantics test harness is not an ISA simulator; actual native REBEL6
execution remains unverified. The retained report is
[ternary-backend-report.json](../tools/backend/ternary-backend-report.json).

## Apple Silicon

`@target(MacOS_ARM64);` is implemented. It targets ARM64 macOS 11 or later through
Apple Clang/LLVM and links an actual Mach-O executable using the macOS C runtime.
The current path is **TRIAD → validated TIR → generated C11 → LLVM → ARM64**.
Generated C is an inspectable intermediate, not an interpreter or source-language
translation that bypasses TIR validation. Each SSA definition is mapped to a local;
edge arguments are captured before block parameters are assigned. LLVM constructs
its own SSA, allocates registers, and lays out branches. No .NET runtime is needed
to execute the resulting binary.

Build and run the included source from the repository directory:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- build examples/triad/target-macos-arm64.triad -o ./reaction-direction
./reaction-direction
```

Expected output: `1 : trit`. A portable file can choose the target at build time:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- build examples/triad/reaction-direction.triad --target MacOS_ARM64 -o ./reaction-direction
```

The output directory must exist. A successful build replaces the requested output;
a failed compilation leaves an existing output untouched. The CLI rejects using
the source path as the executable path. Paths with spaces are passed as separate
process arguments without shell interpolation. `build` currently supports only
MacOS_ARM64. Assembly-only emission for the research targets remains available.

Inspect the intermediate forms:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- emit-c examples/triad/target-macos-arm64.triad > reaction.c
dotnet run --project src/TRIAD.Cli -c Release -- emit-llvm examples/triad/target-macos-arm64.triad > reaction.ll
dotnet run --project src/TRIAD.Cli -c Release -- emit-asm examples/triad/target-macos-arm64.triad > reaction.s
xcrun clang -target arm64-apple-macos11 reaction.ll -o reaction-from-llvm
./reaction-from-llvm
```

The C, LLVM, and assembly outputs each include the executable's entry point and
scalar helpers. `emit-c` and `emit-llvm` imply MacOS_ARM64 and reject a conflicting
source or command-line target. Compilation uses the installed `/usr/bin/xcrun clang`,
with `-std=c11 -O2 -target arm64-apple-macos11`. Xcode or Command Line Tools is
required for build/LLVM/assembly emission. Source validation and C emission do not
launch Clang and can run without that toolchain. Clang has a 60-second timeout.

The Clang scalar subset is bool, trit and ti<1..12>, with typed buffers of those
elements. Source arrays/output and larger integer widths remain
unsupported on this path. Float-bearing and source array/output programs use the separate NativeAOT path
described below. All values and
intermediates use signed 64-bit arithmetic, whose range safely covers products
and temporary shifts of the admitted types. Explicit checks preserve narrower
TIR bounds and catch zero divisors before C division. The budget is embedded at
build time (optional positional `max-steps`), with one unit per executed TIR
instruction or terminator, excluding internal helper steps. The ARM64 budget
accepts positive 32-bit integers. `run` continues to use the reference interpreter;
run the built executable directly for native execution.

A successful executable prints `<value> : <type>` (bool as `true`/`false`) and exits
0. Runtime traps print a diagnostic to stderr and return the status in the table
above (1–7). This differs from the `triad run` CLI, which maps runtime traps to exit
code 1. Generated C also exposes `int triad_run(int64_t *out)`; define
`TRIAD_NO_MAIN` when compiling C to omit the CLI entry point. It sets `*out` to zero
on traps and returns the same status. This is a small scalar host interface, not
a general source-language foreign-function interface.

The native integration tests execute a scalar corpus at `-O0` and `-O2`, compare
against the interpreter, and link emitted LLVM and assembly back into executables.
`tools/backend/check_macos.py` additionally checks source examples, runtime diagnostics,
architecture, and CLI conflicts. See the retained
[macOS ARM64 report](../tools/backend/macos-arm64-report.json).
Actual ARM64 execution has been verified; native REBEL6 execution remains unverified.

## Native typed memory

MacOS_ARM64 supports TIR `mem.alloc`, `mem.len`, `mem.load`, and `mem.store`.
Buffers hold bool, numerical trit, or ti<1..12> elements. Their handle is a typed
native pointer internally; TIR cannot fabricate one or convert it to an integer.
Static validation enforces element types, dominance, and branch argument types.

Allocations are zero-initialized and distinct, including empty allocations.
`tselect3` and block parameters preserve aliasing. All edge arguments are captured
before assigning parameters, including pointer swaps on self-edges. Repeated visits
to an allocation instruction create fresh buffers; all allocations remain live
until the run ends. Each `triad_run` owns a fresh heap and frees it on success,
bounds errors, overflow, budget traps, and allocation failure. No manual free or
pointer arithmetic is exposed to TIR.

Negative counts, negative indices, and indices at or beyond the length trap.
`mem.len` checks that the result fits its declared integer width. Loads/stores and
allocation/length operations each consume one TIR instruction step. Budget checking
precedes operation-specific checks, matching interpreter error order. Every admitted
count is at most 265720, so host array-size narrowing cannot truncate it.

Default budgets match the interpreter: 1,000,000 scalar cells and 10,000 allocations.
They are cumulative for the run; empty allocations consume the allocation budget.
Use `--max-cells N` and `--max-allocations N` for the interpreter or native ARM64
emission/build. Limits are nonnegative 64-bit integers and are embedded in the
native program. The corresponding backend API parameters have the same defaults.
The logical cell budget counts elements, not allocated bytes or allocator overhead.

Build the existing ternary search tree example directly from TIR:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/tree-lookup.tir --tir
dotnet run --project src/TRIAD.Cli -c Release -- build examples/tree-lookup.tir --tir --target MacOS_ARM64 -o ./tree-lookup
./tree-lookup
```

Both executions return `22 : ti<12>`. `--tir` explicitly selects the TIR parser;
without it the CLI expects TRIAD source. It also works with `check`, `emit-c`,
`emit-llvm`, and the other emission commands. This enables native buffer programs
alongside source arrays. Text values use NativeAOT.

Additional native ARM64 exit statuses:

| Status | Meaning |
|---|---|
| 8 | Negative allocation size |
| 9 | Cell or allocation budget exceeded |
| 10 | Buffer index out of bounds |
| 11 | Host allocator failed |

Status 11 describes actual host exhaustion, distinct from deterministic TIR budgets;
the interpreter can likewise fail due to host memory exhaustion. Trap outputs are
zero, and the standalone executable prints its diagnostic to stderr. REBEL6/RV32I
still reject buffers instead of pretending to support them.

Native tests compare aliases, empty buffers, repeated allocations, cumulative
budgets, narrowed lengths, loads/stores, and the tree lookup against the interpreter.
They run under AddressSanitizer and UndefinedBehaviorSanitizer and invoke each
compiled program repeatedly to check fresh-run behavior.


## Native ternary floats

`MacOS_ARM64` now supports float-bearing programs through NativeAOT. The backend
lowers the validated SSA graph to C# locals, labels, and direct branches; parallel
edge argument capture preserves loop/block-parameter semantics. The emitted
program calls the same exact arithmetic primitives as the reference interpreter,
with no TIR parser, value dictionary, or instruction-dispatch loop at runtime.
.NET NativeAOT compiles this program and its BigInteger runtime to ARM64 machine
code. The standalone executable does not require a .NET installation.

```sh
dotnet run --project src/TRIAD.Cli -c Release -- build examples/triad/float-thirds.triad --target MacOS_ARM64 -o ./float-thirds
./float-thirds
dotnet run --project src/TRIAD.Cli -c Release -- build examples/triad/float-conversions.triad --target MacOS_ARM64 -o ./float-conversions
./float-conversions
dotnet run --project src/TRIAD.Cli -c Release -- emit-csharp examples/triad/float-thirds.triad
```

The examples return `1 : tf<18,9>` and `6 : ti<12>`. `@target(MacOS_ARM64);` can
replace the command-line target. The same build path accepts float TIR with
`--tir`. The build chooses NativeAOT when the validated program contains floats, text, buffer
copy/concat/slice operations, or print;
integer-only programs without these operations retain the existing C11/Clang backend and its width limits.
The NativeAOT path supports TIR float formats P=2..256, E=2..9, the integer types
through ti<256>, all existing scalar operations, and integer/bool/float typed buffers. Float-buffer allocations select this path
even without any float arithmetic or float return value.

Build prerequisites: an ARM64 .NET 10 SDK on macOS, Apple Xcode Command Line Tools,
and the SDK's NativeAOT compiler packages. The first build may restore packages
from configured NuGet sources. Compilation has a 300-second timeout and stages
its output beside the destination, publishing only after success. Compiler errors
leave an existing destination intact. Run-time instructions and memory budgets
are embedded at build time and match the interpreter. BigInteger helper work is
not separately charged. The executable includes an AOT runtime/garbage collector;
this prioritizes correctness over code size or float performance.

Native exit statuses 1–11 retain their meanings; status **12** means conversion
of NaN/infinity to an integer. The exact-rational output format also matches the
interpreter. There is no signed zero, NaN payload, or binary-double substitution.
REBEL6/RV32I still reject floats; their float ISA compatibility is not established.

`emit-csharp` shows the generated program and implies MacOS_ARM64. Its runtime
helpers are required to compile that source. The C# API
`NativeAotBackend.WriteProject(validated, directory, ...)` exports a complete
standalone project with embedded runtime sources, independent of the TRIAD source
tree; use a new output directory. Compile the exported `Native.csproj` with
`dotnet publish -c Release`. `EmitCSharp` and project export require no native
toolchain. Existing `emit-c`, `emit-llvm`, and `emit-asm` are Clang-path commands and
explicitly reject float programs with a diagnostic pointing to `build` and
`emit-csharp`; NativeAOT machine-code disassembly is not exposed as a CLI stage.

NativeAOT integration tests compile a combined corpus of 503 cases and execute each case twice,
comparing results/traps with the interpreter. They cover all four float operations
and both tie policies, NaN/infinities, classification, conversions, wide integers,
subnormal/extreme literals, SSA loops and merges, typed memory, instruction/memory
budgets, and the valid checked-in TIR examples. These validate lowering and runtime
integration; the independent arithmetic oracle remains in `TRIAD.Float.Tests`.
NativeAOT tests run only on ARM64 macOS and may restore the SDK's compiler packages.


Source arrays and `print` also select NativeAOT, even with integer-only values.
The native regression corpus compares printed output as well as results and traps,
including copy independence, concatenation, scalar/bulk pops, snapshot iteration,
array-valued calls, and budget failures. See [array build commands](arrays.md#implementation-and-native-execution).


`char`, `string`, and buffers of text values also use NativeAOT. Unicode scalar
validation and output behavior match the interpreter. Text does not use the
integer C11 representation. See [text types and native commands](text.md).

## Experimental REBEL6 Float27 extension

[R6D](../verification/r6d/README.md) adds opt-in `emit-native --float27`
for the standalone direct driver. This extends the default scalar coverage
only in this profile. It uses two words per tf<18,9> and supports software
arithmetic and predicates. See R6E and R6F below for complex values and arrays.

## Experimental REBEL6 complex extension

[R6E](../verification/r6e/README.md) extends R6D with internal complex values,
arithmetic, equality and projections using `emit-native --float27`.
R6F extends the return convention and array support.

## Experimental REBEL6 multiword arrays and complex returns

[R6F](../verification/r6f/README.md) returns a complex value in a1 and a3
(real), a4 and a5 (imaginary), with status in a2. Use `--float27` alone
for scalar complex programs and add `--dynamic-arrays` for arrays of
Float27 and complex values. The 6384-word bank is shared by all live
payloads. The precision-oriented aliases floatp and complexp remain unsupported.

## Experimental Float27 arithmetic optimization

[R6G1+G2](../verification/r6g/README.md) adds the optional
`--optimize-float27` switch to standalone `emit-native --float27` (also
compatible with `--dynamic-arrays`). It changes only arithmetic lowering;
the R6F default remains available for reference replay. No new ABI,
floating-point widths, target operations or hardware performance claims.
