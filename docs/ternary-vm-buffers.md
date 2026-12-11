# Checked VM buffer contract

This milestone lowers validated TIR `mem.alloc`, `mem.len`, `mem.load`, and
`mem.store` through existing VM integer, branch, load/store, and trap instructions.
It accepts bool, numerical trit, ti<1..27>, and tf<21,6> elements. Counts, indices,
and length results must be ti<1..27>. Other widths/formats fail compilation.

## Representation and lifetime

RAM remains 4,096 words. Code occupies [0, codeWords); the fixed spill/edge-staging
frame occupies [4096-frameWords, 4096). A bump heap starts at codeWords and grows
up to (but never into) that frame. r7 is the next free heap address; r6 is the
exclusive heap limit; r8 retains the TIR instruction budget. There is no free,
garbage collection, or allocation reuse during execution.

A handle is the address of a two-word descriptor followed immediately by data:

| Offset | Meaning |
| --- | --- |
| 0 | Nonnegative length |
| 1 | Exact element-type tag |
| 2 + i | Element i, one word |

Tags are bool=1, trit=2, ti<N>=100+N, and tf<P,E>=10000+256*P+E.
Float tags preserve both parameters; only tf<21,6> is enabled. Future formats
need defined word packing, zero initialization, and instruction support before
being accepted. A tag alone does not enable arithmetic in another format.

Every allocation consumes length+2 words, including empty allocations. Distinct
allocations never alias. Copies of a TIR handle (including block arguments) do
alias. Handles cannot be fabricated, converted to numbers, or returned as a
scalar program result. The compiler's typed-SSA validation is the trust boundary;
this is not a capability-security scheme for arbitrary hand-written assembly.
Raw LD/ST and writable code retain their existing machine semantics.

## Checks and effects

Allocation checks a negative count first, then available heap words, before any
header, data, or cursor mutation. Counts are compared at their full supported
width before address arithmetic. Scalar cells initialize to numerical zero;
float cells initialize to canonical F27 zero (m=0,e=-364), not raw word zero.
Initialization consumes machine instructions but the allocation counts as one
TIR instruction. Machine-budget suspension may occur during initialization;
resuming the same machine completes it before the next TIR operation.

Load/store verify the descriptor's element tag, then require 0 <= index < length
before forming an address or touching a cell. Stores preserve bits and do not
round floats. mem.len checks the destination integer width. All allocated
buffers remain live until execution ends. Repeated empty allocations eventually
exhaust memory. The VM's physical limit includes descriptors, code, and spills;
it is intentionally distinct from the interpreter's configurable cell and
allocation budgets.

TRAP 10 = InvalidAllocationSize; 11 = MemoryLimitExceeded;
12 = IndexOutOfBounds; 13 = BufferTypeMismatch. Existing trap codes and profiles
remain supported. Type-mismatch traps defend descriptor consistency; validated
compiled programs cannot normally reach them. On a failing access the cell is
unchanged. On a failing allocation the heap is unchanged. TIR budget checks
precede the entire operation, preserving trap order.

## Acceptance criteria

- Integer and F27 zero initialization, first/last-element loads/stores, exact
  float special-value preservation, and independent allocations.
- Handle aliases and cyclic block arguments preserve identity across loops.
- Empty buffers have length zero and reject every index.
- Negative/full-width huge counts and indices trap before narrowing/overflow.
- Length conversion overflow remains ArithmeticOverflow.
- Exact heap fit succeeds; the next allocation fails without writing code,
  spilling into the stack, or altering existing allocations.
- Repeated allocations (including empty allocations) exhaust the heap.
- TIR and VM budgets remain separate; suspension during initialization resumes.
- Unsupported formats, wide integer elements, text, concatenation/slicing, and
  buffer returns are rejected. Basic source value-copy semantics use mem.copy;
  push/pop and general wide arithmetic are still unsupported.
- Differential cases compare values and semantic traps with the interpreter;
  physical heap exhaustion is tested against the VM layout itself, with matched
  interpreter budgets where meaningful.
