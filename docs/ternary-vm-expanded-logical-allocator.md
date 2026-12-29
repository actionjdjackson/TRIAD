# M1C-D1: Logical extent allocator

Hypothesis: a word-granular first-fit allocator can reserve the entire 18-trit logical space without allocating physical frames or per-word metadata. Adjacent free extents coalesce; external fragmentation can still prevent allocation despite sufficient total free words.

The configurable half-open range defaults to [0, 387420489). Allocation returns a base address or false with -1; nonpositive sizes throw. Release requires an exact live base. ContainsLiveSpan checks positive spans contained within one allocation, including interior addresses. FreeWords, LargestFreeExtent and extent counts expose fragmentation; ValidateInvariants checks exact partition and accounting. Empty ranges are valid.

Sorted host dictionaries are authoritative experimental metadata, not modeled ternary RAM. First-fit and neighbor searches are linear in free extent count; dictionary updates are logarithmic. No physical pages, permissions, generation handles, reference counts, pinning, concurrency or guest integration are implemented here. Raw addresses are privileged internal tokens, not safe guest references: reuse can revive a stale raw address. D2 must add identity protection before guest exposure. Existing legacy allocator contracts remain unchanged.

Verification: full logical capacity, fragmentation, two-sided coalescing, bounds, invalid requests, and 20,000 seeded operations against an independent word bitmap. Run `dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmLogicalAllocatorTests` then `dotnet test -c Release`. No native hardware performance claims.
