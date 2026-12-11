# Ternary CPU VM contract

Status: v0.1 headless milestone contract. This milestone implements the VM
core, encoded image loader/writer, assembler, CLI, and initial scalar TIR backend.
The GUI remains deferred. Nothing here changes approved TRIAD language semantics
or claims hardware behavior.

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
`+`. The loader accepts only version 1, requires the entry to be inside the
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
accidentally execute as a valid instruction. IDs 0 and 26 are reserved and
also trap if executed.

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
| `SYS` | opcode (3), service ID (2), reserved zero (22) |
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

Opcode 13 is invalid, and opcode IDs 0 and 26 are reserved. Reserved fields
and selectors outside their format trap as `InvalidEncoding`. `TRAP 1` raises
`ExplicitTrap`; `TRAP 2` raises `TirInstructionLimit`; other trap codes are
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

The existing float ALU is not included in the initial VM instruction set.
Adding it later requires explicit instruction and format semantics; its
availability in the hybrid runner is not evidence that the VM supports floats.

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

The v0.1 monitor calls use `SYS` service IDs 1, 2, and 3:

| Service | Inputs | Outputs |
|---|---|---|
| `READ_DECIMAL` (1) | None | `r0` value on success; `r1` status |
| `WRITE_DECIMAL` (2) | Signed value in `r0` | `r1` status |
| `EXIT` (3) | Exit code in `r0` | Stops the program with that code |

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
| Select3Op | sign branches selecting already-computed operands |
| Branch / Switch3 | staged simultaneous block arguments and BR/sign branches |
| Return / ReturnVoid | result in r0 (zero for void), release frame, HALT |

Every parameter, constant, and result must be bool, numerical trit, or ti<1..27>.
Bool/trit identity and legal conversions are checked by TIR validation; CHK is
a numerical range check, not a source type conversion. Source Boolean
comparisons and short-circuit operators are accepted when lowered to this set.
Lazy source selection remains CFG-based; eager TIR selection does not evaluate
unselected source expressions.

All other TIR instructions are rejected, including enum membership checks,
tolerance bands, ranges, tritwise/digit operations, buffers, text, printing,
and floats. Source structs/methods have no special machine representation:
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
