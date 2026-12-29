# C4J-A: immutable UTF-9T string object foundation

Author-approved direction: immutable UTF-9T strings, one-word generation-
checked handles, string arrays containing handles rather than inline text,
and staged reclamation. This checkpoint implements only the heap foundation.
The next checkpoints must expose the typed object services and compiler
lowering, then array operations and growth. Retain compiler-managed string
objects for the lifetime of the execution initially; reclaim them only
after ownership across aliases, copies and array mutations is verified.

## Modeled representation

The all-zero 27-trit reference represents the unique empty string, with no
allocated object. Nonempty strings are immutable by the typed contract.
They occupy an exactly sized protected heap extent:

| Word offset | Value |
| --- | --- |
| 0 | Unicode scalar count |
| 1 | UTF-9T code unit count |
| 2 | String object marker 83 |
| 3 onward | Packed UTF-9T data, three 9-trit units per word |

The existing UTF-9T v0.1 reference codec defines validity, ordering, and
canonical padding. There is no host string dictionary or inline host
pointer in the modeled object. The scalar sequence is preserved without
Unicode normalization. Supplementary scalars may span word boundaries.
An all-zero **payload word** is not the empty-string sentinel: its three
occupied lanes each encode U+0CD0. A NUL character has its own distinct
encoding. Only a zero **reference** denotes the empty string.

Absolute tag 82 is reserved for future one-word string-handle array
elements (distinct from character arrays, tag 81). Reserve and adaptive
array growth do not yet admit tag 82. Marker 83 is a string object marker,
not an array element type.

## Primitive semantics

CreateString validates the input descriptor using the existing codec and
returns zero without allocating for the empty sequence. For a nonempty
sequence, a read-only first-fit probe checks logical extent and identifier
availability. A page-wise check counts nonresident pages containing header
or nonzero payload writes; all-zero payload words need no physical write.
Only after preflight succeeds is the existing allocator invoked. Failure
due to modeled logical, identifier, or physical limits returns
MemoryLimitExceeded without consuming an extent, frame, or handle
generation. No integer/float/char allocator fast path is changed.

ValidateStringReference, StringCount and StringAt check the generation,
marker, counts, exact extent, Unicode sequence and padding. The scanner
uses bounded host scratch storage, not a guest-sized host array. An invalid
reference traps MemoryBounds, a wrong marker BufferTypeMismatch, a malformed
descriptor or payload InvalidEncoding, and an out-of-range scalar index
IndexOutOfBounds. Full validation precedes indexing (as in the reference
codec). This is a correctness-first layer; repeated scans are not a claim
of constant-time scalar counts or indexing.

## Scope and verification

No new guest syscall, image format, source syntax or target default is
introduced in C4J-A. The raw heap read/write/release services are unchanged:
the new typed primitives alone do not seal objects against raw assembly
mutations or releases. Later lowering must ensure that ordinary typed
operations cannot mutate or prematurely free these objects. Reclamation
and any further enforcement must be verified before claiming support for
arbitrary string-handle array copies, stores, pop, reserve or adaptive push.

The regression cases cover empty handles, supplementary Unicode, sparse
zero payloads, frame/extent/identifier exhaustion, malformed encodings,
wrong tags, and stale generations. No performance claim follows until
end-to-end workloads have been measured.
