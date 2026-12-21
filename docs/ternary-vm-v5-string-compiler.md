# Expanded v5 scalar string compiler integration (C4J-B1B)

This increment uses the existing opt-in C4J-B1A protected string ABI.
Both backend Compile overloads and ExpandedVmMachine must receive
enableStringServices: true; the backend additionally requires expandedV5:
true. The CLI and default target behavior are unchanged. No new selectors
or image-format changes are introduced.

## Supported operations

- TIR string text.const, text.count and text.at, including the corresponding
  existing source lowering; count widths up to 27 trits retain checked
  overflow, and ti<40> count definitions are admitted as bounded
  single-word results (not general wide arithmetic, parameters or returns).
- Immutable reference forwarding through ordinary slots, block arguments
  and eager tselect3; no clone is performed by aliasing.
- Existing scalar char operations and primitive/char/float arrays remain
  available. C4J-B2 extends this target to string comparison, concatenation,
  and slicing; see [string operations](ternary-vm-v5-string-operations.md).
  Formatting, print, string returns, typed string entry and arrays of
  strings are still gated.

## Lifetime and staging

The compiler encodes a string literal into canonical UTF-9T at compile
time. Each nonempty literal SSA definition has a unique permanent slot
in the uncolored spill frame. Demand-zero stack initialization makes
that slot null until its first executed visit. Both negative and positive
packed references indicate a cache hit. On a miss:

1. Reserve ceil(code-unit count / 3) temporaries below the permanent frame.
2. Store nonzero packed payload words, leaving zero words demand-zero.
3. Set r0 to scalar count, r2 to code-unit count, r3 to zero and invoke
   SYS 13 selector 3655.
4. Pop staging before publishing the returned handle into its home.

All-zero packed payload words are still valid data, not empty strings.
The empty literal is a canonical zero reference with no staging or heap
allocation. Untaken literal sites allocate nothing. Identical literals
at distinct sites have independent caches; this is not global interning.
The reported StackWords includes the permanent frame plus the largest
single literal's staging extent (conservative peak logical stack words,
not resident pages).

Hypothesis: repeated execution of the same reachable literal site requires
one heap construction rather than one construction per iteration. Cache
lookups and TIR budget charges still occur on every execution. No wall-clock
or physical-hardware improvement is claimed. This stage deliberately keeps
each constructed string live until the machine is discarded, including
when protected array static reclamation is enabled. There is no runtime
string retain/release, deep-copy or general object-graph policy in this
patch; ownership and reclamation require a subsequent increment.

## Validation

Targeted differential tests compare the TIR interpreter with the
serialized/reparsed v5 VM image for source access, loops, aliases,
branch/selection edges, independent sites and sparse multi-page staging.
Trap tests exercise narrow count overflow, invalid scalar indices and
instruction budgets, as well as unsupported target/operation gates.

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmStringCompilerTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmStringServiceTests
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

C4J-B2 adds comparison, concatenation and slicing, followed by
ownership-enforced scalar and string-array integration. Execution tests
require .NET 10; patch applicability alone is not execution evidence.
