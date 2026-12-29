# Ternary CPU VM contract

Status: implemented headless VM, with cumulative version-1, version-2 F27 and version-3 field-routing image contracts. The original v0.1 envelope and dated validation snapshots below are retained as historical milestones. The current extension index at the end governs later functionality. The GUI and physical hardware remain deferred; no TRIAD language semantics are changed.

## Purpose and boundary

The VM is a deterministic, instruction-stepped educational computer. It is
separate from `TirInterpreter` and `TernaryAlu.Runner`: the VM fetches and
decodes its own instruction words, while the existing balanced-ternary ALU is
reused as its arithmetic unit. `TernaryAlu.Runner` remains a hybrid TIR
execution tool and an oracle/integration reference; it is not the CPU.

Both hand-written assembly and a TRIAD compiler backend must produce the same
encoded VM program format. The intended compiler path is:

```text
TRIAD source -> frontend -> validated TIR -> VM backend -> encoded image
                                                    -> loader -> VM
assembly source -----------------> assembler ------/
```

The VM adds a backend and a machine model. It does not change TRIAD source or
TIR semantics, imply native REBEL6 execution, or make ALU algorithm counters
into clock cycles.

## Selected v0.1 envelope

These are the user-selected design constraints:

- Architectural data word: 27 balanced trits, with signed range
  `[-(3^27 - 1)/2, +(3^27 - 1)/2]`.
- Instruction representation: encoded 27-trit machine words.
- Integer overflow: trap; no silent wraparound.
- RAM: 4,096 word-addressed words.
- System scope: one loaded program under a single-program monitor/shell.
  Multitasking and a filesystem are out of scope for v0.1.
- GUI: a debugger with run/step/pause, register and memory inspection, and a
  terminal. A graphical framebuffer is deferred.
- Program inputs: hand-written assembly and code emitted by a TRIAD compiler
  backend.
- Register file: nine writable GPRs, `r0` through `r8`; there is no hardwired
  zero register. PC, SP, and machine status are separate state. Comparisons
  write a numerical trit result to a GPR.
- Memory layout: unified RAM; program images load at low addresses and the
  stack grows down from the high end.
- Monitor calls: signed-decimal input, signed-decimal output, and program exit.
- TRIAD backend: scalar `bool`, `trit`, and `ti<1..27>` arithmetic/control
  flow; no source-level I/O or aggregate types in v0.1.

The assembly language is a human-editable input to the assembler. The loader
executes encoded 27-trit words, not assembly text. The assembly grammar,
image container, and instruction fields are specified below.

## Execution model

The VM has one core and executes one instruction atomically per step. The first
version is instruction-stepped, not cycle-accurate: it models no pipeline,
cache, physical timing, or energy. A deterministic machine-step budget bounds
execution. GUI stepping advances exactly one successfully fetched instruction;
run mode repeatedly steps until halt, trap, or budget exhaustion.

An instruction fetch reads the word at the program counter (PC), decodes it,
and either updates VM state or reports a defined trap. RAM is unified and
word-addressed with addresses `0..4095`. The model permits stores to
loaded code; memory protection and privilege separation are deferred. The PC
and load/store addresses are word addresses. Fetching outside the loaded image
or an out-of-range load/store traps; addresses do not wrap.

Every Step attempt consumes one machine step, including an invalid-PC fetch
or an instruction that traps. Calling Step on a terminal machine does nothing. The step limit is checked before the next fetch. A
successful non-branch instruction advances PC by one word; a branch sets PC to
the address after itself plus its signed offset. `HALT` leaves PC at the halt
word. A trap leaves PC at the faulting word.

At reset, GPRs are zero, RAM is zero-filled, the PC is set to the image entry,
and SP is initialized to 4096. The monitor is host-side and outside guest RAM.
An image occupies `0..imageEnd-1`; stack allocation must not cross `imageEnd`.
The monitor handles one program at a time and provides synchronous console I/O
and exit. It provides no process isolation or privilege separation.

## Machine state

The architectural state is:

- nine writable 27-trit GPRs, `r0` through `r8`;
- a 27-trit PC and SP, interpreted as word addresses;
- a halt/trap status and faulting PC for the GUI and test harness;
- 4,096 RAM words, each 27 trits;
- a machine-step count and a per-Run invocation machine-step limit.

The two-trit register selector maps balanced values -4 through +4 to `r0`
through `r8` by adding 4. There is no hidden condition-code register:
`CMP rd, ra, rb` writes -1, 0, or +1 to `rd`, and branch instructions inspect a
GPR's sign or zero value.

Booleans remain encoded as `0` or `+1`; numerical trits remain `-1`, `0`, or
`+1`. The compiler and validator preserve the distinction even though both
are held in machine words. The VM does not add implicit source conversions.

## Program image and loading

The v0.1 image is a line-oriented text container so encoded words remain easy
to inspect and version. Its exact header is:

```text
TRIADVM 1
entry 0
words <count>
```

Each following code line contains exactly 27 characters from `-`, `0`, and
`+`. The loader accepts versions 1 and 2, preserves the version, requires the entry to be inside the
image, rejects images larger than RAM, loads words beginning at address 0, and
zero-fills the rest of RAM. There is no separate static-data segment in v0.1.

All image words are single-word instructions. Large constants are expanded by
the assembler or compiler backend, so the loader needs no instruction-boundary
bitmap and PC-relative branches always target instruction words. A branch
outside `0..imageEnd-1` traps. The monitor retains the original image boundary
to prevent stack allocation from colliding with loaded code.

The human-readable assembly grammar is a separate input format. It supports
one instruction per line, optional `label:` prefixes, case-insensitive
mnemonics/registers, comma or whitespace-separated operands, and `;` comments.
Labels start with an ASCII letter or underscore and continue with ASCII
letters, digits, or underscores. Decimal constants have an optional sign and
decimal digits. Branch operands may be a label or a signed PC-relative offset.
`LI` accepts any signed `ti<27>` decimal constant and expands when it does not
fit its 22-trit immediate. The assembler resolves labels after accounting for
that expansion. The compiler backend must use the same encoder and image
writer.

The headless CLI exposes:

```text
dotnet run --project tools/TernaryVm/TernaryVm.csproj -c Release -- assemble <source.asm> -o <program.tvm>
dotnet run --project tools/TernaryVm/TernaryVm.csproj -c Release -- run <program.tvm> [--max-steps <positive-integer>]
```

The run command defaults to 100,000 machine instructions per invocation.
Reaching the limit leaves the machine resumable through the core API and
reports `VmInstructionLimit` from the CLI. For a runnable example:

```text
dotnet run --project tools/TernaryVm/TernaryVm.csproj -c Release -- assemble examples/ternary-vm/sum-countdown.asm -o /tmp/sum-countdown.tvm
dotnet run --project tools/TernaryVm/TernaryVm.csproj -c Release -- run /tmp/sum-countdown.tvm
```

## Instruction encoding

Each instruction occupies exactly one 27-trit word. Its three-trit opcode is
decoded as a balanced value in -13 through +13; adding 13 gives the opcode ID.
Opcode ID 13 (the all-zero opcode field) is invalid, so zero-filled RAM cannot
accidentally execute as a valid instruction. ID 0 is reserved; ID 26 is invalid
in version 1 and selects the F27 extension in version 2.

The two-trit register selector uses all nine balanced values from -4 through
+4, mapped to `r0` through `r8`. Instruction formats are selected by opcode:

| Format | Fields, most-significant to least-significant trit |
|---|---|
| `O` | opcode (3), reserved zero (24) |
| `R` | opcode (3), destination (2), source (2), reserved zero (20) |
| `RRR` | opcode (3), destination (2), source A (2), source B (2), reserved zero (18) |
| `RI` | opcode (3), destination (2), signed immediate (22) |
| `RRI` | opcode (3), destination (2), source/base (2), signed immediate (20) |
| `B` | opcode (3), signed PC-relative offset (24) |
| `BR` | opcode (3), tested register (2), signed PC-relative offset (22) |
| `SP-I` | opcode (3), signed stack adjustment (24) |
| `SP-RI` | opcode (3), register (2), signed SP-relative offset (22) |
| `SYS` | opcode (3), service ID low (2), v2 extension high (1), reserved zero (21); v1 reserves all 22 trailing trits |
| `CHK` | opcode (3), tested register (2), width (22) |

