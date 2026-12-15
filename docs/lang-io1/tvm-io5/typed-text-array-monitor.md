# TVM-IO5: Typed character and string arrays (experimental)

Extends typed monitor v1 without changing image version or instruction encoding. Requires the new VM binary; older binaries reject the new tags. No change to `--monitor-entry` or prior numeric/text tags.

## Capability boundary

- `[char]`: `--typed-entry` in all six existing heap profiles. A word is a Unicode scalar, not a UTF-16 code unit; default value U+0000.
- `[string]`: `--typed-entry --compact-buffer`, using the ordinary compact allocator or `--packed-allocator`. Other profiles reject the signature explicitly. String-buffer instructions in this profile support allocation, copy, length, index, store and print. The existing unsupported buffer concat/slice/interpolation and wide loop-index lowering are not implemented by this change.
- Scalar string or array returns and arbitrary additional float formats remain outside IO5.

## Transport

JSON array of JSON string tokens; empty arrays are legal. Character elements must decode to exactly one Unicode scalar; string elements can contain any valid scalar sequence, including NUL, supplementary scalars, and combining sequences. No normalization. Both malformed raw UTF-16 and malformed escaped surrogate pairs are rejected. Token bound 32,768 UTF-16 units. Array and nested text allocation share the existing 4096-word guest RAM envelope. Error codes remain 14 range, 15 count, 16 parse, 17 limit. All arguments are bound before user instructions execute.

## Guest layout and ownership

New typed request tags 20003 and 20004. Existing buffer descriptor `[length, element tag, ...]` uses tags 3 (char) and 4 (string). Char cells contain scalar words. String cells contain a single packed generation-checked heap handle (8 address trits, 19 generation trits) to a standard immutable UTF-9T object. The VM keeps a host-side set of live string-buffer allocation identities to distinguish compound objects from ordinary buffers and text. This is a simulator metadata extension, not an all-ternary allocator implementation or a hardware ABI.

Each cell owns one reference. Load borrows; compiler installs a retained owner before dropping the source buffer. Copy allocates a separate descriptor and retains each child. Store retains the incoming reference before dropping the outgoing one (including self-assignment). Default string elements each receive an ordinary empty text allocation. Final buffer release releases its children. Partial input allocation rolls back parent and every installed child; later invalid input uses the existing entry-owner cleanup. Pinned literals remain pinned according to the existing semantics. As in earlier VM versions, arbitrary guest traps preserve machine state rather than providing universal stack unwinding; no claim of complete trap-time cleanup or isolation from malicious handcrafted guest programs.

Printing uses the TIR literal spelling (quoted arrays, escaped control scalars); scalar string/char printing remains unchanged. Existing code-size, RAM, and VM/TIR step budgets remain in force.

## Acceptance

Run `TypedTextArrayEntryTests`, full .NET tests, IO3 and IO4 regressions, and `tests/cli/verify_tvm_io5.py`. The new suite checks 68 invocations (36 char, 32 string), one capability rejection, unchanged image hashes and normal/rejected-input managed heap reclamation. C# compilation and execution are required before accepting this milestone.
