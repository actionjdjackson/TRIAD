# Phase 4C.3 — VM allocator selection

The VM selects its allocator through the optional `usePackedAllocator` constructor argument (default false). Both allocator implementations implement `ITernaryHeapAllocator`; the existing internal live-span queries remain available for the differential tests. Selection is immutable per machine, and only an existing managed-heap initialization service (2194 or 2202) creates an allocator. Unmanaged images remain unmanaged. The heap ceiling, compact generation limit, guest RAM, stack, code protection and monitor ABI are unchanged.

`ReservedMetadataWords` and `ActiveMetadataWords` expose modeled packed storage on the VM; both are null before heap initialization or with the original allocator. These are occupancy observations, not metadata traffic counters. Protected metadata is not part of guest RAM or its existing profile counters.

The CLI accepts `--packed-allocator` on `run` and `benchmark`, not on `compile` or `assemble`. Duplicate flags are rejected. Packed selection is recorded as `ALLOCATOR kind=packed` on stderr; this identifies the requested backend even for an unmanaged image. Default output formats remain unchanged. The host benchmark forwards selection into every fresh machine, including warmups and both sides of `--compare-profile` (which still compares profiling, not allocators). Initialization requested by the guest is inside the timed execution region. No native hardware performance claim follows from host timing.

For example, from the repository root:

```sh
dotnet build tools/TernaryVm -c Release
dotnet run --no-build --project tools/TernaryVm -c Release -- compile examples/ternary-vm/buffer-copy-stress.tir -o /tmp/packed-allocator-smoke.tvm --compact-buffer --tir-budget 5000000
dotnet run --no-build --project tools/TernaryVm -c Release -- run /tmp/packed-allocator-smoke.tvm --max-steps 30000000 --profile > /tmp/original.out 2> /tmp/original.log
dotnet run --no-build --project tools/TernaryVm -c Release -- run /tmp/packed-allocator-smoke.tvm --max-steps 30000000 --profile --packed-allocator > /tmp/packed.out 2> /tmp/packed.log
cmp /tmp/original.out /tmp/packed.out
grep -v '^ALLOCATOR kind=packed$' /tmp/packed.log > /tmp/packed-comparable.log
diff -u /tmp/original.log /tmp/packed-comparable.log
```

Integration tests compare full guest RAM, registers, output, state, trap, instruction counts, ALU metrics, heap snapshots and all existing profile counters across suspended runs. Cases include legacy and compact ownership, pinned blocks, stale handles, reclaimed access, exhaustion, generation limits, stack collision, unmanaged execution and compiled text/buffer programs in all three compiler modes. CLI and benchmark selection are also tested. Run `dotnet test tests/TernaryVm.Tests -c Release --filter 'FullyQualifiedName~TernaryVmPackedAllocatorIntegrationTests'` followed by `dotnet test`.

Phase 4D will count protected metadata traffic separately. Phase 4E will extend the Python research matrix; the existing research script is unchanged and still uses the original allocator. The default host path now uses interface dispatch, so remeasure both backends at the same revision for timing comparisons.
