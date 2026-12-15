# v0.2 changes from v0.1

- Add char/string and one-dimensional arrays of all supported value types; `float` is an alias, not an additional runtime kind.
- Replace scalar-only invocation proposal with a closed scalar/array input representation. No public raw buffer handles.
- Specify full preflight validation, independent copied buffers, shared execution budgets, and explicit input vs execution failure categories.
- Add strict JSON array CLI transport, exact token parsing, Unicode rules, and configurable input limits.
- Defer enum/struct inputs, nested arrays, array returns and borrowing. Keep interpreter-first scope and explicit backend rejection.
- Split IO1B into scalar/text binding and array binding, add test inventory. No changes to the frozen TB4R2C acceptance charter or historical evidence.

Design decisions are proposed policies, not implemented behavior. Reviewed older archived source; current checkout needed before implementation.
