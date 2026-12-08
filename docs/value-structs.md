# Value structs

Structs are nominal value types. Declare a type before using it, initialize every field by name, and annotate local and function types explicitly:

```triad
public struct Point {
    public var x: ti<12>
    public var y: ti<12>
}

func moved(point: Point) -> Point {
    var result: Point = point
    result.x = result.x + 1
    return result
}

func main() -> ti<12> {
    let original: Point = Point(x: 2, y: 3)
    let updated: Point = moved(original)
    return updated.x - original.x // 1
}
```

## Semantics

- Different struct declarations are distinct types even with identical fields.
- Every constructor field is required exactly once. Arguments execute once, in written order, even when reordered relative to the declaration.
- Fields can be scalars, enums, text, floats, arrays of existing supported element types, or previously declared structs.
- Assignment, construction, function arguments, and function returns preserve value semantics. Array fields are copied recursively at these boundaries.
- A field update requires a `var` root binding and `var` at every field along the updated path. `let` fields are initialized during construction and cannot subsequently be assigned.
- Structs and fields are private to their declaring module unless marked `public`. Import the module explicitly and use `Module.Type` for exported types and constructors. Construct values with private fields inside that module, for example through a public factory function.
- Functions can accept and return structs. Branches, three-way selections, loops, break, and continue carry fields through ordinary SSA block parameters.

The compiler retains nominal struct definitions and nested value shape, then flattens fields into existing TIR types and values. No aggregate memory instructions or target-specific struct layout have been added. Existing target restrictions still apply to the component operations and types.

## Current limits

This first version has no methods, inheritance, recursive or forward type declarations, field defaults, empty structs, struct constants, arrays of structs, or derived equality. `main` cannot return a struct; return or print its fields. Whole-struct printing, interpolation, and `toString` are not defined yet.

The field names `toString` and `rawValue` are reserved for built-in members.

Field assignment uses `=`. For increments, write `point.x = point.x + 1`. Direct array-field mutation such as `point.samples.push(1)` or `point.samples[0] = 1` is not yet supported: copy the field to a mutable local array, modify it, then assign the array back to a mutable field.

Limits are 64 fields per declaration, 32 nested struct levels, and 4,096 flattened scalar/buffer fields per type, plus the existing compiler expansion budget. Methods can be added later using explicit receiver lowering without changing these value semantics.

Run the chemistry example:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/value-structs.triad
```

It prints direction `1` for the original reaction and `0` for a copy with a wider tolerance, then returns `0 : trit`.

## Validation

The Release solution build passed with zero warnings/errors. All 808 tests passed, including 179 RV32I/REBEL6 differential cases and 538 native cases executed twice. The CLI chemistry example produced the output above. Regression tests cover nominal type mismatches, field visibility and mutability, constructor argument order, copying array fields, nested fields, enum fields, function boundaries, loops, and branch merges. Reports use the `value-structs` prefix under the test projects' ignored `TestResults` directories.
