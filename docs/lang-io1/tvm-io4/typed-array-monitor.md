# TVM-IO4: typed numerical array monitor extension

`--typed-entry` now admits one-dimensional buffers of `bool`, `trit`, `ti<1..27>` and `tf<21,6>`.
Existing scalar and text tags, image version 2, instruction encoding, and `--monitor-entry` are unchanged. Older VM implementations will reject these new request tags; they are not silently compatible with new array images.

## Transport

One argument per line, preceded by the decimal argument count. The CLI `run image.tvm -- '[1,2]' '[]'` supplies that count automatically. Each array is a strict single-line JSON array. Boolean elements are JSON booleans. Integer/trit elements are signed decimal JSON integers. F27 elements are fixed-point JSON numbers or JSON strings `"nan"`, `"+inf"`, `"-inf"`. No exponent notation, quoted finite numbers, nested arrays, objects, null, or implicit coercions. Empty arrays take their type from the compiled entry signature. Existing scalar and JSON-quoted text transport is unchanged.

## Monitor service and memory

Existing `SYS 13`, selector 2917 (`r5`). `r2` is the request tag, equal to 20000 + the existing buffer element tag (1 bool, 2 trit, 101..127 integer widths, 15382 F27). `r3` is the current bump heap end or managed heap ceiling. Each array token is bounded to 32,768 UTF-16 code units; no more than 4094 elements can fit even in an otherwise empty 4096-word address space. Check all elements with the scalar parser before guest allocation; exact F27 conversion and canonical payload validation are unchanged. The actual code, frame, live allocations and allocator metadata may lower the usable limit. A malformed value is status 1, out-of-range value 2, and input limit 3 in r1 (generated entry exit 16, 14, 17 respectively). Wrong count is exit 15. No per-element diagnostic index is added in this profile. Oversized inputs may be rejected before inspecting individual elements.

Guest buffer layout is identical to existing buffers: word 0 length, word 1 existing element tag, words 2.. length+1 canonical element words. Every successful argument gets a separate allocation, even equal arrays and empty arrays. The two header words count against the heap. On success r0 receives address, r2 generation in managed modes, r3 new bump end or unchanged ceiling; r1=0. The compiler converts to compact handles when appropriate and installs entry owners before running TIR. Ownership-slot modes release previously installed owners on later argument rejection; bump and plain managed modes preserve existing lifetime semantics and VM instances are invocation-local. No user TIR runs before all declared inputs have been accepted. A monitor IO failure or invalid guest heap pointer remains a machine trap.

The profile does not support char/string arrays, arbitrary float formats, nested arrays, array return values, or expanded RAM. It does not change legacy compiler output for parameterless or old monitor programs. The compact-buffer and packed-allocator routes use the existing buffer services; no new guest arithmetic instruction is needed.

## Verification

New `TypedArrayEntryTests` exercise all integer widths, physical descriptor/payload, exact F27 specials and subnormals, native arithmetic, source copy semantics, independent entry allocations, empty arrays, limits, invalid unused elements, all six memory profiles and previous capability rejection. `tests/cli/verify_tvm_io4.py` is a separate 90-case process suite (30 per bump/compact/packed), with fixed image hashes and raw commands. Historical verification scripts and evidence are not altered. Local execution is required before claiming the suite passed.
