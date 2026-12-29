# M1D-A through M1D-E5 • Version 5 execution contract

M1D-A records the unified frame pool and configurable stack window. M1D-B adds an opt-in C# executor for instruction fetch and control flow. M1D-C adds checked raw word transfers. M1D-D adds a writable guest stack. M1D-E1 integrates the protected heap internally. M1D-E2 adds guest allocation and release. M1D-E3 adds checked heap loads and stores. M1D-E4 tests isolation and fault behavior under memory pressure. M1D-E5 compares guest execution with an independent model. The [VM contract](ternary-vm-contract.md) still governs versions 1–4. Baseline M1C-E R1 includes the archived diff against c1112ad5df004f899a7446692ba6c8a6fd411424.

## Loading policy

Use one shared pool of 729 physical frames. Charge each installed image page to that pool, including pages containing only zeros. Pin the image until machine disposal. This makes capacity pressure reproducible and keeps fetch independent of eviction. An independent image store would preserve all frames for data but would require a separately specified capacity and access cost. Reserving one frame for data would exclude some currently valid images from execution.

For this stage, retain the existing image limit. Allow a full-size image to run register-only code. The first write requiring another frame traps. Snapshot().FreeFrames reports remaining capacity. Pinning is a loader policy for this stage. A later file-backed loader may replace it without changing the stack convention.

## Address space

All intervals use word addresses and exclude the upper endpoint. Define N = 387420489, W = 729, I = image word count, H = ceil(I / W) × W, B = StackBase, S = StackLimit and G = S − W. By default B = N, S = 386889048 and G = 386888319. This places the initial downward-growing stack in the highest directory. The host may choose page-aligned bounds satisfying H + W ≤ S < B ≤ N. This preserves a full guard page and permits an empty heap. Bounds are immutable for this execution context. No image header or hardware register encoding is added. No physical frames are reserved for an empty stack.

| Interval | Fetch | Raw LD | Raw ST | Other access |
| --- | --- | --- | --- | --- |
| [0, I) | Yes | Yes | Deny | Loader writes before publication |
| [I, H) | Deny | Deny | Deny | Image padding |
| [H, G) | Deny | Deny | Deny | Validated heap operations only |
| [G, S) | Deny | Deny | Deny | Guard |
| [S, SP) | Deny | Deny | Deny | Inactive stack |
| [SP, B) | Deny | Yes | Yes | Stack-relative operations allowed |
| [B, N) | Deny | Deny | Deny | Unassigned high space |

SP starts at B. This one-past value fits a 27-trit word and is never a dereferenceable 18-trit address. Compute effective addresses in a widened signed type, check bounds before narrowing and never reduce modulo N. Keep signed instruction immediates unchanged. Handles and ordinary integer addresses may share a numeric value. Only a handle-aware operation interprets a word as a handle. Raw access cannot reach heap payloads even with a correct logical address.

## Loading and stepping

1. Validate the v5 envelope, count, entry and branch targets using the M1C rules for both parsed and directly constructed images. Reject malformed input before publishing any machine. Preserve existing decode-on-fetch behavior for invalid instruction words.
2. Construct a private address space. Map H / W image pages, copy the image, seal it, then publish. Initialize nine zero registers, PC at entry, SP at N, zero steps and Ready state. Exclude installation from guest traffic. Keep the v1–4 execution path unchanged.
3. Initially expose a separate opt-in v5 executor. Reuse the v4 instruction decoder explicitly. M1D-B implements fetch, LI, direct branches and HALT. M1D-C adds LD and ST. M1D-D adds ADJSP, LDSP and STSP. Fail closed on other valid instructions with an explicit unsupported-instruction diagnostic. Never fall back to legacy execution. Do not advertise general v5 support until the instruction and service matrix is complete.
4. Check the step budget before fetch. Charge one step per attempt including a failing fetch. Terminal Step is inert. HALT preserves its PC. Successful ordinary instructions advance by one. Branch targets are PC + 1 + signed displacement. Falling off the image faults at the next fetch, even inside resident padding.
5. Return sparse diagnostics with registers, PC, SP, trap, steps and separate image, stack and heap page counts. Never allocate an N-word snapshot. Inspection must leave counters and residency unchanged.

