# Phase 3C: last-use reclamation (experimental)

`--last-use-reclamation` / `Compile(..., lastUseReclamation: true)` implies
managed heap and ownership slots for programs using reference allocations.
It leaves Phase 3B (`--ownership-slots`), Phase 2 (`--managed-heap`) and
legacy lowering selectable and unchanged. No new opcode, monitor service,
TIR instruction, or TIR instruction-budget charge is introduced.

## Lowering rules

- Each owning SSA reference home still holds an address/generation pair.
- Evaluate the complete operation, install its result (retaining a borrowed
  alias before replacing the old owner), then clear reference homes in
  `LastUses` and the `DeadDefinition` if present. Clearing means replacing
  the pair with (0,0) using existing SYS 13 selector 2195 in transfer mode.
- Do not clear a pinned literal's original cache home early: reexecuting its
  definition would otherwise create a new pinned allocation. Aliases to
  pinned objects can be cleared normally.
- On a branch, capture/retain all edge arguments and install all destination
  parameter homes before clearing edge-specific ending names. Exclude the
  successor parameter homes from that set because they now contain the new
  dynamic values, especially on a self-loop. Then clear unused successor
  reference parameters. Match Switch3 edges in less/equal/greater order,
  not solely by target label (distinct edges can share a target).
- Preserve names needed directly in the successor. Keep existing normal-exit
  cleanup as a conservative fallback. Scalar results are preserved at exit.
- Emit cleanup in deterministic spill-slot order. No automatic cleanup on
  trap, no ownership-transfer optimization, no raw-pointer generation checks,
  no change to unsupported reference-containing buffers or reference returns.

The original lifetime analysis conservatively counts every edge argument as
read. Therefore even unused parameters are staged before being discarded.
Every clear is a normal sequence of VM instructions; suspension between those
instructions is supported, but additional code and VM steps are expected.
Earlier reclamation can lower heap pressure while reducing available heap
capacity due to larger code. This is not an instruction-count optimization.

## Reproducible comparison

The existing compile option `--tir-max-steps` accepts an explicit TIR budget.
`--tir-budget` is now an equivalent alias; specifying both is rejected.
Default remains 100,000, with the same positive range as before. Runtime
`--max-steps` separately limits VM machine instructions.

```sh
dotnet run --project tools/TernaryVm -c Release -- compile examples/ternary-vm/last-use-stress.triad -o /tmp/phase3b.tvm --ownership-slots --tir-budget 5000000
dotnet run --project tools/TernaryVm -c Release -- compile examples/ternary-vm/last-use-stress.triad -o /tmp/phase3c.tvm --last-use-reclamation --tir-budget 5000000
dotnet run --project tools/TernaryVm -c Release -- run /tmp/phase3b.tvm --max-steps 30000000 >/tmp/phase3b.txt 2>/tmp/phase3b.log
dotnet run --project tools/TernaryVm -c Release -- run /tmp/phase3c.tvm --max-steps 30000000 >/tmp/phase3c.txt 2>/tmp/phase3c.log
cmp /tmp/phase3b.txt /tmp/phase3c.txt
cat /tmp/phase3b.log /tmp/phase3c.log
```

Record image words, frame words, peak live heap, allocations, reclamations,
largest free block, final managed words (live minus pinned), result and steps.
Prior user-reported Phase 3B benchmark: 100,000 iterations, 300,001 allocations,
300,000 reclamations, 34 peak heap words, 7 pinned words, zero managed words
remaining, 11,500,245 VM steps. Phase 3C measurements are pending. Code size
and budget encoding can affect exact reproduction; compare both modes built
from the same source and budget. Neither VM instruction counts nor heap words
alone establish a native ternary hardware advantage.
