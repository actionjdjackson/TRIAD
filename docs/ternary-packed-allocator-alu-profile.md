# Phase 4D.3 — Packed metadata ALU profiling

`PackedTernaryHeapAllocator.AluProfile` and `TernaryVmMachine.MetadataAluProfile` are optional detached snapshots of logical codec and accounting work. They are null when profiling is disabled or no packed managed heap exists. `run --packed-allocator --profile` emits `METADATA alu` and ten `METADATA aluOperation` rows. Existing memory and algorithm reports are unchanged. No guest instruction, memory layout, allocation policy or compiler change is introduced.

The per-operation scopes from Phase 4D.2 select an optional instance-local counter sink; codec overloads receive that sink explicitly, including nested codec calls. Scope disposal restores the previous sink on success or exception. There is no static or ambient profiling state. Totals are the sum of the ten operation rows by construction, not an independent measurement. Inspection scopes suppress both existing counters and the ALU sink. Public standalone codec calls outside the allocator remain uninstrumented.

## Counter contract

- `descriptorEncodes`, `descriptorDecodes`: attempted full Pack/Unpack calls, including repeated validation decodes within reference updates. Partial field updates are not full encodes.
- `descriptorValidations`, `wordValidations`: attempted semantic block predicate and individual descriptor word shape checks. Reserved-field checks are represented by extraction work, not extra semantic block predicates. Global padding checks and heap-wide invariant predicates are not included.
- `fieldExtractions`, `extractedTrits`, `fieldInsertions`, `insertedTrits`: completed calls to TritFieldAlu and sum of requested field widths, including state and reserved-field extraction. Direct construction of the full generation-low word is limb encoding, not field insertion.
- `limbEncodes`, `encodedTrits`, `limbDecodes`, `decodedTrits`: completed centered-residue conversions and semantic widths. Includes global words and descriptor unsigned fields, excludes signed state/reserved fields, initial zero-fill and host inspection. A global high limb counts 13 semantic trits, even though the simulator converts a padded 27-trit word.
- `referenceArithmetic`: completed managed reference increments and nonfinal decrements. `generationArithmetic`: completed checked generation increments. `counterArithmetic`: completed checked wide accounting additions for allocation, reclamation, reclaimed words and failures; excludes narrow live/count arithmetic, index math, recombination, radix conversion internals and comparisons. Successful arithmetic may precede a later failure; it is not a committed mutation counter.

These are logical work categories, not disjoint cycles, transistor activity, or host instruction counts. Routing and conversion may overlap, and no sum of these categories is a physical ALU cost. This phase does not count every arithmetic primitive in the C# implementation. Memory and algorithm counts must still match Phase 4D.2 for an unchanged guest image.

A valid full descriptor pack performs six insertions covering 50 trits and six limb encodes covering 76 trits. Unpack performs eight extractions covering 81 trits and six limb decodes covering 76 trits. These relationships are testable independently of host timing.