## Running the E3 subset

From a caller with an existing serialized v5 image, use the following C# API.

```csharp
var vm = new ExpandedVmMachine(TernaryVmImageCodec.Parse(text));
var reason = vm.Run(1000);
var state = vm.Snapshot();
```

Run takes a positive per-call budget. A budget stop permits resumption. Step attempts one instruction and returns void. LI, unconditional branch, zero/negative/positive conditional branches, HALT, LD, ST, ADJSP, LDSP and STSP are available. An unsupported decoded instruction traps with InvalidOpcode and records UnsupportedOpcode. Malformed words retain their decoder trap with no unsupported opcode. Image, stack and heap share one physical pool. SYS 13 supports the five heap selectors below. The legacy machine, CLI, assembler and compiler remain unchanged.

Run `dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmStackTests` and `dotnet test -c Release`. Compare with M1C-E and retain skip reasons.

## M1D-C raw memory transfers

LD and ST form a signed 64-bit sum from the 27-trit base register and signed 20-trit displacement. Check the sum before any narrowing. A negative base may yield a valid effective address. LD reads a full word, including when the destination is the base register. ST takes its payload from the encoded destination field. Successful transfers advance PC once.

The layout table is the access policy. Only the loaded image is readable on the initial machine. Its padding remains inaccessible even when resident. SP starts at StackBase. After stack growth, both raw and stack-relative transfers can access the active range. Heap pages always require handle-aware services. No writable guest scratch region or host API for bypassing the checks is introduced.

A rejected transfer records AccessFault with the opcode, signed effective address and reason. FrameExhaustion maps to MemoryLimitExceeded. All other raw access rejections map to MemoryBounds. Permission checks precede the mapping check, so a denied address gets the same reason regardless of residency. The implementation checks the mapping before calling the existing memory API, which performs its own lookup. This stage makes no translation cost claim.

Example for a two-word image assembled through the C# codec

```csharp
var ld = TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.Load, 0, 1, Immediate: 1));
var halt = TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.Halt));
var vm = new ExpandedVmMachine(new TernaryVmImage([ld, halt], version: 5));
var stop = vm.Run(2); // Halted. Register zero contains the encoded HALT word.
```

## M1D-D guest stack

ADJSP adds its signed 24-trit displacement to SP in widened arithmetic. Negative adjustments grow the stack. Both bounds are legal SP values. A rejected adjustment reports the proposed SP in AccessFault.Address. LDSP and STSP use a signed 22-trit displacement and require 0 ≤ offset < StackBase − SP. Both advance PC once on success. Relative bounds failures trap with StackBounds. A raw load or store outside the active stack follows the region policy above.

StackPages counts logical stack mappings. StackFrames counts resident stack pages, including pages whose payload has been cleared. An empty stack consumes neither mappings nor frames. Snapshot accounting subtracts image and heap counts from machine totals to derive stack counts. A guest capacity trap leaves SP, PC, registers, mappings and payload intact. Host allocation failures are outside the guest contract.

The following fixture loads 42 into r0, then returns the stack frame before HALT. The assembler emits existing instruction encodings. The test harness wraps those words in a v5 image.

```csharp
var code = new TernaryVmAssembler().Assemble("ADJSP -1\nLI r1, 42\nSTSP r1, 0\nLDSP r0, 0\nADJSP 1\nHALT");
var machine = new ExpandedVmMachine(new TernaryVmImage(code.Words, version: 5));
var result = machine.Run(6);
```

## M1D-E1 shared memory

The machine supplies its ExpandedVmMemory and layout to an internal heap restricted to [H, G). An empty interval is legal. Standalone heaps still create their own memory. HeapPages counts distinct mapped heap pages and HeapFrames counts resident heap pages. Multiple allocations on one page share its frame until the last owner releases it. FreeFrames and ReservedTableEntries cover the entire address space. At every instruction boundary, image frames + resident stack pages + resident heap pages + free frames = 729.

ADJSP validates the full adjustment before changing SP. Growth maps newly covered pages without allocating frames. Shrink unmaps pages no longer covered and clears popped words in any retained resident page. Regrowth must return zero. Never materialize a nonresident page merely to clear it. First stores, including zero, allocate a frame. An already resident write can succeed when free frames are zero.

