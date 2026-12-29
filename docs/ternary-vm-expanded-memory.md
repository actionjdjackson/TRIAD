# M1C-C2: Demand-zero memory

Experimental single-threaded subsystem, not connected to v5 execution.
Map and Unmap require page-aligned logical word addresses. Read and Write
accept any valid logical word address. Unmapped access throws; nonresident
reads return a 27-trit zero without consuming a frame. Every first write,
including zero, consumes a frame. TryWrite returns false only on physical
exhaustion; invalid requests throw. Write throws InvalidOperationException
on exhaustion. Existing resident writes remain possible at exhaustion.

The private page table and frame pool enforce exclusive frame ownership:
resident mappings equal allocated frames. Unmap reclaims backing and empty
leaf tables. Reused frames are zero initialized. Lookup is diagnostic only.
No eviction, swap, permissions, concurrency, guest handles, or TLB yet.
Host allocation failures are not modeled guest page faults.

OSTEP chapters 18, 20 and 21 motivate the separation of translation,
physical backing, and residency. The demand-zero behavior is a simulator
mechanism, not evidence of a ternary-specific performance advantage.