Reserved fields must be zero. Signed immediates use balanced ternary. Branch
offsets are in instruction words relative to the next PC. Effective addresses
are word addresses. The assembler resolves labels after expanding pseudo
instructions, and the loader rejects branch targets outside the image.

`LI` loads a signed 22-trit immediate. The assembly pseudo-instruction `LI`
accepts any `ti<27>` value: values outside that immediate range expand into
single-word `LI`, `MUL3`, and `ADDI` instructions using the value's balanced
digits. The expansion keeps intermediate values in range. There are no
multiword instructions or literal extension words.

## Initial instruction set

The opcode IDs and formats below are the v0.1 set. Unused IDs remain
reserved and trap rather than acting as no-ops.

| ID | Mnemonic | Format | Semantics |
|---:|---|---|---|
| 1 | `HALT` | `O` | Stop normally; `r0` is the program result |
| 2 | `LI` | `RI` | Load signed 22-trit immediate |
| 3 | `MOV` | `R` | Copy source to destination |
| 4 | `ADD` | `RRR` | Checked 27-trit addition |
| 5 | `ADDI` | `RRI` | Checked add of signed 20-trit immediate |
| 6 | `SUB` | `RRR` | Checked 27-trit subtraction |
| 7 | `NEG` | `R` | Checked 27-trit negation |
| 8 | `MUL` | `RRR` | Checked 27-trit multiplication |
| 9 | `DIV` | `RRR` | Truncate toward zero; trap on zero divisor |
| 10 | `REM` | `RRR` | Dividend-signed remainder; trap on zero divisor |
| 11 | `MUL3` | `R` | Checked multiplication by 3 |
| 12 | `CMP` | `RRR` | Write numerical trit -1, 0, or +1 |
| 14 | `BR` | `B` | Unconditional PC-relative branch |
| 15 | `BRZ` | `BR` | Branch if tested GPR is zero |
| 16 | `BRN` | `BR` | Branch if tested GPR is negative |
| 17 | `BRP` | `BR` | Branch if tested GPR is positive |
| 18 | `LD` | `RRI` | Load word from base GPR plus signed offset |
| 19 | `ST` | `RRI` | Store word to base GPR plus signed offset |
| 20 | `CHK` | `CHK` | Trap unless value fits signed `ti<width>` range |
| 21 | `ADJSP` | `SP-I` | Adjust SP with checked stack bounds |
| 22 | `LDSP` | `SP-RI` | Load from SP plus signed offset |
| 23 | `STSP` | `SP-RI` | Store to SP plus signed offset |
| 24 | `SYS` | `SYS` | Invoke monitor service |
| 25 | `TRAP` | `B` | Raise the specified VM trap code |

`LD`/`ST` can access any in-range RAM word; v0.1 has no read-only code
protection. `LDSP`/`STSP` must address an allocated stack word between the
current SP and 4095. `ADJSP` may not move SP above 4096 or below `imageEnd`.
The monitor is not mapped into RAM.

Opcode 13 is invalid in versions 1 and 2; version 3 assigns it to the [trit-field extension](ternary-vm-trit-fields.md). Opcode ID 0 is reserved; ID 26 requires version 2 or later. Reserved fields
and selectors outside their format trap as `InvalidEncoding`. `TRAP 1` raises
`ExplicitTrap`; `TRAP 2` raises `TirInstructionLimit`. Buffer traps 10–13
are defined in [the checked buffer contract](ternary-vm-buffers.md); other trap codes are
invalid encodings. An instruction that traps does not update its destination
register or PC; the reported PC is the faulting instruction.

## Arithmetic and TRIAD compatibility

The integer arithmetic unit delegates digit-level operations to
`tools/TernaryAlu`, not host integer arithmetic. A 27-trit machine operation
traps if its exact result is outside the 27-trit signed range. Division uses
the ALU contract's truncation-toward-zero rule and traps on a zero divisor.
Comparisons preserve the distinction between numerical trit and Boolean.

The selected TRIAD backend subset is `bool`, `trit`, and `ti<N>` for
`1 <= N <= 27`, scalar integer arithmetic/comparison, branches, and loops.
Floats, arrays, text, structs, and other features are deferred from v0.1.
Unsupported validated TIR must be rejected with a clear diagnostic, not
silently approximated.

TRIAD checked arithmetic applies the declared `ti<N>` width, which may be
narrower than the VM word. The backend must emit a range check or use an
equivalent specified instruction so that narrower-width overflow traps match
the TIR interpreter. `CHK rd, N` is the specified mechanism: it traps with
`ArithmeticOverflow` unless `rd` is in the signed range of `ti<N>`. The
backend emits it after operations whose TIR result type has `N < 27`; it also
uses `CHK` at any other point required to preserve TIR conversion semantics.
The VM must not silently widen `ti<N>` arithmetic to `ti<27>`.

The compiler emits a machine-step sequence for each validated TIR instruction
and terminator. To preserve the TIR interpreter's separate instruction budget,
compiler-generated programs reserve `r8` as a TIR budget counter and insert a
check/decrement before each TIR instruction and terminator. Exhaustion raises
`TirInstructionLimit`. The VM's host-configured machine-step budget remains a
separate safety limit and counts every encoded instruction, including compiler
generated checks. Hand-written assembly is subject only to the VM
machine-step budget. Since the budget counter is a 27-trit value, the backend
rejects TIR instruction limits greater than the positive 27-trit maximum.
The first backend uses a conservative spill-every-value strategy: one permanent
stack word per SSA definition (including block parameters), plus staging words
equal to the maximum block-parameter count. It reloads operands into r0/r1 and
stores results from r0; r2–r7 remain available for future allocation improvements.
r8 is never allocated to TIR values. Outgoing arguments are all staged before
any incoming parameter is overwritten, preserving swaps, repeated sources, and
cycles on backedges. Slots are reused on each dynamic visit to their static
definition, rather than allocating new stack words in loops.

The frame is allocated once before entry and released on every normal scalar
or void return. Terminal traps retain the frame and faulting PC for inspection;
they do not unwind or resume. Machine-budget stops also retain the frame, but
can resume. Image words plus stack words must fit 4,096 words: the backend
checks the actual expanded image size before returning an artifact. The
assembler's 4,096-word image limit alone is insufficient for compiled programs.

The lowerings support scalar constants, arithmetic, conversions
between supported scalar types when explicitly present in validated TIR,
three-way and Boolean comparisons, conditional branches, switches, loops,
block parameters, and scalar returns. Functions must already be lowered to
the validated TIR subset; the VM has no `CALL`/`RET` instructions in v0.1.
The main function's return value is placed in `r0`; a void return places zero
there. The monitor reports `r0` on normal `HALT`.

The version-1 instruction set has no floats. Version 2 now executes the F27
extension specified below. The scalar TRIAD-to-VM compiler now lowers the
F27 subset described below.

## Traps, monitor, and terminal

Normal `HALT` is distinct from a trap. Terminal trap categories are:

| Status | Meaning |
|---|---|
| `InvalidOpcode` | Reserved or unassigned opcode |
| `InvalidEncoding` | Nonzero reserved field or invalid operand selector |
| `InvalidProgramCounter` | Fetch or branch outside the loaded image |
| `ArithmeticOverflow` | 27-trit result overflow or failed `CHK` |
| `DivideByZero` | `DIV` or `REM` has a zero divisor |
| `MemoryBounds` | Load/store address is outside RAM |
| `StackBounds` | Stack adjustment/allocation crosses image or RAM bounds |
| `InvalidSystemCall` | Unknown monitor service |
| `MonitorIoError` | Host terminal input/output failure |
| `TirInstructionLimit` | Compiler-inserted TIR budget exhausted |
| `ExplicitTrap` | Executed `TRAP` instruction |

