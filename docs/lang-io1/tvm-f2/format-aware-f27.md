# TVM-F2 v1: two formats in the 27-trit word

Status: experimental implementation; local .NET compilation and execution acceptance pending.

## Numerical model

Both formats use balanced exponent followed by balanced significand; a finite
value is `m * 3^(e-(P-1))`. The existing TRIAD format rules, canonical zero,
gradual underflow, special encodings and two nearest tie policies apply. No
binary floating-point conversion is used. The ALU already accepts a format
parameter; F2 routes each floating instruction to that same ALU. Explicit
format conversion uses the ternary digit-integer ALU rounding path, not a
host IEEE float or a bit reinterpretation. The reference rational implementation
continues to serve literal construction, runtime input conversion, display and
test expectations.

| ID | Type | Exponent trits | Significand trits | Finite exponent bounds | Tag |
|---|---|---:|---:|---|---:|
| 0 | tf<21,6> | 6 | 21 | -364..363 | 15382 |
| 1 | tf<18,9> (`float`) | 9 | 18 | -9841..9840 | 14617 |

Highest exponent denotes NaN and signed infinities as before. Raw integer zero
is not canonical float zero. Both formats occupy one word, including each array
element. Registers are raw words, not dynamically tagged values: the compiler
chooses instruction formats using validated TIR types. Arbitrary hand-written
assembly can reinterpret words, and canonical validation is not a proof of
original type provenance. No automatic mixed-format arithmetic is introduced.

## Image and instruction extension

Version 4 is required for format ID 1 or explicit cross-format conversion.
For float opcode 26, trit offset 14 (zero-based, most significant first) is the
format selector: 0 is the legacy layout, + is range layout, - is reserved.
Offsets 15..26 remain reserved zero. Existing mode/function/register fields
remain unchanged. Function 11 is FCVT: source format is the other member of
the two-format registry, destination is the selected format. Both directions
honor the instruction tie mode. Same-format TIR conversions emit no instruction.
The implied source format is deliberately restricted to this two-format version;
adding other formats needs an explicit source-format selector/version design.

Assembly suffix `.R` selects ID 1 on FLI, FADD, FSUB, FMUL, FDIV, FNEG, FCMP,
FCLASS, ITOF, FTOI, FCHK, FCVT. Unsuffixed names retain their old meaning except
new FCVT (range to precision); FCVT.R converts precision to range. Assembler
automatically selects v4 for these new mnemonics; source compiler selects v4
whenever the validated program contains the range format, even if no arithmetic
is performed. Versions 1–3 cannot decode new selectors/functions. Compiler
emission for legacy-only types is intended to remain identical; verify using
frozen prior image hashes before closing acceptance. Version 4 can contain the
old instructions and trit-field instructions. Result metadata selects `result
tf<21,6>` or `result tf<18,9>`; raw integer results remain unchanged. The older
VM will reject the new image header rather than silently execute it.

## Runtime transport and heap

Use existing `--typed-entry` and `run image -- args`. Range scalar tag 14617,
array request tag 34617 and stored element tag 14617 follow the existing type
tag formula. Old precision tags remain unchanged. Typed entry exact finite
conversion rejects magnitudes beyond maximum finite, nearest-even-rank rounds
admissible decimals and preserves canonical special values. JSON numeric arrays
and quoted special values retain the old bounded transport syntax (no scientific
notation at the monitor boundary). SYS 4 retains precision float printing;
SYS 13 extended selector 2918 prints range float. Existing format/array
services dispatch using the supplied element type tag. Range tags and the new
print service are accepted only in v4. Array allocation uses format-specific
canonical zero and retains existing allocator and ownership rules. No changes
to RAM size, instruction width, register count or text ABI.

## Acceptance

- Run `FormatAwareFloatTests`, then all .NET tests. Includes exact raw word
  checks against the reference, 392 arithmetic cases, both conversion directions,
  finite boundaries, subnormals, predicates, integer conversions, malformed
  encodings, mixed-format execution and six array memory profiles.
- Build VM Release, run `tests/cli/verify_tvm_f2.py --out TestResults/tvm-f2-r1`.
  24 cases per bump, compact and packed profile; 72 total. Verify image hashes,
  headers, result metadata, diagnostics and managed heap cleanup.
- Rerun IO3, IO4, IO5 and IO1D using fresh output directories. Compare previous
  source/image hashes to the IO5 acceptance evidence for identical source and
  compile options. Preserve original evidence, don't overwrite.
- Investigate the pre-existing skipped test. Record actual test counts, git
  revision, host/toolchain versions and raw evidence before marking complete.

Scope limits: only two registered layouts, not arbitrary tf<P,E> partitions;
no automatic promotion, runtime format inference or multiword floats; no
new memory-size, array interpolation or wide loop-index changes. Simulator
arithmetic is not a physical hardware claim. Benchmark costs at extreme
exponents separately; the wider exponent domain increases possible work.