Validate fetch and decode first, then operation-specific checks, then capacity. Invalid PC uses InvalidProgramCounter. Raw out-of-range, unmapped and denied raw accesses use MemoryBounds with a separate diagnostic reason. Stack-relative bounds and invalid SP adjustments use StackBounds. Frame exhaustion uses MemoryLimitExceeded. Invalid SYS selectors use InvalidSystemCall. Multiword I/O remains deferred. No guest mapping, frame-control or trap-vector interface is introduced.

On a memory fault, preserve faulting PC, SP, registers, payload, mappings, handle state and frame ownership. Only terminal state, fault information, the attempted step and explicitly documented diagnostic counters may change. Host exceptions are implementation failures unless explicitly translated. No swap, eviction, guest recovery handler or process isolation is assumed.

## M1D-E2 and M1D-E3 guest heap services

SYS 13 reads the full signed selector from r5. All five calls cost one VM step, advance PC once and set r1 to zero on success. All other registers are preserved except as listed. No initialization call is required.

| r5 | Operation | r0 input | r0 on success |
|---|---|---|---|
| 3646 | HALLOC | Positive word count | Packed 27-trit handle |
| 3647 | HFREE | Live packed handle | Unchanged, now stale |
| 3648 | HLOAD | Live packed handle | Unchanged |
| 3649 | HSTORE | Live packed handle | Unchanged |
| 3651 | HRESERVE | Live scalar array handle | Unchanged |

HRESERVE takes a signed minimum element capacity in r2 and the expected
positive scalar tag (1 through 29) in r3. Both operands and the selector
are full signed 27-trit words. Selector 3650 remains invalid. Success
preserves all registers except r1, including every copy of the handle.
The length, signed tag and live values are unchanged. A request at or
below capacity succeeds without shrinking. Growth reserves exactly the
requested capacity, even when relocation is necessary.

Check the handle first (MemoryBounds), then the three-word minimum header
size (InvalidAllocationSize), then the expected tag and stored magnitude
(BufferTypeMismatch). Reject inconsistent length, capacity or extent size
and negative requests with InvalidAllocationSize before considering a
no-op. Growth on a fixed array traps IndexOutOfBounds. Architectural,
contiguous space and physical frame limits trap MemoryLimitExceeded.
A guest fault preserves storage and accounting. The [growth contract](ternary-vm-v5-array-growth.md)
describes the temporary space needed. The call costs one VM step
regardless of the number of host page scans and writes.

HLOAD and HSTORE use r2 as a signed zero-based word offset. HLOAD replaces r3 with the full 27-trit word. HSTORE copies all of r3 into the addressed word and preserves r3. Both preserve r2 and r5. Validate the handle first (MemoryBounds), then check the full offset against the allocation length before narrowing (IndexOutOfBounds). A neighboring allocation on the same page grants no access.

A read of a nonresident page returns zero without allocating. A first write, including zero, needs a frame. If none is free, the store traps with MemoryLimitExceeded. Resident writes still succeed. Failed calls leave r1 and r3 unchanged along with the other registers, mappings and payload.

HALLOC checks the full word before narrowing. Nonpositive counts trap with InvalidAllocationSize. Insufficient contiguous space or unavailable handle slots trap with MemoryLimitExceeded. Reservation alone requires no physical frame. HFREE checks identity and generation before releasing the entire block. Null, malformed, unknown and stale handles trap with MemoryBounds. A handle is an allocation identifier within this machine, with no guarantee of unforgeability.

Decoded SYS services other than 13 and unknown selectors trap with InvalidSystemCall. No legacy monitor fallback occurs. Faults preserve the input registers and PC under the rules above.

Assemble the following words and wrap them in a v5 image as in the stack example. The program reserves 730 words, stores and retrieves −42 on the second page, then frees the block. Only one heap frame is needed. At HALT r3 still holds −42.

```asm
LI r0, 730
LI r5, 3646
SYS 13
LI r2, 729
LI r3, -42
LI r5, 3649
SYS 13
LI r3, 0
LI r5, 3648
SYS 13
LI r5, 3647
SYS 13
HALT
```