Instruction decoding and operand validation happen before execution. Memory
addresses are checked before loads or stores. A divide-by-zero trap happens
before any destination write. Trap state retains the faulting PC and does not
retire the trapping instruction. The machine-step limit is checked before
fetching the next instruction; reaching it returns the **stop reason**
`VmInstructionLimit`, not a terminal trap. Snapshot.Trap remains null and the
PC/SP/registers/RAM remain resumable. Each Run(n) permits up to n additional
attempts; MachineSteps is cumulative. Step has no implicit per-call budget.
A halt or trap on the last permitted attempt takes precedence over budget stop.
TIR-budget exhaustion is produced by compiled code at the corresponding TIR
instruction boundary. Invalid decimal input is a syscall result, not a VM
trap.

The v0.1 monitor calls use `SYS` service IDs 1, 2, and 3; version 2 additionally supports services 4–6:

| Service | Inputs | Outputs |
|---|---|---|
| `READ_DECIMAL` (1) | None | `r0` value on success; `r1` status |
| `WRITE_DECIMAL` (2) | Signed value in `r0` | `r1` status |
| `EXIT` (3) | Exit code in `r0` | Stops the program with that code |
| `WRITE_F27` (4, image v2) | Canonical Float27 word in `r0` | `r1=0` on success |
| `WRITE_BOOL` (5, image v2) | Canonical bool in `r0` (0 or 1) | `r1=0` on success |
| `WRITE_BUFFER` (6, image v2) | Descriptor address `r0`, expected element tag `r2`, exclusive heap end `r3` | `r1=0` on success |

For `READ_DECIMAL`, the monitor reads one line. A valid input is an optional
sign followed by decimal digits, with no other characters; `r1=0` means
success, `r1=1` means end-of-input, and `r1=2` means malformed or out-of-range
input. On EOF or invalid input, `r0` is unchanged. For `WRITE_DECIMAL`, `r1=0`
means success; the monitor writes the signed base-10 value in `r0` followed by
a line terminator. Host I/O failure traps with `MonitorIoError`. Calls are
synchronous and preserve terminal order.

`EXIT` stops the program and returns the signed exit code in `r0`. The monitor
loads one image, starts it, reports halt/trap status, and returns to the
monitor. It provides no filesystem, process scheduler, virtual memory,
interrupts, privilege separation, or graphical framebuffer.

The GUI observes machine state and issues run, pause, and single-step
requests. It must not change machine semantics. TRIAD source-level I/O is not
part of the v0.1 compiler subset; compiled programs return a scalar result,
while assembly programs can use the monitor calls. The GUI toolkit is deferred
until the headless VM API is stable.

## Validation requirements

Before calling the VM usable, tests should establish:

- balanced-trit instruction encode/decode round trips, including malformed
  opcodes and operands;
- deterministic fetch, PC update, branches, halt, and instruction-budget
  behavior;
- checked arithmetic, narrow `ti<N>` overflow, division by zero, and memory
  bounds traps;
- monitor input/output/exit behavior and GUI-independent state snapshots;
- differential result and trap agreement with `TirInterpreter` for every
  supported compiler-lowered TIR operation;
- generated assembly reassembles to the same encoded image, and equivalent
  handwritten/compiled programs agree on results (instruction counts may differ).

Report VM instruction counts separately from ALU algorithm-step counters.
Neither establishes wall-clock timing, physical cycles, switching, energy, or
native hardware execution.

## Decisions and review gate

The headless implementation follows the specified compact 27-trit instruction
words, nine GPRs, unified RAM with a descending checked stack, checked integer
operations, line-oriented image format, writable code, opcode assignments,
trap/status behavior, and decimal monitor ABI. The scalar TRIAD backend uses the same assembler, codec, and loader. It provides
no source-level I/O. The desktop GUI remains deferred.

When extending the TRIAD backend, verify that the opcode set covers every
operation in the chosen validated-TIR subset and that the assembler, compiler
backend, and loader agree on the same encodings. If a capability cannot be
implemented without changing TRIAD behavior, reject it with a diagnostic and
revise this contract before adding support. This VM contract does not change
TRIAD language semantics or claim native hardware execution.


## Implemented scalar backend contract

The adapter lives in tools/TernaryVm.Backend. VM core and ALU remain independent
of TIR; the adapter references both. TernaryVmBackend.Compile accepts raw TIR
(validated first) or ValidatedProgram and returns assembly, an encoded image,
and the frame word count. Compilation never runs the interpreter.

The complete accepted instruction set is:

| TIR record | Lowering |
|---|---|
| ConstOp | LI (expanded by the assembler), then store |
| AddOp / SubOp / MulOp / DivOp / RemOp | corresponding ALU instruction, then CHK at declared width |
| NegOp | NEG and CHK |
| ConvertOp | value-preserving load and CHK at destination width |
| Cmp3Op | CMP, producing numerical trit |
| PrintOp (ti or trit) | LDSP r0, operand slot; SYS 2; no result slot |
| PrintOp (tf<21,6>) | LDSP r0, operand slot; SYS 4; no result slot |
| Select3Op | sign branches selecting already-computed operands |
| Branch / Switch3 | staged simultaneous block arguments and BR/sign branches |
| Return / ReturnVoid | result in r0 (zero for void), release frame, HALT |

Scalar parameters and results are bool, numerical trit, ti<1..27>,
or tf<21,6>, with the bounded ti<40> bookkeeping exception described below. Float operation lowering is specified in the F27 compiler section below.
Bool/trit identity and legal conversions are checked by TIR validation; CHK is
a numerical range check, not a source type conversion. Source Boolean
comparisons and short-circuit operators are accepted when lowered to this set.
Lazy source selection remains CFG-based; eager TIR selection does not evaluate
unselected source expressions.

All other TIR instructions are rejected, including enum membership checks,
tolerance bands, ranges, tritwise/digit operations, buffer concat/slice, text,
and float formats other than tf<21,6>. Source structs/methods have no special machine representation:
only code that the existing frontend fully flattens/inlines into the accepted
scalar TIR subset can pass. This is not general aggregate or runtime-call support.
No new @target spelling is introduced; this dedicated CLI requires unannotated
source and rejects existing target annotations rather than overriding them.

```sh
dotnet run --project tools/TernaryVm -c Release -- compile examples/ternary-vm/sum-countdown.triad -o /tmp/sum.tvm --tir-max-steps 1000
dotnet run --project tools/TernaryVm -c Release -- run /tmp/sum.tvm --max-steps 10000
```

compile also accepts a .tir input. The output uses TRIADVM 1, exactly like
assemble. TIR and machine limits both default to 100,000; they are independent,
so machine execution may need a larger limit for compiled code. TIR limits
must be 1..3,812,798,742,493. All other supported widths and resource bounds
are checked before replacing output. Infinite TIR loops may compile and then
trap at the TIR limit. compile does not manufacture an interpreter oracle.

CLI exit codes: 0 for successful assembly/compilation, HALT, or SYS EXIT 0;
1 for terminal machine traps, machine-budget stops, or nonzero SYS EXIT;
2 for invalid arguments/input or unsupported compilation. Missing option
values and unknown options are rejected. The CLI reports machine-budget
stops but cannot resume across invocations; the core Run API can.

Budget checks precede each original TIR instruction and terminator, including
returns, stores of dead scalar results, and empty-block branches. Prologue,
epilogue, constant expansion, CHK, edge staging, and spill traffic consume
machine steps only. ArithmeticOverflow and DivideByZero correspond to the
interpreter's checked traps; TRAP 2 corresponds to ExecutionLimitExceededException.
A narrow operation may write its machine temporary before CHK traps; no TIR
result is committed to its spill slot until all checks succeed. Debug snapshots
show machine state, not an atomic multi-instruction TIR operation.

