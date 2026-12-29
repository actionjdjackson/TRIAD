# M1D-F2 — Expanded compiler target contract (proposed)

Status: design checkpoint; no runtime or compiler changes. Baseline: M1D-F1 archive, user-reported Release results 1471 passed, 0 failed, 1 skipped. The [execution contract](ternary-vm-v5-execution-proposal.md) remains authoritative for memory behavior. Versions 1–4 retain their existing contract and defaults.

## Target boundary

Introduce an explicit opt-in expanded-v5 target, with shared validated TIR and shared scalar lowering where possible. Do not select v5 implicitly, relabel legacy images, or fall back to legacy execution. Initial entry is parameterless; scalar return is in r0 at HALT (void returns zero). No native call ABI, recursion, process isolation, or guest page-table interface is introduced. Reject unsupported types, operations, entry parameters and backend options before publishing an image, including in unreachable blocks. Target names and public API signatures remain implementation decisions.

## Scalar execution (F3A)

Existing supported opcodes: HALT, LI, BR, BRZ, BRN, BRP, LD, ST, ADJSP, LDSP, STSP, SYS (four heap selectors only). Add MOV, ADD, ADDI, SUB, NEG, MUL, DIV, REM, MUL3, CMP, CHK and TRAP. FIELD is a separate follow-up; FLOAT is deferred. Reuse the v4 decoder and existing BalancedTernaryAlu semantics, not host unchecked arithmetic. Word width is 27 balanced trits; range is ±3812798742493. CMP produces -1/0/+1; signed division truncates toward zero and remainder follows the dividend. CHK accepts widths 1–27 and preserves the register; out-of-range values trap ArithmeticOverflow, invalid widths InvalidEncoding. Capture operands before destination writes. ALU failure preserves registers, memory, SP and faulting PC; charge one attempted step. Successful scalar operations advance PC once. Preserve decoder fault precedence and unsupported-opcode diagnostics. TRAP selectors 1, 2, 10, 11, 12, 13 retain legacy mappings (ExplicitTrap, TirInstructionLimit, InvalidAllocationSize, MemoryLimitExceeded, IndexOutOfBounds, BufferTypeMismatch); other selectors InvalidEncoding, subject to decoder validation. No new metrics equivalence claim.

## Scalar compiler integration (F3B)

Allow validated integer types of width 1–27, trit and bool, and void return; use existing TIR type rules. Allow Const, Add, Sub, Mul, Div, Rem, Neg, Convert, Cmp3, Select3 and Branch, Switch3, Return, ReturnVoid. Preserve width checks and simultaneous block-parameter copies, including cyclic backedges. Reject text, float, buffers, print, monitor entry and ownership modes not explicitly verified for v5. Preserve TIR budget semantics where enabled; VM step budget is independent. Large LI expansion must work with the new scalar instructions. Extend assembler explicit v5 support and image limit without altering automatic version selection or legacy limits. Validate branch targets with v5 rules. Reject unsupported encodings before image publication.

Use word offsets, not bytes. Image limit is 531441 words; default logical stack window is 531441 words. SP starts at 387420489 (one past address space). Static spill frame must fit configured stack window; do not reuse legacy image-plus-frame <=4096 check. Image pages are pinned and charged to the shared 729-frame pool; stack writes may fail at runtime even for a logically valid frame. No promise of physical capacity based on logical bounds. Frame offsets and instruction immediates must be encodable. Normal return restores SP to initial value. Preserve existing access checks and demand-zero behavior. No compiler-generated raw heap LD/ST.

## Protected arrays (F3C, design gate)

SYS 13 selectors 3646 HALLOC, 3647 HFREE, 3648 HLOAD, 3649 HSTORE. r5 selector; r0 count/handle; r2 signed word offset; r3 payload/result; r1 zero on success. HFREE leaves stale handle in r0. Preserve all documented fault and clobber rules. Do not use legacy selectors or decode handles into raw addresses. Allocation handles are not unforgeable capabilities. Before implementation, specify typed length metadata, element layout, index checks, zero-length arrays, copy semantics, ownership/aliasing and release behavior. Raw HALLOC rejects nonpositive sizes, so zero-length language arrays need explicit representation. No choice of header layout or ownership scheme is frozen by F2. Verify wide index bookkeeping separately (existing backend has limited ti<40> exceptions).

## Extended types and services (F3D)

Define separate contracts for FIELD, floating formats and result metadata, text encoding, console I/O and typed entry. Preserve existing TIR semantics and reject unsupported operations until implemented. No implicit legacy SYS dispatch. Addressable structs and native call frames are future work; existing flattened scalar structs may be accepted only if their lowered TIR meets the scalar subset.

## Verification gates

F3A: test each added opcode against legacy execution on equivalent register inputs; include zero, ±1, min/max, overflow, divide by zero, signed remainder, aliasing, invalid width/selector, PC/step behavior and unchanged memory on faults. Compare register and trap semantics, not memory layouts or performance. Test resume after budget stop and terminal inertness. Preserve unsupported FLOAT/FIELD behavior until their gates.

F3B: compile scalar source/TIR fixtures and compare return values and corresponding semantic traps with TIR interpreter and legacy VM where supported. Include large constants, loops, three-way branches, cyclic edge copies, narrow overflow, >4096-word images and stack frames, image/frame capacity pressure and unsupported-feature rejection. Compare legacy output bytes for unchanged target options. Distinguish physical exhaustion from arithmetic equivalence. Record commit, runtime, commands, test counts, skip reasons and fixture provenance. Run full Release regression suite at each gate; no new unexplained failures/skips.

F3C/F3D/F4: add end-to-end ownership, bounds, stale handle, zero-length, copy and physical pressure cases, then extended type and I/O differential fixtures. Preserve M1D stress evidence. No performance or native hardware claims follow from these correctness tests.

## C4H-A — scalar floating-point extension

See the [scalar floating-point checkpoint](ternary-vm-v5-scalar-floats.md).
The F3A/F3B restrictions above are historical; C4H-A admits the two existing
F27 formats with shared v4 float execution and result metadata. Expanded
float buffers and monitor services remain gated. No image or compiler
default changes.

## C4H-B — protected single-word float arrays

See [protected float arrays](ternary-vm-v5-float-arrays.md) for signed tags
30 and 31, typed zero translation, sparse copies, and conservative local
reclamation. Float growth and monitor services remain gated.

## C4H-C — protected float growth

See [float array growth](ternary-vm-v5-float-growth.md) for bounded
mutation, explicit reserve, and the opt-in HPUSHADAPT ABI extension.

## C4I-A — Unicode scalar and character-array extension

See [protected character arrays](ternary-vm-v5-char-arrays.md) for the
recorded tag 81 decision, scalar code point representation, typed access,
growth and reclamation scope. This does not enable v5 string, struct,
printing or typed-entry services.

## C4J-A — immutable string object foundation

See [UTF-9T string objects](ternary-vm-v5-string-objects.md) for the
one-word handle convention, protected object marker, demand-zero payload
and staged reclamation plan. Guest string operations and string arrays
remain gated until subsequent checkpoints.
