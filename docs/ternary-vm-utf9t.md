# TernaryVM UTF-9T literal/output extension (experimental)

This extends the UTF-9T v0.1 reference library to the version-2 VM. Earlier
integer, float, bool and buffer services retain their encodings and behavior.
No new language syntax or TIR instructions are introduced. String-valued
TextConstOp, SSA branch arguments and selection use a word-sized pointer;
PrintOp on string lowers to SYS 7. Text concatenation, interpolation,
char, string arrays, indexing, equality, and text return values remain outside
this milestone. The compiler continues rejecting unsupported operations.

## Memory and allocation

The immutable descriptor is [scalar count, encoding ID, code-unit count,
payload words...] in the existing heap. ID 1 is UTF-9T v0.1 **in this descriptor
namespace**, not the buffer element-tag namespace. Future encodings require
explicit dispatch and validation. Each payload word holds three 9-trit lanes,
least significant lane first; unused lanes are all-zero trits. Embedded NUL
is data. There is no normalization. The source compiler packs literal data
using TRIAD.Text and emits LI/ST instructions. At runtime each literal SSA
site allocates its descriptor lazily on first execution, checks available
RAM before writing, and caches its pointer in its spill slot. Subsequent
executions of that site reuse the immutable descriptor. Distinct sites are
not deduplicated. The generated program contains both the initialization
instructions and the runtime payload; code-size overhead is a baseline, not
an optimal constant-pool design. Hand-written assembly can mutate RAM;
immutability is guaranteed by supported source operations, not hardware.

## SYS 7 / WRITE_TEXT

Version 2 only. Existing extended service encoding uses signed two-trit low
field at positions 3–4 and high trit at position 5: 7 = -2 + 9*(+1).
Versions 1 and 2 retain their original image layout; older v2 readers do not
support SYS 7. r0 points to a descriptor; r3 is exclusive heap end. r1 = 0
on success. Other registers and memory are preserved. The monitor validates
the descriptor and full payload against image end, heap end and stack pointer
before reading or writing output. Invalid memory spans trap MemoryBounds;
unsupported encoding ID, counts, padding or malformed UTF-9T trap
InvalidEncoding. This validates a span, not allocation provenance for raw
assembly. Strict decode occurs before a single WriteLine, so malformed data
cannot print partial text; host I/O errors may still partially write and trap
MonitorIoError. Host-side UTF-16 strings are constructed only for presentation.
The monitor charges one VM instruction per call; host decoding work varies
with length. Do not treat this as a physical cycle count or a native ternary
text acceleration result.

## Research seams

Keep the encoding ID, abstract TIR semantics, and reference codec separate.
Future work: data-section literal pool, native trit extraction, control trit
masks at positions 8/17/26, parallel start detection, indexed traversal,
streaming validation and alternative balanced ternary encodings. Benchmark
logical trits, host storage, code size, RAM traffic and traversal separately.


See [ternary-vm-text-traversal.md](ternary-vm-text-traversal.md) for the subsequent character, count and indexing extension; it supersedes the earlier exclusions for these three operations.