## M1D-E4 isolation and fault tests

ExpandedVmMemoryIsolationTests fills the pool entirely through guest execution. Three image pages, one stack page and 725 resident heap pages use all 729 frames. A second page in the last allocation remains nonresident. Separate runs release exactly one frame and force its reuse across regions. The first write targets a different word from the old payload so a subsequent read can detect a missing clear.

For SYS 13 transfers, check the selector, then the live handle, then the signed offset, then frame availability. For raw stores, region permissions precede capacity. A failing instruction consumes one step and leaves the faulting PC and input state intact. Further steps are inert. Identical handle words can name independent allocations in different machines. The tests check separate machine state and make no claim of process isolation inside a single machine.

## M1D-E5 guest memory differential tests

ExpandedVmGuestMemoryStressTests generates each program and its expected checkpoints before VM execution. The model searches gaps between live blocks, stores payloads by allocation and models the stack as a flat array. It uses neither production allocator nor page table. The VM runs encoded v5 instructions. Only heap calls and stack operations count toward the workload. Load-immediate setup, final HALT and inspection are excluded from that count but every executed instruction still consumes a VM step.

Each program has 1,000 operations, seven image pages padded with HALT and a four-page stack limit. After each operation the test compares registers, instruction count, PC, SP, live allocation and word counts, mappings, resident frames, free frames and trap outcome. Final checks also inspect surviving written heap words. The model covers the small positive identifier and generation fields reached by these traces. It does not test generation rollover.

RoutineDifferential runs 20 programs with seed 12345. MillionOperationDifferential uses seeds 17, 729, 2026 and 531441 with 250 programs each. For every group of ten, one program exhausts frames in shuffled order, two use stale handles after identifier reuse, two use invalid heap offsets, two cross stack bounds and three halt normally. A trap ends its program. To reproduce a checkpoint mismatch, rerun the same test on the same .NET runtime using the reported seed, zero-based program number and one-based operation number. The random stream continues across programs within each seed.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmGuestMemoryStressTests
```

## Acceptance cases for implementation

| Stage | Fixture | Required observation |
| --- | --- | --- |
| B | 4097 words, entry 4096, HALT there | 6 image frames, 723 free, one step, PC 4096 |
| B | 730 words, entry 729, LI then fall through | PC 730 after LI, invalid fetch on attempt two |
| B | 531441 words, HALT at 531440 | Loads with zero free frames and halts |
| B | Version 4 with 4097 words | Still rejected. Existing v5 rejection by the legacy machine remains tested |
| C | 730-word image, LD at 729 and 730, ST at 0 | Last word readable, padding denied, image unchanged |
| C | Effective addresses −1 and N | Both fault without wraparound |
| D | SP at N, grow two words, write both, pop one and regrow | Popped word zero, surviving word unchanged |
| D | SP at S, grow one more word | StackBounds with unchanged state |
| D | Maximum image, grow by one, read then store zero | Read returns zero, store traps, mapping remains nonresident |
| E1 | One image frame, one resident stack page, 727 resident heap pages | Next first write fails. In a second run, release one exclusive heap page before the write and verify success |
| E1 | Two live allocations share a page | Raw LD/ST denied, handle bounds enforced, freed range zero on reuse |
| F–G | Compile selected programs and compare with reference execution | Record outputs, traps, budgets, skip reasons and source provenance |

Run new tests separately and the full Release suite. Preserve the M1C evidence archive. Record any expected change in test counts. The baseline external simulator skip is unrelated to v5.

## Design references

OSTEP [chapter 6](https://pages.cs.wisc.edu/~remzi/OSTEP/cpu-mechanisms.pdf) motivates controlled entry to privileged services. [Chapter 13](https://pages.cs.wisc.edu/~remzi/OSTEP/vm-intro.pdf) distinguishes the program address space from backing memory. [Chapter 15](https://pages.cs.wisc.edu/~remzi/OSTEP/vm-mechanism.pdf) motivates access checks during translation. [Chapter 18](https://pages.cs.wisc.edu/~remzi/OSTEP/vm-paging.pdf) explains pages and frames. The numerical split, permissions and staged executor are TRIAD proposals.
