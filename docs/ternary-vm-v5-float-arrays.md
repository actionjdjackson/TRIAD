# M1D-F3C-E3D-C4H-B — Protected single-word float arrays

This extends the C4H-A scalar floating-point checkpoint and the existing
protected-array ABI. Decision recorded with the author: **all-zero storage
words are float-zero sentinels inside protected float array payloads only**.
Registers, SSA spills, float arithmetic, image result formats, and legacy
array layouts retain the existing canonical scalar float encoding.

## Scope and hypothesis

For the two existing F27 formats, the protected heap can remain type-agnostic:
a fresh or cleared cell can represent mathematical zero without allocating a
physical frame, and typed reads can recover the exact scalar value. Copying
into a newly allocated buffer can omit sentinel writes. Compared with eager
canonical-zero initialization this should avoid payload page attachment for
untouched cells and avoid unnecessary writes during sparse copies. Typed
loads/stores introduce validation and translation instructions; no net
speedup, hardware cycle reduction, or energy saving is asserted here.

## Layout and typed access

The header is unchanged: length at word 0, capacity at word 1, signed
element/policy tag at word 2; element i occupies word i+3, including spare
capacity. Absolute tag 30 identifies tf<18,9> (source float); tag 31
identifies tf<21,6> (source floatp). The sign retains the existing growable/fixed convention.
Tag 32 and other future formats remain reserved, not implemented.
The author reaffirmed the three source names: float (normal), floatp
(precision-oriented), floatr (range-oriented). The first two aliases
have the same type identity as their explicit formats in declarations,
casts and special values. floatr remains planned: the proposed tf<15,12>
would exceed the existing exponent-width limit of nine trits and requires
a separate numerical/ISA/ABI design decision. It is not silently mapped
to either existing format. All
integer, trit and bool tags and emitted integer array instructions remain
unchanged.

- A raw all-zero payload word represents the unique mathematical float zero
  for the header's format. Every compiler-written nonzero payload word
  contains the exact existing canonical F27 encoding, including infinities,
  NaN, finite normals and subnormals. No additional rounding occurs.
- Typed indexed loads check the existing signed tag and index bounds before
  HLOAD. A sentinel becomes the canonical scalar zero (nonzero packed word).
  Other words undergo strict FCHK for the element format. A forged nonzero
  canonical-zero encoding is readable as zero, but is not emitted by a
  compiler-generated store. Invalid encodings trap InvalidFloatEncoding.
- Typed indexed stores check tag and bounds, validate the canonical scalar
  with FCHK, convert canonical zero to the sentinel, then use HSTORE. An
  explicit zero store still follows the existing HSTORE allocation and
  failure contract; it can attach a frame or trap if none is available.
  Zeroing a resident cell does not itself decommit the page. No new raw
  heap instruction, allocator behavior or protected metadata is introduced.
- Allocation initializes the three header words only. Implicit zero
  initialization of the live payload consequently needs no payload writes,
  including nonresident pages. As before, header initialization is a sequence
  of syscalls and not an atomic whole allocation.
- mem.copy preserves length, capacity, signed tag and value independence.
  It walks live source cells, skips raw zero sentinel stores into the fresh
  destination, and checks each other raw cell with FCHK before copying
  exactly. Spare cells are never copied. As in the integer implementation,
  terminal copy faults may leave an unpublished partial destination allocation.
  This is not an atomic reserve transaction or a page-skipping scan.
- Existing block-argument aliases retain identity; source copies remain
  independent. Opt-in static reclamation admits either F27 element type
  using the existing conservative local-last-use proof. No handle lifetime
  or cross-block growth proof rules change.

Raw heap services remain word-oriented; the tag is a compiler representation
invariant, not a capability or new type-security boundary. The interpreter's
typed values and limits are unchanged. TIR and VM step budgets and existing
failure ordering remain distinct.

## Gates and acceptance

Supported: mem.alloc, mem.alloc.capacity, mem.alloc.fixed, mem.len,
mem.capacity, mem.load, mem.store and mem.copy for the two F27 formats.
Float bounded push/pop, reserve, adaptive relocation, concat/slice, text,
struct storage, monitor/typed entry and general new floating formats remain
out of scope. Integer adaptive growth remains separately verified; its
measured benefits are not yet float-array performance evidence.

Run:

```sh
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVmFloatArray
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~Float
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~AdaptivePush
dotnet test tests/TernaryVm.Tests -c Release --filter FullyQualifiedName~ExpandedVm
dotnet test -c Release
```

The new differential fixtures compare packed results with the independent
TIR interpreter and inspect protected heap payloads, headers, page residency,
copies, aliases, reclaimed allocations, bounds, malformed nonzero words,
and physical-frame failures. Actual execution results must be recorded
before marking this checkpoint verified.

## Subsequent growth extension

[C4H-C float array growth](ternary-vm-v5-float-growth.md) extends this
layout to bounded mutations, reserve, and opt-in adaptive push. The
array-only sentinel remains unchanged.
