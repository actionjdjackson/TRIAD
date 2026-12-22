# D7C-2B-2G — identify the failing allocation check

Repeat the D2E standard matrix with the original private ZIP as a frozen
baseline. D2F identified the terminal system calls. Within adaptive atomic
accumulation, the requested suffix and its copy each occupy 4 + 20n
words. In 11 of 36 failed probes this exceeds pages * 729 - LiveWords
(seven logical and four combined copy failures). The remaining 25 have
sufficient total logical words. Neither contiguity nor physical availability
can be inferred from that total alone.

Run from the repository root after staging the patch.

```sh
python3 -B -m unittest discover -s scripts -p 'test_bulk_failures.py' -v
python3 -B scripts/run_string_bulk_research.py --mode pressure-standard \
  --pressure-baseline "$HOME/Downloads/TRIAD-string-bulk-pressure-standard-20261221-174550.zip" \
  --out "$HOME/Downloads/TRIAD-pressure-attribution-$(date +%Y%m%d-%H%M%S)"
```

The ordinary pressure audit runs first. The baseline option then checks
the exact original ZIP digest and compares parsed control, grid and
attempt records in order after removing only the new failure field.
Every recorded profile/plain outcome and previous counter must agree.
The wrapper includes the per-trap experiment/array-failures.csv and
attribution summary in its private output ZIP. Preserve failed runs.
Inspect source.diff and logs before sharing. Timing is outside scope.

A profiled failure snapshot describes the terminal rejected request.
The handle allocator checks identifier availability before first fit.
If available words are insufficient, record words. Otherwise failure
of first fit implies fragmentation. Relocation reuses its identifier,
and logical free space is sampled after rollback. A successful fallback
publishes no failure. For exhausted candidate sequences only the final
candidate is classified. Existing aggregate rejection counters remain
available. In-place appends request zero new extent words.

A frames result records the cold pages needed at the failed check and
the free frames then available. Staging cannot use detached pages.
Append includes staging in its cold count and credits frames that would
be released by detaching the old extent. A failed profiled copy finishes
its read-only page scan to measure total demand. Unprofiled copies can
still stop on the first excess page. A logical failure has no cold-page
estimate because no destination was selected. A frames result does not
establish that changing the growth factor could rescue the program.

Coverage is restricted to the six D2E services and allocation paths in
this matrix. Each probe creates a fresh machine and stops on a trap.
The diagnostic is not a persistent history for a reused heap. The audit
rejects missing or inconsistent evidence. No guest ABI, compiler
selection, allocation order or growth policy change is intended.