Loader validation checks container shape, entry, and statically decoded branch
targets. Invalid opcode/reserved-field words are permitted in the image and
trap if fetched. Direct TernaryVmImage construction checks shape and entry but
does not perform static branch validation; runtime bounds checks remain required
for that API and writable-code programs. HALT retains its PC; a successful SYS
EXIT advances it. Falling off the image traps on the next Step attempt.

Validation is in TernaryVmBackendTests and TernaryVmCliTests. It compares results
and trap categories with TirInterpreter across narrow/27-trit boundaries,
signed arithmetic and division, conversions, bool/trit control flow, loops,
cyclic spilled parameters, void returns, and TIR-budget precedence. It also
checks serialized image round trips, deterministic compilation, machine-budget
resumption, capacity rejection, malformed CLI options, and output preservation.
Handwritten and generated assembly share an encoding; semantically equivalent
programs need not have byte-identical images when budget/spill sequences differ.

## Validation snapshot — December 10, 2026

Release solution build: zero warnings/errors. Final VM suite: 24 passed, no
skips (`vm-backend-final` TRX prefix), including 504 binary arithmetic/comparison
cases and 12 negation cases against TirInterpreter plus control-flow, conversion,
spilling, budget, CLI, and machine-boundary checks. Existing suites passed 807
TIR, 52 float, and 19 ALU tests (`vm-backend-full` prefix); the VM suite was
rerun separately after correcting a new test fixture's compilation error.
The existing integration also passed 900 RV32I/REBEL6 cases and rejected a
corrupted oracle. These simulator results are regression checks for those
backends, not evidence that TRIADVM is native REBEL6.

The source countdown sample compiled to 122 encoded words and a 15-word frame,
then halted with result 6 after 274 machine steps. These are instruction counts,
not timing, energy, or cycle measurements. The handwritten sample is smaller
because it contains no compiler-generated TIR budget checks or SSA spill traffic.

## Float extension design — F27 (`tf<21,6>`)

**Status: F27 codec, versioned containers, instruction execution, and assembly
implemented.** Version-2 images execute the ten F27 functions below using the
digit-level ALU and canonical word adapters. The assembler supports FLI and
automatically selects version 2 when F27 features appear. The TRIAD-to-VM
compiler lowers tf<21,6> operations and emits version 2 for any float value;
integer-only compilation continues to emit version 1. This does not add a source default format or native REBEL6 support.

### First format and scope

Use **tf<21,6>**, called **F27** in this machine contract, as the first and only
VM float format. This is a recommended machine format, not a change to TRIAD's
source defaults, type inference, or existing tf<P,E> semantics. Source continues
to spell the type explicitly. Other formats must be rejected until separately
specified, including conversions to/from unsupported formats.

Twenty-one balanced significand trits already encode positive and negative
values: no separate sign trit is needed. Six exponent trits include a reserved
special-value exponent. Consequently 21 + 6 really does fit one architectural
word, including infinities and NaN. No tag, second word, or separate float register
file is necessary. The format has roughly ten decimal digits of significand
capacity (21 log10(3) is about 10.02), not a promise of ten correctly rounded
decimal digits for every value or operation.

This trades some exponent range for precision relative to tf<18,9>. It is a
practical initial educational/scientific format; tf<18,9> remains valid in the
language and reference tools but is not silently converted by this backend.

### Canonical word layout

Number trit positions from zero at the least significant end. The most-significant
first image/debug representation is:

```text
[ signed exponent e: 6 trits ][ signed significand m: 21 trits ]
            positions 26..21                positions 20..0
```

Both fields are independently decoded balanced-ternary integers. This is not a
biased exponent, IEEE binary layout, or an integer-to-float numerical conversion.
The raw signed-integer value of the packed word is `e * 3^21 + m`; this identity
is useful for materializing constants, but is not the float's numerical value.
All field combinations fit a 27-trit word, although only canonical combinations
below are valid floats.

For finite values:

```text
value = m * 3^(e - 20)
H = (3^21 - 1)/2 = 5,230,176,601
L = (3^20 + 1)/2 = 1,743,392,201
Emin = -364
Emax = +363
```

| Category | Exponent | Significand |
|---|---:|---|
| Canonical zero | -364 | 0 |
| Subnormal | -364 | 0 < abs(m) < L |
| Normal | -364 through +363 | L <= abs(m) <= H |
| Positive infinity | +364 | +H |
| Negative infinity | +364 | -H |
| Canonical NaN | +364 | 0 |

Every other combination is an invalid float encoding. In particular, zero at
any exponent other than -364 is invalid, and small unnormalized significands
are invalid above Emin. Special exponent +364 with m other than 0/+H/-H is
reserved, not an alternate NaN. There is one zero, no negative zero, no NaN
payload, and no signaling NaN.

Examples: +1 has m=3^20 and e=0; -1 has m=-3^20 and e=0; 1/3 has m=3^20
and e=-1. The smallest positive subnormal is 3^-384 (about 6.10e-184);
the greatest finite magnitude is H * 3^343 (about 2.35e173). Decimal quantities
here are explanatory approximations; codecs and execution must use exact trits.

**Raw zero-filled RAM/registers are not encoded float zero:** raw word zero
would decode to m=0, e=0. Float consumers must trap on that noncanonical encoding.
Compiler-created float zero must explicitly materialize m=0, e=-364. Future float
buffer initialization must fill with that word rather than assume zeroed RAM is
sufficient. This extension does not itself add source buffers.

### Registers, loads, spills, and results

F27 values use the existing r0–r8 registers and one RAM/stack word each. Registers
remain untagged. MOV, LD/ST, LDSP/STSP preserve the entire raw word without rounding
or float validation. Integer instructions still interpret their inputs as integers;
raw assembly may reinterpret words, but the TRIAD compiler must enforce declared
types and use explicit numerical conversion instructions.

The compiler retains r8 as the integer TIR-budget register. Float values and
spills use the same scalar storage and simultaneous edge-copy rules as integers.
A float return leaves its packed word in r0. The optional version-2 result tag
now identifies float returns for decimal display; unmarked images retain the
integer/raw view. The monitor never guesses a type from register bits. Decimal integer SYS calls keep their current ABI and do
not become float I/O. Float printing uses the separate version-2 service SYS 4. Integer and trit printing are supported separately through SYS 2.

### Opcode extension and versioning

Allocate previously reserved **primary opcode ID 26** to an F27 extension group.
It occupies one ordinary 27-trit instruction word; it is not an escape followed by
a second instruction word. Primary opcode 0 stays reserved and 13 stays invalid.
Existing primary IDs 1–25 keep their exact encodings and semantics.

```text
opcode(3) | function(3) | rd(2) | ra(2) | rb(2) | mode(2) | reserved(13)
```

The widths sum to 27. Primary opcode and function IDs use the existing convention:
ID = signed balanced field + 13. Thus primary ID 26 is `+++`. Function IDs 0,
13, 26, and unassigned IDs are reserved. Registers retain selector + 4 mapping.
Mode IDs use `signed balanced two-trit field + 4`, so IDs 0..8 are available;
**mode ID 0 is encoded `--`, not `00`**. All reserved trits and unused register
fields must be literal zero trits; an unused register field is not an operand.
This rule is independent of the active-register selector encoding of r0.

