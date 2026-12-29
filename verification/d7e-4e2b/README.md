# D7E-4E2B primitive-array COW verification

This directory is an isolated, dependency-free Python reference model and
deterministic workload oracle for the planned primitive-array snapshot/COW
work. It does not import TRIAD production code, add a VM adapter, change the
compiler, or assign new guest selectors.

## Reuse and evidence boundary

The existing [`scripts/check_string_array_ownership.py`](../../scripts/check_string_array_ownership.py)
is the closest reusable verification pattern: it compares an identity/storage
model with an eager alias-set oracle and checks failure preservation. The
managed-string-array C# tests also provide prior art for pressure/retry cases,
including logical, physical-frame, identifier, and fragmentation failures.
This model borrows those verification techniques, not their string-child
ownership rules. Primitive cells are values; they never create or retain
child objects.

The Python heap model uses allocation extents, first-fit logical allocation,
modeled resident pages, and count words in the modeled two-word identity and
four-word backing headers. Those count words and backing links are its
authoritative ownership state. Its small configurable heaps make resource
failures deterministic; page/frame results are not measurements of the VM's
default geometry.

Type/value domains come from the language and TIR contracts:

* `ti<N>` is checked signed balanced ternary, with
  `-(3**N - 1)//2 .. +(3**N - 1)//2`, for N=1..27 in this VM model.
* `trit` is -1/0/+1 and remains distinct from `ti<1>`.
* `bool` is exactly false/true and remains distinct from both.
* `char` is one Unicode scalar U+0000..U+10FFFF, excluding surrogates.

The workload oracle and protected-layout/resource model cover all 30 types:
`ti<1..27>` use tags 1..27, `trit` uses tag 28, `bool` uses tag 29, and `char`
uses tag 81. The tag is the absolute element tag; its sign retains the existing
fixed-versus-growable policy. The type domains remain distinct: `trit` is
-1/0/+1, `bool` is encoded as 0/+1, and `ti<1>` is a signed integer type.
Demand-zero therefore represents `Trit.Unknown`/0 and `false`/0.

These are protected backing-layout model cases, not a VM execution adapter.
The repository does not expose primitive identity element-load/store methods
or a guest ABI for them in this checkpoint. The tests do not imply that
primitive snapshots, copy-on-write execution, growth, or new SYS 13 selectors
are implemented.

## Separate semantic and architectural workloads

[`workloads_output.json`](workloads_output.json) is the retained semantic
baseline supplied for this work and independently replayed by the user. Its
SHA-256 is
`9d8c6ef7b5647108e77dd5c147d0c4c715451e8d0354b8f157fe71aacfb4b1c1`.
It preserves the original 30 cases and 510 operation outcomes byte-for-byte.
The `protected_tag` and `protected_model_supported` fields for `trit` and
`bool` predate tags 28 and 29; baseline comparison ignores only those
architectural metadata fields. The expected values and visible states remain
the semantic oracle and are not rewritten to match the COW model.

[`architectural_workloads_output.json`](architectural_workloads_output.json)
is a separate internal-architecture suite. Its 46 scenarios record identity
equivalence groups, backing-sharing groups, count words, detachment counts,
capacity policy, modeled allocations, logical extents and resident pages.
It covers all 30 element types, fixed and dynamic arrays, empty arrays and
multiple capacities, same-value writes, repeated value-changing writes,
invalid values and bounds, four resource-failure modes, transactional retry,
and final reclamation. Same-value writes through a shared backing are expected
to detach, including when the written value is unchanged.

The architectural generator uses the independent Python heap model; it does
not replace or modify `EagerOracle`. These outputs are abstract workload
operations and expected architectural state, not VM method signatures, an
instruction selector, or an ABI. No future guest API is assumed. The small
modeled heap geometry makes pressure and fragmentation deterministic; it is
not a measurement of default VM geometry.

## Run

From the repository root:

```sh
python3 -B -m unittest discover -s verification/d7e-4e2b -p 'test_*.py' -v
python3 -B verification/d7e-4e2b/generate_workloads.py --summary
python3 -B verification/d7e-4e2b/generate_architectural_workloads.py --summary
python3 -B verification/d7e-4e2b/generate_architectural_workloads.py \
  --output /tmp/triad-d7e-4e2b-architecture.json
```

Both generators are deterministic and refuse to overwrite an existing output
file. Keep additional generated files outside the checkout.

These are independent model/workload evidence only. They do not verify current
VM execution, SYS 13 behavior, compiler lowering, or any D7E-4E2B implementation.
