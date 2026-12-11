# UTF-9T scalar traversal (experimental VM extension)

The immutable UTF-9T descriptor and SYS 7 remain unchanged. Character values are
Unicode scalar numbers (0 through 0x10FFFF excluding surrogates), held in one
27-trit VM word; the logical scalar needs 14 nonnegative balanced trits. Strings
remain descriptor pointers. Character arrays and text return values are deferred.

| Service (v2) | Inputs | Successful result |
| --- | --- | --- |
| SYS 8 | r0 descriptor, r3 exclusive heap end | r0 scalar count, r1=0 |
| SYS 9 | r0 descriptor, r2 zero-based scalar index, r3 heap end | r0 scalar value, r1=0 |
| SYS 10 | r0 Unicode scalar value | one output line, r1=0 |

These extend the existing SYS field with high=1, low=-1,0,1 respectively;
services 1–7 retain their encoding. Old readers do not support the extension.
Count and indexing validate the descriptor bounds, encoding ID, counts, every
sequence and padding before returning a value. Malformed content traps
InvalidEncoding, out-of-range indices trap IndexOutOfBounds, invalid spans trap
MemoryBounds. SYS 10 rejects invalid scalar values before host output. Other
registers and RAM are unchanged by these services. I/O errors follow SYS 7.

The backend supports TextConstOp for char, TextCountOp, TextAtOp, and printing
char. A ti<40> count result fits a VM word because the RAM capacity bounds it;
general ti<40> arithmetic and loop parameters remain unsupported. Source
comparisons require matching widths, so the example uses a fixed ti<12> loop
bound instead of mixing a ti<12> index and a ti<40> count. String comparison and concatenation are covered by [the subsequent extension](ternary-vm-text-binary.md). Interpolation and character arrays remain out of scope.

## Traversal research baseline

Utf9TTritTraversal reads the three control trits directly from TritNumber at
positions 8, 17 and 26. It reconstructs only eight-trit payloads with host
integer arithmetic. ScalarStartMask uses host bit masks and PopCount; this is
not a native hardware operation. Validation scans the whole string; indexing
then skips whole words using scalar-start counts. No UTF-16 intermediate or
binary conversion of whole payload words is required. The reference library
remains independent and unchanged. This implementation is a functional baseline,
not a speedup claim. Each monitor call counts as one VM instruction, regardless
of the number of words traversed. Future work should instrument actual trit reads,
validation costs, and word skips, then compare dedicated hardware alternatives.