| Function ID | Assembly mnemonic | Active fields | Mode IDs |
|---:|---|---|---|
| 1 | FADD rd, ra, rb, rounding | rd, ra, rb | 0 EvenRank; 1 TowardZero ties |
| 2 | FSUB rd, ra, rb, rounding | rd, ra, rb | same |
| 3 | FMUL rd, ra, rb, rounding | rd, ra, rb | same |
| 4 | FDIV rd, ra, rb, rounding | rd, ra, rb | same |
| 5 | FNEG rd, ra | rd, ra | 0 only |
| 6 | FCMP rd, ra, rb, predicate | rd, ra, rb | predicate table below |
| 7 | FCLASS rd, ra, category | rd, ra | classification table below |
| 8 | ITOF rd, ra, rounding | rd, ra | 0 EvenRank; 1 TowardZero ties |
| 9 | FTOI rd, ra | rd, ra | 0 only |
| 10 | FCHK ra | ra | 0 only |

All rounding/predicate/category operands are explicit in assembly; encode no
ambient rounding register. This permits lexical source rounding scopes to lower
without machine-global state. Initial assembly accepts the case-insensitive
names in these tables, not an unspecified default numeric mode. Modes not listed
for a function are invalid encodings. FCHK validates its operand without writing
a destination. There is no format selector: this group always means tf<21,6>.
Further float formats need a separate reviewed encoding/version decision.

FCMP modes: 0 equal, 1 notEqual, 2 less, 3 lessEqual, 4 greater, 5 greaterEqual,
6 ordered, 7 unordered; 8 reserved. FCLASS modes: 0 nan, 1 infinity, 2 finite,
3 zero, 4 normal, 5 subnormal; 6..8 reserved. Results are integer Boolean 0/+1,
not comparison trits and not packed floats. No float CMP3 is introduced: an
unordered NaN comparison has no honest mapping to the three ordering outcomes.

Introduce **TRIADVM 2** for images declaring the F27 feature set. Its remaining
container lines and 27-character word lines are unchanged except for the optional
result-display metadata described below. The upgraded loader
accepts versions 1 and 2; the machine retains the loaded version as an execution
feature profile. Version 1 continues to trap on primary opcode 26, including
code written at runtime. The version-2 execution profile accepts existing integer instructions
plus the F27 group. Existing version-1 files remain runnable and are not rewritten.
Old loaders reject version 2 clearly rather than partially executing it.

Integer-only compilation/assembly continues to emit version 1. Float compilation
or assembly containing an F27 instruction emits version 2. The assembler
offers an explicit version-2 option for writable-code programs that construct
F27 instructions dynamically. Serialization must preserve the image version;
feature detection by scanning only initially loaded code is not sufficient.
Unknown primary/function IDs trap as InvalidOpcode; malformed fields/modes trap
as InvalidEncoding. Arithmetic cannot start before those checks complete.

### Floating execution semantics

FADD/FSUB/FMUL/FDIV delegate arithmetic to the existing digit-level float ALU,
with adapters that decode and encode the canonical F27 word. Arithmetic rounds
once to tf<21,6>. EvenRank and TowardZero are the existing **nearest rounding
with different tie policies**; TowardZero does not mean truncation of every
inexact arithmetic result. Overflow thresholds, gradual underflow, exponent
boundaries, and infinity/NaN behavior follow [the float contract](floating-point.md)
and [the ALU contract](ternary-alu-contract.md), without a binary float shortcut.

Examples: finite nonzero divided by zero yields signed infinity; 0/0 yields NaN;
infinity times zero yields NaN. These are valid float results, not the integer
DivideByZero or ArithmeticOverflow traps. Exact overflow midpoints obey the
selected tie policy. FNEG reverses finite/infinite polarity, preserves canonical
zero, and maps NaN to canonical NaN. No sticky exception flags or signed zero are
introduced.

FCMP follows existing TIR predicates: any NaN makes ordered comparisons false,
notEqual true, ordered false, and unordered true. Infinities compare by their
mathematical ordering. FCLASS evaluates one named category, returning bool.
Comparison and conversion use dedicated digit-level ALU helpers; classification
uses canonical fields and digit comparisons. Existing binary arithmetic
support alone would not establish these additional operations. The reference
FloatExecution/TRIAD.Float code supplies differential expectations, not a license
to replace runtime digit arithmetic with host binary floating point.

ITOF interprets its input as a signed ti<27> integer and rounds to F27 with the
specified tie policy. FTOI truncates a finite float toward zero, then requires
that integer to fit ti<27>; out-of-range integers trap with ArithmeticOverflow.
NaN or infinity conversion traps with a new InvalidFloatConversion category,
matching TIR's InvalidFloatConversionException. A narrower integer destination
requires the compiler's existing CHK after FTOI. Unlike TowardZero tie rounding,
FTOI truncation applies to every fractional value. Bool is not implicitly numeric.

Before any float operation (including FCHK, FCMP, and FCLASS), validate every
float operand's canonical encoding, left operand before right for binary ops.
A malformed word traps with new **InvalidFloatEncoding**, distinct from a malformed
instruction's InvalidEncoding. NaN itself is canonical and does not cause this
trap. ITOF reads an integer, so it performs no float-input validation. Float decode,
conversion, and arithmetic traps preserve the faulting PC and destination; source
and destination registers may alias. All source words must be captured before
writing a result.

Every F27 instruction attempt consumes one machine step, regardless of its ALU
work. Float ALU metrics must be reported separately from integer ALU metrics and
machine steps. TIR-budget accounting is unchanged: check/decrement once per TIR
operation or terminator, not per helper instruction. A terminal trap retains the
frame; a machine-budget stop remains resumable as in v0.1.

### Constants and compiler boundary

No float immediate is embedded in the instruction extension. An assembler pseudo
instruction `FLI rd, literal` rounds an exact decimal/scientific literal with an
explicit rounding operand (or names canonical nan/+inf/-inf without rounding),
packs the F27 word, then uses the existing large-integer LI expansion to materialize
that raw word. The finite syntax is `FLI rd, literal, EvenRank|TowardZero`; special
syntax is `FLI rd, nan|+inf|-inf`. This is compile-time conversion, not a runtime
SYS call. Its expansion contains only ordinary integer instructions and still
declares version 2 because it denotes the F27 assembly feature. Snapshots between
expansion instructions show partial integer construction, not an atomic float LI.

Compiler constant lowering follows the validated FloatConstOp's own exact rational
and rounding mode; it must not convert the source through host double or reround
an already encoded canonical value. FloatSpecialOp materializes the three canonical
specials. FloatBinaryOp maps to the four arithmetic functions; FloatCompareOp and
FloatClassOp use the enumerated mode tables. FloatConvertOp supports integer/F27
conversion and identity F27-format conversion only; other formats are rejected.
Float copies, Select3Op, block parameters, and returns use raw-word moves while
retaining static typing. All runtime-producing float operations return canonical
encodings. No generic CHK is applied to packed float words.

This extension does not implement float buffers, source output, aggregate layout,
float spaceship comparison, float custom algebras, or direct REBEL6 float execution.

### Required regression evidence

1. Codec round trips for canonical zero, subnormal/normal boundaries, signed
   finite extremes, infinities, and NaN; reject every malformed category. Test
   raw zero explicitly and verify one-word spill/load preservation.
2. Instruction round trips for every function/mode and register alias pattern;
   reject reserved fields, modes, and functions. Check version-1 compatibility,
   version-2 rejection by old loaders, and feature gating after self-modification.
3. Differential arithmetic against TRIAD.Float/TirInterpreter: thirds, cancellation,
   ties under both modes, exponent transitions, underflow/overflow midpoints,
   infinities/NaNs, and division by zero. Use exact reference values.
4. Predicate truth tables and class boundaries; conversions around zero, integer
   limits, fractional truncation, invalid specials, and narrower CHK failures.
5. Compiler-to-VM loops, lazy bool flow, mixed integer/float variables, spilled
   floats and cyclic parameters, returns, and separate TIR/machine budget limits.
6. Tests that malformed float operands and conversion failures leave destination
   and PC unchanged, including destination/source aliasing. Confirm no integer
   overflow trap is accidentally applied to normal float overflow.

