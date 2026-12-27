# CX6B · Protected complex heap identities

The author approved the [CX6A contract](complex-cx6a-storage-proposal.md):
protected tags 32 (complex) and 33 (complexp), the future tag-specific
r6 convention, and atomic pair storage. This checkpoint implements the
**heap-only** subset. Existing v1–v6 guest dispatch and source/TIR
capabilities are unchanged. In particular, no machine or compiler can
allocate complex arrays at CX6B, and v5 continues to reject tags 32–80.
For the later raw guest integration, see [CX6D](complex-cx6d-guest.md).

## Storage and access

| Absolute tag | Component format | Payload layout | Width |
| --- | --- | --- | --- |
| 32 | tf<18,9> | real, imaginary | 2 words |
| 33 | tf<21,6> | real, imaginary | 2 words |

`ProtectedComplexElementCodec` composes the two established scalar
protected F27 codecs; each component has its own demand-zero sentinel.
The public span adapter stages both encoded words before writing the
destination. Heap register-word helpers decode both strict scalar inputs,
including canonical (non-raw) zero, before exposing a storage pair.
NaN, infinities, subnormals, and exact finite words round trip without
binary floating-point conversion. Raw guest words are interpreted in
the selected format; they contain no independent source-type marker.

An internal heap construction capability, `enableComplexArrayIdentities`,
requires protected ownership and defaults off. No guest or image flag
has been introduced. Complex backings carry a distinct trusted allocation
kind, and the existing scalar and string identity access paths reject
them, even if an expected numeric tag is forged. As with the previous
primitive identity design, protected words remain authoritative for
backing link, counts, length, capacity and signed tag. The descriptor
validates exact word extent and type before any element offset is used.
Length, capacity and indices count elements; the backing occupies
4 + 2*C words and the identity occupies two additional words.

The heap exposes internal creation, size, load, indexed store and
snapshot methods for the complex kind. Managed identity retain/validate/
release is shared with the existing ownership machinery; complex
components have no managed child edges. The existing scalar primitive
entry points and raw-buffer operations do not acquire complex support.

## Mutation transaction

An exclusive store validates the typed descriptor and index, then decodes
both input components before planning writes. It computes the union of
the destination pages (one or two), including explicit zero writes,
and checks physical availability before committing either component.
There is no length change in this checkpoint's indexed store. A load
publishes neither output unless both stored components can be decoded.

A shared store reuses sparse replacement machinery with width-aware
extent sizing and word offsets. Both changed components and every
nonzero untouched prefix/suffix word are represented in the final
sparse projection, checked before allocation. The old backing remains
live until replacement is complete; the identity link and old owner
count change only after the replacement is committed. The same-value
shared-store rule deliberately remains COW-detach. Snapshots preserve
the fixed-capacity signed tag and share the backing through independent
identity objects. Aliases retain the same identity. Final releases
reclaim the actual width-sized extent rather than an element count.

Sparse construction/detachment leaves zero payload pages cold; exclusive
explicit stores, including zero, preserve the current primitive
materialization convention. The preflight does not reserve frames from
the old live backing. Diagnostics may count an attempted operation,
but before a rejected transaction no handle generation, live extent,
protected word, or residency is published.

## Verification

```sh
python3 -B -m unittest discover -s verification/cx6 -p 'test_*.py' -v
python3 -B verification/cx6/generate_heap_vectors.py |
  diff -u verification/cx6/heap_vectors.tsv -
dotnet test tests/TernaryVm.Tests -c Release \
  --filter 'FullyQualifiedName~ExpandedVmComplexArrayIdentity'
dotnet test TRIAD.slnx -c Release
```

The focused suite exercises 162 exact scalar-component combinations,
demand-zero layouts, type and kind isolation, malformed second components,
same-page and real 729-word page boundary stores, two cold pages with
one free frame, resource-limited snapshot/creation, COW frame/identifier/
extent rejection and retry, same-value detachment, sparse neighbors,
alias ownership and complete reclamation. The generated independent
heap replay contains 32 deterministic scenarios and 922 operations
(577 accepted, 345 rejected), with an expected digest after every operation
over values, identity/backing groups, ownership counts, live words and
page residency. It uses the CX6A Python candidate model; it does not
claim SYS 13, compiled source or native target differential verification.

## Remaining scope

[CX6C](complex-cx6c-mutations.md) implements reserve, append and pop,
adaptive growth, copy, slice/concat, bulk push/pop, clear/shrink and
their width-aware transactional verification.
CX6D will enable and test the approved v6-only guest capability and r6
convention; CX6B does not change any guest register or selector. CX6E–F
will add and verify source/TIR/backend support and complete the
documentation pass. The M1 milestone and outstanding external simulator
test are not declared complete by this checkpoint.
