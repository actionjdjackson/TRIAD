# M1D-F3C-E3D-C4H-C — Float array growth

Baseline: C4H-B, verified by the author on macOS ARM64 (1650 total,
1649 passed, zero failed, one existing skip). Extends protected single-word
float arrays for both tf<18,9> (float) and tf<21,6> (floatp). Tag 32,
floatr and new formats remain reserved.

## Hypothesis and recorded interface decision

The C4H-B array-only zero sentinel makes storage geometry independent of
the mathematical scalar type for single-word arrays. Reserve and adaptive
preflight should therefore reuse the integer algorithm without changing
candidate order or page/frame/generation accounting. Nonzero payload words
must survive relocation exactly, and sparse zero pages need not be copied.
Float decoding and compiler translation add work, so the measured integer
speedup is not a measured float speedup.

The author selected the existing SYS 13 selector 3653 (HPUSHADAPT) with
the existing operand registers and opt-in gates. For float arrays r3 is
positive tag 30 or 31, r2 is a **strict canonical scalar F27 word**, not
a sentinel. The service validates it and translates mathematical zero to
the all-zero payload word internally before any allocation attempt. No
new selector, image version, rounding operation or guest trap category.

## Mutating operations

TIR admits exact matching supported F27 values for mem.push.inplace,
mem.pop and mem.push.adaptive, and supported F27 buffers for mem.reserve.
Other float formats remain rejected for these operations, as are text
and nested references. Existing integer/bool/trit rules remain unchanged.
The interpreter already models typed values in RuntimeBuffer; its
length, capacity and replacement budget algorithms are reused.

* In-place push checks the signed tag and available capacity, validates
  and translates the scalar value, writes payload, then increments length.
  Explicit zero stores still require frame backing. A failed payload
  store cannot publish length. As before, this compiler sequence is not
  an atomic multi-instruction transaction.
* Pop checks the tag and nonempty length, reads the last payload word and
  decodes it (including the sentinel) before reducing length. A malformed
  nonzero raw cell traps InvalidFloatEncoding without publishing a shorter
  length. Vacated storage is retained, not readable via indexing; subsequent
  push overwrites it. No implicit page decommit.
* HRESERVE (3651) accepts signed header tags ±30/±31 with the corresponding
  positive expected tag. Its existing checks and exact-capacity,
  stable-handle staging transaction remain unchanged. It copies raw nonzero
  live cells, omits sentinels, and never copies spare cells. Relocation
  itself is word-oriented, not a typed read: forged malformed raw payloads
  are not decoded during relocation and would trap on subsequent typed access.
* HPUSHADAPT validates the live handle, extent length, expected/header
  tag and length/capacity consistency before checking the value. Integer
  operands retain their signed-width range check. For tag 30/31 decode
  with that exact canonical float codec; raw zero or malformed float
  registers trap InvalidFloatEncoding before candidate selection. Zero
  becomes a payload-only sentinel; nonzero scalar bits are preserved.
  Tags 28/29 remain excluded from HPUSHADAPT and tag 32 remains invalid.
  The existing spare path, fixed full rejection, three candidate order,
  sparse staging, post-detach append preflight and publication ordering
  are unchanged. No guest-visible state changes on a rejected candidate
  or guest trap, other than attempted VM step and documented diagnostics.
  Success preserves all registers except r1, including the original
  canonical float in r2. Float validation is not modeled ALU arithmetic
  and does not introduce float arithmetic work counters.

The opt-in source entry points CompileWithGrowingPush and
CompileWithAdaptivePush now lower scalar F27 push and zero-argument pop
using the respective growing strategy; nested argument effects execute
first just as for integers. Ordinary Compile remains unchanged (legacy
concat/slice lowering); array-valued push/pop-many, general concat/slice,
source capacity declaration syntax, new formats and text/struct arrays
are outside this checkpoint. Existing legacy target rejection remains.
Extend the existing direct cross-block reserve/adaptive last-use proof
to the two F27 formats, never to transferred aliases or ambiguous uses.

## Verification

Run the focused FloatArrayGrowth, FloatAdaptive and FloatReserve tests,
then the existing Float, AdaptivePush, ExpandedVm and full release suites.
New tests compare typed interpreter results, inspect all relevant raw words
and tags, verify aliases, reclamation and exact capacities under equivalent
limits, check canonical-zero and special-value round trips, test the same
logical fallback and physical-frame cases with float values, check guest
register and heap atomicity on malformed operands, and reconcile adaptive
counters. Run the existing two Python adaptive verifiers without altering
their geometry or expected counts. Record actual Mac execution before
marking C4H-C verified.

Future measurement must separately compare the fixed-factor and
adaptive policies for representative float data (including sparse zeros),
with and without instrumentation. Count attempted VM steps, resident
payload traffic, frame peaks and unprofiled timing, without asserting
hardware cycles or applying the C4G integer speedup numerically to floats.