Implement in stages: canonical word codec and versioned images; F27 execution
and assembly; compiler lowering and differential tests. The existing integer
path must remain available throughout. The current integer validation snapshot
above is not evidence that this float design has been implemented or tested.


### Codec/container stage (historical validation)

- TernaryVmFloatCodec.Encode(TernaryFloatValue) accepts only tf<21,6>, including
  equivalent independently constructed format objects. It preserves exact
  significand/exponent/special values without rounding.
- Decode(TritNumber) returns a canonical ALU float value. Wrong-width or
  noncanonical words raise TernaryVmDecodeException with InvalidFloatEncoding.
  Null arguments raise ArgumentNullException; Encode on another format raises
  ArgumentException. No normalization or reinterpretation is performed.
- TernaryVmImage(words, entryPoint: 0, version: 1) defaults to the legacy version.
  Its immutable Version must be 1 or 2. Serialization preserves that value.
  The loader accepts exactly TRIADVM 1 and TRIADVM 2; unknown/malformed headers
  are FormatException. Entry, word-count, branch-target, and word-shape validation
  remain in force for both versions.
- TernaryVmMachine.ImageVersion and snapshot.ImageVersion expose the loaded
  execution profile, retained independently of mutable guest RAM.
- At that codec-only stage, Assemble(source, imageVersion: 1) defaulted to
  version 1 and --image-version selected the container explicitly. F27 execution
  and FLI were not yet available. The execution milestone below supersedes this
  assembler default with automatic feature-based selection. The subsequent
  compiler milestone below adds version-2 float compilation.

```sh
dotnet run --project tools/TernaryVm -c Release -- assemble examples/ternary-vm/sum-countdown.asm -o /tmp/sum-v2.tvm --image-version 2
dotnet run --project tools/TernaryVm -c Release -- run /tmp/sum-v2.tvm
```

Validation: 34 VM tests passed with no skips (vm-f27-codec TRX prefix). Coverage
includes 6,561 exponent/significand boundary combinations, 1,000 seeded canonical
round trips, exact special/zero/third layouts, wrong widths/formats, raw-zero
rejection, raw-word stack preservation, version preservation, malformed versions,
unchanged container/branch checks, explicit CLI selection, and the existing
integer compiler differential tests. That codec-only run did not validate float execution; the execution milestone
below supersedes the earlier capability limitation.


### F27 execution milestone — December 11, 2026

This supersedes the codec-only capability snapshot above.

Version 2 now implements FADD, FSUB, FMUL, FDIV, FNEG, FCMP, FCLASS,
ITOF, FTOI, and FCHK. Decode(word, imageVersion: 1) still defaults to the old
profile; the machine supplies its immutable loaded profile on every fetch,
including after guest writes to code. Version-1 execution of any F27 word traps
as InvalidOpcode before operand decoding. Unknown version-2 function IDs also
trap as InvalidOpcode; reserved fields/unused operands/modes are InvalidEncoding.

The instruction API uses Opcode.Float, FloatFunction, and Mode. Integer
instructions reject nondefault float fields. Image loading validates branch
targets with the selected profile; as before, malformed non-branch instructions
may be loaded and trap only if fetched.

Assemble(source, imageVersion: null) now selects version 1 for integer-only
assembly and version 2 for F27 instructions or FLI. An explicit version 1
rejects float assembly rather than silently upgrading. Explicit version 2 is
still supported for writable-code programs without initial F27 instructions.
The CLI --image-version option implements the same selection. FLI finite
literals are limited to 1,024 characters and decimal exponents -4096..4096;
malformed/oversized literals fail before output is replaced.

FLI uses exact Rational/FloatRounder logic from TRIAD.Float at assembly time.
This adds a compile-time literal-conversion dependency to the assembler's
project, not a host-float runtime implementation. The ALU project remains free
of TRIAD.Float, TIR, and BigInteger. Runtime arithmetic and integer conversion
use digit-vector workspaces; comparisons align digit vectors and compare them.
No runtime float value is computed through host double/float or BigInteger.

TernaryVmRunResult.FloatMetrics reports cumulative float ALU work separately
from AluMetrics (integer work) and machine-step counts. Constant materialization
uses ordinary integer instructions, so that work belongs to integer metrics;
assembly-time rounding is not execution work. Resuming a run preserves both
sets of counters. Format/operand validation itself is not included in ALU work.

The runnable example examples/ternary-vm/float-thirds.asm computes three exact
thirds, converts the result to an integer, and halts with r0=1. Integer monitor
I/O and raw/default result display are unchanged. Float arithmetic is available
through assembly and the scalar TRIAD/TIR compiler described below.

Validation for the execution milestone: Release solution build passed with zero
warnings/errors. All 921 solution tests passed with no skips (`f27-full` TRX
prefix): 43 VM, 19 ALU, 807 TIR, and 52 reference-float tests. VM coverage includes
1,352 arithmetic differential cases, all eight comparison predicates over the
same special/finite corpus, all six classifications, conversion limits, exact
rounding midpoints, reserved encodings, and writable-code version gating.
The float-thirds assembly sample assembled to eight words and halted with integer
result 1 in eight machine steps. These checks validate VM execution, not native
ternary hardware or compiler float lowering.


## F27 compiler lowering (December 11, 2026)

The VM backend accepts `tf<21,6>` alongside its existing integer subset.
Validated TIR is emitted without executing the reference program. All defined
values, block parameters, and return types are checked before emission; other
float formats are rejected even when used only as conversion inputs.

| TIR operation | VM lowering |
| --- | --- |
| FloatConstOp | Exact rational rounding at compile time, then LI of the canonical packed word |
| FloatSpecialOp | LI of canonical NaN or signed infinity |
| FloatBinaryOp | FADD, FSUB, FMUL, FDIV with the instruction's tie policy |
| FloatCompareOp | FCMP with the matching predicate; produces bool |
| FloatClassOp | FCLASS with the matching classification; produces bool |
| FloatConvertOp FromInteger | ITOF with the requested tie policy |
| FloatConvertOp ToInteger | FTOI truncation toward zero followed by destination-width CHK |
| FloatConvertOp Format | Exact word copy for tf<21,6> to itself; other formats rejected |

Rounding uses EvenRank or TowardZero **for ties**; TowardZero is not directed
rounding of every arithmetic result. Nonfinite integer conversions trap
InvalidFloatConversion; finite out-of-range conversions trap ArithmeticOverflow.
Float division by zero retains the float ALU's infinity/NaN semantics.

Floats occupy one ordinary spill slot. Block arguments use simultaneous staged
copies, including loop backedges. Select3 and returns copy the packed word
without integer range checks. A float constant-only program still emits version
2. Integer-only programs without extended monitor calls retain version 1. TIR and machine step budgets, stack
restoration, and the combined 4,096-word code/stack bound are unchanged.

Compiled float return types now carry display metadata; the CLI renders their
packed words as readable decimals (see below). `examples/ternary-vm/float-thirds.triad` converts its sum
to integer 1 for a readable result. Text, other
float formats, native REBEL6 float execution, and new target annotations are
outside this milestone. The source default float format is unchanged.

Differential backend tests compare compiled, serialized, reloaded VM execution
with the TIR interpreter: constants, specials, all arithmetic and predicate
variants, classifications, conversion traps and rounding, selections, loop
merges/spills, and budget exhaustion. Existing F27 ALU differential tests remain
in place to exercise representation boundaries independently of the compiler.

Validation: the Release solution regression run (`f27-lowering-full` TRX prefix)
passed all 926 tests with no skips: 48 VM, 19 ALU, 807 TIR, and 52 reference-float
tests, with the RV32I/REBEL simulator configured. The new source example compiled
to a 48-word image with six spill words and halted with result 1 in 41 VM steps.


## Typed HALT result display

Version-2 containers may include one optional `result tf<21,6>` line between
`entry` and `words`. It is presentation metadata, not an instruction or RAM word.
The compiler emits it exactly when the program returns tf<21,6>; using floats
internally while returning an integer does not mark the result as float.
The loader rejects unknown formats, duplicate lines, and metadata on version 1.

