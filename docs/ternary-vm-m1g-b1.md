# M1G-B1 · Encoded integer execution and first protected guest service

December 27, 2026. The author confirmed M1G-A passed and approved
reserving family 6 (4374–5102 inclusive). Separately approved:
CopyWords at 4375. This checkpoint moves the isolated P3 core from
synthetic decoded events to actual 27-trit instructions. Its bounded
hypothesis is that guest instruction execution and a protected copy
can share the existing precise-attempt and service-frame paths without
changing prior protection or memory semantics.

## Integer execution

M1 directly decodes the existing integer encoding (opcodes 1–25).
The decoder and processor do not reference the old VM assembly.
Opcode 0 and the not-yet-supported float extension (26) are rejected;
known malformed reserved fields or field bounds yield InvalidEncoding.
Existing scalar trap immediates retain their meanings. The execution
statuses are internal host-reference diagnostics, not a new guest
status-number ABI.

| Instruction family | Behavior |
|---|---|
| HALT | Stop at the halt PC, no extra step or implicit release |
| LI, MOVE | Scalar write or validated borrow-preserving reference move |
| ADD, ADDI, SUB, NEG, MUL, DIV, REM, MUL3, CMP | Checked balanced 27-trit bounds, truncating division and signed remainder; CMP returns −1/0/+1 |
| FIELD, CHECKWIDTH | LSB-indexed balanced field routing, checked insertion and signed width bounds |
| BR, BRZ, BRN, BRP | Relative to next PC; check taken target's exact executable extent |
| LD, ST, ADJSP, LDSP, STSP | Checked private logical address, rights and stack transactions |
| SYS, TRAP | Only reviewed service binding; precise existing explicit trap meanings |

Each admitted attempt costs one step, even when it faults. Budget is
checked before fetch. HALT sets a protected stopped state, does not
produce a fault, and cannot be recovered or scheduled. Trusted context
exit still consumes its owners. Fall-through can reach outside the
exact code extent; the next attempt faults unless budget stops it
first. Denials leave the faulting PC and preserve payload, bank and
SP. The previously existing synthetic tests remain trusted harness
interfaces, not guest instructions.

Raw reads of owning registers or stack slots are denied. Numeric
writes cannot replace an owner; a plain MOVE can validate and borrow
a live owner or borrow, and self-MOVE preserves ownership. A borrowed
numeric encoding may be observed as a scalar without granting any
object authority; arithmetic and raw loads/stores do not propagate
tags. Arithmetic inspects source registers in order, checks numeric
result bounds, then attempts destination overwrite. Stores inspect
data source before base/address; loads read the nonmaterializing source
before destination overwrite. Insertion checks source fits before
reading its old destination. No numeric instruction mints a tag.
Arithmetic is exact host Int128 reference computation, not modeled
ternary ALU work or latency.

## Guest binding: SYS 13, family 6 operation 1

| Register | Input |
|---|---|
| r5 | 4375 (CopyWords) |
| r0 | Source logical address |
| r2 | Destination logical address |
| r3 | Strictly positive word count |

All nine registers (including r1 and tags/owners) are preserved.
No alternate root can be named; both spans are in the saved caller's
private root. The dispatcher checks selector, count shape and operands
before protected entry. An owning input cannot be used as a numeric
operand. The continuation must be executable before effects.
The host frame is consumed synchronously through the same checked
return path as M1G-A; there is no guest-visible ticket, caller-supplied
output mask or extra guest step. CopyWords uses the existing overlap-safe
numeric copy transaction: source preflight before destination, pages
in address order, stage before destination frame publication. The
operation may read only permitted numeric words; writes reject code,
managed pages and owning stack slots. Failure traps precisely rather
than supplying an r1 status. Zero or negative lengths are invalid
requests; empty-span receipts remain deferred.

Other SYS IDs and selector numbers are unbound. The old raw bridge
2203 is explicitly denied with PrivilegeViolation. No fallback to
v1–v6, no reuse of legacy family 5, no automatic family-6 operations.
No new opcode, image version or source/compiler defaults.

## Verification

Independent Python encoder and arbitrary-precision arithmetic model,
seed 20261227, emits eight programs with 200 generated integer
instructions each and a final HALT. A C# replay loads the actual
encoded words, checks complete numeric register state, PC, attempted
steps, faults, and recovers through the trusted continuation after
each rejected instruction. The generated set contains 1,608 attempts:
1,427 successes, 37 arithmetic overflows, 137 divide-by-zero denials
and seven malformed width denials.

Deterministic guest programs exercise high-address raw access, a
branch loop, stack access and reclamation, opcode/encoding/trap
denial, halt and budget behavior, owner protection, last-word copy
denial followed by a valid copy, and rejection of an unbound selector,
zero/negative-length copy, invalid continuation, overlap and foreign-root
isolation, and last-frame rental failure followed by exact retry.

```sh
python3 -B verification/m1g-b1/generate.py |
  diff -u verification/m1g-b1/vectors.tsv -
python3 -B -m unittest discover -s verification/m1g-b1 -p 'test_*.py' -v
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~M1InstructionExecution|FullyQualifiedName~M1Processor'
dotnet test TRIAD.slnx -c Release
git diff --check
```

## Acceptance record

Linux x64 .NET 10.0.100: the official focused Release run passed
all 65 tests, including nine new encoded-execution tests, with zero
skips. All eight M1E-A/B/C, M1F-A/B1/B2, M1G-A/B1 Python fixtures
reproduced byte-for-byte; all 12 independent model tests passed.
The initially missing package cache was restored. An initial full
solution build caught MSTEST0037 on a new assertion; the assertion
was corrected to Assert.HasCount, and the repository test build and
focused execution succeeded thereafter. The test code correction
did not modify production semantics.

Unfiltered Release coverage across the solution run and the corrected
TernaryVm.Tests rerun: 2,213 passed, zero test failures, eight skips.
Per project: TernaryAlu 30; TernaryVm 1,041 (+1 skip); TIR 1,074
(+7 skips); TRIAD.Float 55; TRIAD.Text 13. Seven native-build/AOT
tests and the external simulator were environment-dependent skips.
This is aggregate coverage across the two invocations, not a claim
that the first solution command returned success. The author reported M1G-B1 passing on macOS on December 27, 2026.
No commit or tag was created here.

## Remaining boundary

See [M1G-B2A](ternary-vm-m1g-b2a.md) for subsequent float/runner integration.
Further service bindings remain a separate review gate;
M1H quota delegation, M1I shared grants and M1J modeled protected
metadata/P5 compatibility validation remain open. No M1 compiler
target, CLI executable, guest kernel code, OS, physical ternary timing
claim, or legacy regression acceptance is implied by this checkpoint.
