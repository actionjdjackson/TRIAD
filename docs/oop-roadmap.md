# Object-oriented programming research track

December 27, 2026. The author approved adding an OOP track and proceeding
with M1E-C. This is a roadmap, not an approved source syntax or a promise of
universal target support. M1 and the protected OS-development prerequisites
remain the immediate priority.

TRIAD already has value structs and statically resolved protocols. Preserve
them and the current value-copy semantics of ordinary arrays. A future
reference-object model should complement these features, not silently
change their meaning. The [M1E-C ownership graph](ternary-vm-m1e-c.md)
establishes a foundation for object identity, strong references and stable
lifetime; it does not supply source classes or arbitrary cyclic graphs.

| Stage | Proposed deliverable and acceptance gate |
|---|---|
| OOP1 | Review source reference types vs value types, identity, assignment, nullability, construction, mutability, field/visibility rules and borrowing. Record alternatives and select precise semantics before code. |
| OOP2 | Typed object layouts and deterministic construction, protected strong fields and lifetime rules; choose weak-reference and cycle policy. Verify aliasing, sharing, rollback, overflow, destruction, stale handles, graph topology and budget behavior against an independent oracle. |
| OOP3 | Source parsing/type checking and validated TIR for reference objects, field load/store and construction. Interpreter semantic oracle first; explicit target diagnostics. Treat arrays of objects and nested value types as separately reviewed cases. |
| OOP4 | Methods and encapsulation; typed receiver calling conventions, initialization order, static dispatch, module visibility, and protocol conformance. |
| OOP5 | Approved executable-backend contracts for object layout, reference transport, ownership analysis and measured costs. Compare interpreter, supported NativeAOT and protected VM execution; gate unimplemented targets. |
| OOP6 | Interface/polymorphic dispatch and optional inheritance design. Compare composition, static specialization, interface tables and virtual calls without altering value structs. |
| OOP7 | Extended graph lifetime (weak references, precise cycle detection or collection if approved), integrated applications, reproducible performance/correctness measurements, documentation and acceptance. |

Stage numbers are suggested sequencing, not dates. Weak/non-owning links may
need an earlier implementation if required by OOP1's selected semantics;
general cyclic ownership may use a later collector or remain explicitly
unsupported. Safe borrowing is already a lower-level capability, but is
not yet a source-language weak reference. Synchronous reference counting,
ownership/borrow optimization, optional tracing and hardware assistance
are research alternatives, not chosen implementations.

## Relationship to current M1 work

- M1D: proven array/string identity and value-copy/COW behavior within
  documented profiles, not general object reference classes.
- M1E-A/B/C: protected local handles, backing lifetime, pins and acyclic
  retaining stores. The first implementation is a host reference model.
- M1F–J: finish the protected kernel and executable architecture requirements
  before relying on them for OOP guest execution. Source/TIR design and
  independent host experiments can be separately scheduled after review.
- OOP is not a prerequisite for starting the minimal OS; it is a separate
  language/runtime milestone that can build on the same memory architecture.

## Research questions

Compare strong/weak lifetimes, composition vs inheritance, interface
dispatch and static specialization, native ternary handle storage vs host
representation, metadata traffic vs guest work, and deep/wide/shared graph
workloads. Measure instruction counts, word transfers, owner-field updates,
peak live backing, resource rejections and reclamation separately from host
time. No evidence from host collections establishes a native physical
ternary performance advantage.