After HALT, the CLI decodes marked r0 values with the strict F27 codec and uses
TRIAD's shared culture-independent decimal formatter. It displays rounded decimal
representations, scientific notation for extreme values, and `nan`, `+inf`, `-inf`.
This presentation uses exact rational conversion; VM arithmetic still runs in the
digit-level ALU. A noncanonical marked result produces a display error (CLI exit
2), not a fabricated VM trap. Trap, exit, and budget reporting do not decode r0.

Unmarked version-1 and version-2 images retain signed-integer word display.
Existing images must be recompiled to gain automatic float display; assembly
images are unmarked unless metadata is explicitly supplied through the image API
or container. Earlier loaders that lack this optional field reject marked images.
No float result is inferred from the image version or register bits.

Run `compile examples/ternary-vm/float-result.triad -o /tmp/float-result.tvm`,
then `run /tmp/float-result.tvm` with tools/TernaryVm to see
`HALT result=0.333333333333 steps=...`. Monitor SYS integer I/O is unchanged.


## Checked integer and F27 buffers

The backend now lowers AllocOp, LengthOp, LoadOp, and StoreOp using checked
ordinary VM instructions. See [the buffer contract and acceptance criteria](ternary-vm-buffers.md)
for descriptor tags, heap/stack separation, initialization, aliases, bounds,
traps, and the distinction between physical VM memory and interpreter budgets.
Buffer parameters and selections carry handles in ordinary spill slots.
The 4,096-word limit includes code, heap descriptors/data, and the fixed frame.
Float buffers use one canonical F27 word per element. Other float formats are
explicitly rejected while descriptor tags reserve exact precision/exponent pairs.
Buffer copying is supported; concatenation, slicing and buffer returns remain unsupported.

Try `compile examples/ternary-vm/float-buffer-sum.tir -o /tmp/buffer.tvm`, then
`run /tmp/buffer.tvm`: three stored thirds sum to the decimal result 1.

## Integer and trit source printing

Source `print()` on numerical integers and trits lowers directly to typed
`PrintOp`, without an intermediate `text.format`. The output text is unchanged;
the generated TIR charges one fewer instruction per numeric print than the
previous source lowering. Explicit string conversion, interpolation, and
struct formatting are unaffected and remain unsupported in this VM subset.

`PrintOp` for `ti<1..27>` and numerical `trit` loads its existing spill slot
into r0 and invokes `SYS 2`. It has no destination and allocates no spill slot.
The service emits one signed decimal line to the injected monitor output writer;
r1 is set to zero on success, and r0, other registers, and spill memory are
preserved. Host I/O failures retain the existing MonitorIoError trap. One TIR
budget step is charged before the operation, and the load and SYS each consume
ordinary VM instructions (in addition to budget-check instructions). Resuming
a suspended VM does not repeat a completed output instruction. No new opcode,
image version, or runtime numeric representation is introduced. Boolean and typed buffer printing are described below; text remains unsupported. Decimal conversion is confined to the monitor boundary.

## Float27 source printing

Float source prints lower to typed PrintOp without text.format. F27 uses SYS 4
(version 2 only), preserving r0 and all registers except success status r1.
Noncanonical words trap with InvalidFloatEncoding before output; I/O errors
trap with MonitorIoError. Version 1 rejects the service. The formatter is shared
with HALT display and uses exact rational decimal presentation at the host
boundary, not binary floating-point execution. The existing two-trit service
field encodes ID 4 without an opcode or image-format change.


## Boolean and typed buffer output (v2 monitor extension)

Source Boolean and numeric/Boolean buffer prints now emit typed PrintOp
directly, eliminating one text.format instruction. Other backends keep the
same default display semantics; explicit string conversions are unchanged.
SYS 5 displays `true`/`false`; all other words trap with InvalidEncoding.
SYS 6 prints a single bracketed, comma-space-separated line, including `[]`.
The descriptor uses the existing length/tag/data layout. Before output the
monitor checks image-end <= address, exclusive heap end <= stack pointer,
header and full payload within the span, expected and stored tags equal and
supported, canonical bool/F27 values, and integer/trit width bounds. This is
a span check, not a proof of allocation provenance for arbitrary assembly.
Malformed spans trap MemoryBounds, mismatched/unknown tags BufferTypeMismatch,
and bad numeric cells use the existing encoding/overflow traps. The monitor
formats all cells before one WriteLine; host I/O can still fail partway.
Registers other than r1 and RAM are preserved. SYS counts as one VM step even
though formatting work grows with buffer length; it is not an ALU benchmark.

The old two-trit service field at offsets 3–4 encodes a signed low digit pair;
service ID = low + 9 * extension at offset 5. The extension is zero for IDs
1–4, so their words are unchanged; it is +1 for IDs 5–6, with low -4/-3.
Version 1 requires offset 5 to remain zero. Version 2 accepts only the two
new extended encodings; all other reserved trits remain zero. Assembly and
compiler automatically select v2 for these services. Older v2 readers do not
understand these new calls.

Source arrays require mem.copy: the compiler now lowers it to a new checked
allocation followed by a word-copy loop, preserving independent array values
and exact F27 bits. Heap limits include both copies; no host-side allocation
is used for VM array storage. Source array literal counts/indices are ti<40>
in TIR; constants that fit one 27-trit word and RAM-bounded mem.len results
are accepted losslessly, but arbitrary wider arithmetic, block parameters,
returns and buffer elements remain unsupported. Concatenation and slicing
(including push/pop) are still unsupported. See examples/ternary-vm/typed-print.triad.


## UTF-9T literal and output extension

See [ternary-vm-utf9t.md](ternary-vm-utf9t.md) for the version-2 SYS 7 ABI,
immutable literal pool, memory layout, validation and remaining limitations.

See [UTF-9T comparison and concatenation](ternary-vm-text-binary.md) for SYS 11–12.

See [extended text services](ternary-vm-extended-text.md) for SYS 13.

## Current cumulative extension index (Phase 4E)

Earlier statements about unsupported text, memory management, or buffer operations describe the named historical milestone, not the complete current VM. The following extensions supersede those scope limitations only where explicitly documented. The baseline word width, register count, RAM size and checked scalar semantics remain unchanged.

| Area | Current contract |
| --- | --- |
| Encoded field instructions | [Version 3 TEXTRACT/TINSERT](ternary-vm-trit-fields.md); older image versions still reject opcode 13 |
| Text and UTF-9T | [Encoding](ternary-vm-utf9t.md), [traversal](ternary-vm-text-traversal.md), [binary operations](ternary-vm-text-binary.md), [extended monitor](ternary-vm-extended-text.md) |
| Managed heap | [Allocator](ternary-vm-heap-allocator.md), [managed heap ABI](ternary-vm-managed-heap.md), [ownership slots](ternary-vm-ownership-slots.md), [last-use reclamation](ternary-vm-last-use.md) |
| Compiler ownership optimizations | [Ownership moves](ternary-vm-ownership-moves.md), [parallel edges](ternary-vm-ownership-edges.md), [scalar spill reuse](ternary-vm-scalar-spill-reuse.md), [reference spill reuse](ternary-vm-reference-spill-reuse.md) |
| Compact references | [8/19-trit handle](ternary-vm-compact-references.md), [monitor](ternary-vm-compact-monitor.md), [compiler](ternary-vm-compact-compiler.md), [staging](ternary-vm-compact-staging.md), [shared field routing](ternary-vm-compact-field-routing.md) |
| Compact monitor operations | [Text](ternary-vm-compact-text.md), [buffers](ternary-vm-compact-buffer.md); compact-buffer implies compact-text and preceding optimizations |
| Packed allocator | [Metadata layout](ternary-packed-allocator-v1.md), [codec](ternary-packed-allocator-codec.md), [VM selection](ternary-packed-allocator-vm.md) |
| Measurement | [Guest profile](ternary-vm-profiling.md), [work counters](ternary-vm-work-profiling.md), [host benchmark](ternary-vm-host-benchmark.md), [research suite](ternary-vm-research-suite.md) |

