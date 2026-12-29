# M1C-D3: Protected demand-zero heap

ExpandedVmHeap owns the handle allocator and demand-zero memory. The public API accepts handles and word offsets, not raw logical addresses. Allocations are word granular. Every intersected page is mapped once and has an allocation-owner count. Reservation consumes metadata but no physical payload frame. Release unmaps exclusively owned pages and clears only the released span on resident shared pages; nonresident shared pages remain nonresident. Reads and writes resolve bounds and generation before accessing memory.

Normal logical or identifier exhaustion returns false without changing mappings. Physical exhaustion returns false from TryWrite; existing contents remain intact. Host allocation failures and concurrent access are outside this contract. No swapping, eviction, forged-handle protection, or guest instruction integration is provided. Legacy execution remains unchanged. Page mappings are eager metadata, payload residency is lazy. Large allocations therefore cost O(pages) metadata operations. D4 will audit shared-page accounting and reclamation further.

Verification: sparse million-word reservation, shared-page isolation across a boundary, physical exhaustion and recovery, nonresident shared release, and identifier capacity failure. Run ExpandedVmHeapTests and the full Release regression suite.