The original allocator remains the default. `--packed-allocator` on `run` and `benchmark` (not compilation) selects the alternative implementation; guest heap initialization creates it. Its protected metadata storage is separate from the 4,096 guest RAM words. The same image runs with either allocator; no new guest ABI is implied. Packed handles still require allocation identity checks, and raw guest addresses do not acquire universal generation protection. Monitor operations are atomic at VM instruction boundaries, not hardware transactions.

Optional profiling exposes detached guest and packed [memory](ternary-packed-allocator-memory-profile.md), [algorithm](ternary-packed-allocator-algorithm-profile.md) and [ALU](ternary-packed-allocator-alu-profile.md) snapshots. External inspection is excluded from packed counters. Conventional allocator metadata is unmeasured, not zero. The [Phase 4E baseline](research-results.md) verifies all 21 same-image allocator pairs at the parsed guest-profile level; it does not prove universal program equivalence or hardware performance.

### M1C-A2 experimental version 5 container (execution deferred)

`TRIADVM 5` retains the version-4 text envelope and result metadata. Its
contiguous initial image is limited to 1–531,441 words, with the entry point
inside that image. The expanded profile defines an unsigned 18-trit logical
word address and 729-word pages; the image limit is not the logical address
limit. Branch validation uses the version-4 instruction encoding rules.
The legacy machine explicitly rejects version 5; assembler and compiler
emission remain unchanged. Paging, residency, permissions and the expanded
execution ABI are not implemented by this container change. The initial image
cap is a conservative staging constraint, not a permanent loader policy.

### M1D-E3 opt-in execution subset

The [v5 execution contract](ternary-vm-v5-execution-proposal.md) describes the separate ExpandedVmMachine API, unified frame budget and configurable stack bounds. It supports instruction fetch, load-immediate, direct branches, halt and checked raw LD/ST. Guest loads may read installed image words. ADJSP grows or shrinks the demand-zero stack. LDSP/STSP and raw LD/ST share active stack words. The protected heap shares the machine frame pool internally. SYS 13 selectors 3646 and 3647 allocate and release protected blocks. Selectors 3648 and 3649 read and write a word through a live handle. Selector 3651 reserves capacity for a protected scalar array while preserving the handle. Selector 3650 remains invalid. Raw heap access remains denied. Legacy execution still rejects v5.

### M1D D7E-4 experimental identity services

See the [D7E-3 heap design](string-array-storage-decision.md) and
[D7E-4 identity compiler profile](ternary-vm-v5-string-array-identity-compiler.md).
This profile uses SYS 13 selectors 3680–3694 and HREF 3663 for managed-string
and registered primitive-array identities, retaining eager execution as the
semantic control. The typed primitive extension uses r4 for the expected
absolute element tag; managed-string operations ignore r4. See the [identity
compiler contract](ternary-vm-v5-string-array-identity-compiler.md) and
[guest service ABI](ternary-vm-v5-string-array-services.md).

### CX5B2 opt-in version 6 complex FLOAT

[CX5B2](complex-cx5b2-vm.md) extends the expanded memory engine with explicitly
versioned TRIADVM 6 complex FLOAT functions 14–21 and pair result metadata.
Version 5 and legacy decoding retain their earlier capabilities. No new primary
opcodes, SYS selectors, protected element tags or compiler defaults are assigned.

[CX5B3](complex-cx5b3-compiler.md) adds opt-in scalar source/TIR lowering
to version 6 with word-counted pair homes and parallel edge staging.


### CX6D opt-in version 6 complex HIA

[CX6D](complex-cx6d-guest.md) adds protected pair storage to HIA 3680–3694
and HREF 3663 only for v6 images with the existing identity runtime
capability. Tags 32 and 33 hold real/imaginary F27 words; r4 remains the
expected absolute tag and r6 is the imaginary component on the five
single-element operations (clobbered on load/pop only). V5 and its
reserved tags, all prior selectors/register contracts, and source
compiler behavior remained unchanged at CX6D. See the linked ABI and guest
differential tests. [CX6E2](complex-cx6e2-compiler.md) adds compiler lowering
using this unchanged ABI. [CX6F](complex-cx6f-acceptance.md) verifies compiled pair-array results, normal-return reclamation and logical heap exhaustion at the guest service boundary.

### M1G-B1 isolated protected M1 profile

This is distinct from expanded-v5 and expanded-v6. The strict
`TRIADVM 5` / `profile M1` loader activates the private page-root/stack
model. [M1G-B1](ternary-vm-m1g-b1.md) now executes encoded integer
instructions in that isolated core, with protected context state
and a single reviewed guest service: SYS 13, r5 = 4375 (CopyWords).
No legacy or expanded executor fallback is allowed. See the
[frozen M1A contract](ternary-vm-m1a/contract.md) for the full planned
protection architecture. [M1G-B2A](ternary-vm-m1g-b2a.md) subsequently
adds scalar FLOAT functions 1–11 in the two existing formats and the
separately built TernaryVm.M1 runner. M1 uses exact rational host-reference
arithmetic, independently checked against the digit-level VM ALU.
[M1G-B2B](ternary-vm-m1g-b2b.md) binds eight further family-6 selectors
(4376–4383) for linear raw extent receipts, reference-free word objects,
retain/release, consuming owner moves and checked object load/store.
Complex FLOAT in M1, guest graph layouts, ownership spills and compiler
lowering remain unbound.

[M1H-A](ternary-vm-m1h-a.md) adds local mapping quotas and supervisor
ceilings enforced by the trusted M1 kernel. An allocation must fit both
the process limit and the global capacity before publication. Existing
SYS operations use those limits. [M1H-B](ternary-vm-m1h-b.md) binds SYS 13,
r5 = 4384 for Supervisor AssignQuota. Register r0 supplies a local
delegation identifier and r2 the new absolute page limit. Success
preserves the register bank. The kernel controls delegation and withdrawal.

[M1I-A](ternary-vm-m1i-a.md) implements dedicated shared buffers in the
trusted kernel. Each mapping charges its local quota. The backing remains
committed once until the last mapping closes. Recipient access survives
grantor exit and can be revoked by the kernel. Existing numeric access
checks include these mappings. [M1I-B](ternary-vm-m1i-b.md) binds SYS 13
selectors 4385–4391. A read-only offer consumes recipient quota only on
acceptance. Publish and Acquire order access to the shared payload.

[M1J-A](ternary-vm-m1j-a.md) defines an isolated sparse store for
protected 27-trit words, a two-word page entry and a three-word M1
object descriptor. Guest handles and images are unchanged. [M1J-B](ternary-vm-m1j-b.md)
binds the page codec to live translation, one-word region entries
and two-word global backing records. The default is host paging.
Modeled pages cover code, stack, raw, managed and shared mappings.
[M1J-C1](ternary-vm-m1j-c1.md) adds protected slot, descriptor, pin and
ownership records. [M1J-C2](ternary-vm-m1j-c2.md) models quotas, delegation,
peer links, shared mappings and publication sequences. [M1J-C3](ternary-vm-m1j-c3.md)
models the saved processor state, stack tags and one protected service
frame per active caller. Host witnesses still authenticate identities.
[M1J-D](ternary-vm-m1j-d.md) checks the architectural trace and measures
metadata transfers, storage and host costs for four encoded guests.
[M1J-E](ternary-vm-m1j-e.md) checks the P5 distribution boundary and
replays the legacy baseline. Timing remains a separate review.
[M1J-F](ternary-vm-m1j-f.md) implements private placement by a delegated
supervisor. The subordinate alone receives the raw extent owner. The
supervisor's numeric audit receipt conveys no payload or revocation rights.
