# Value structs

Structs are nominal value types. Declare a type before using it, construct it with named fields or its declared `init`, and annotate local and function types explicitly:

```triad
public struct Point {
    public var x: ti<12> = 0
    public var y: ti<12> = 0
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
- Fields may have declaration-time defaults. Named construction must supply every field without a default; fields with defaults may be omitted. Explicit argument expressions run once in written order, followed by omitted defaults in field declaration order.
- A `const` may hold a struct built with named fields, including nested structs. Omitted fields use defaults, and every supplied value and default must be a compile-time constant. Struct constants cannot contain arrays or run a custom `init`.
- A struct may declare one `init(...)` initializer. When present, construction uses positional arguments matching its parameters, for example `Point(2)` for the initializer below. Defaults initialize the receiver before the initializer body runs. The initializer may assign `let` fields, but every field without a default must be assigned on every return and fallthrough path; reading an uninitialized field or accessing another `self` member before required fields are initialized is rejected. Custom initializer arguments run left to right before field defaults.
- Equality is opt-in with `@derive(equality)` before a struct declaration. It generates field-by-field `==` and `!=`, but no ordering comparisons. Nested struct fields must also derive equality. Array fields compare by length and then element-by-element; ordinary array expressions still cannot be compared directly. Float fields use TRIAD's existing equality semantics, so NaN is unequal to itself.
- `print` and string interpolation render a struct as `Type(field: value, ...)`, recursively including nested structs and arrays. A struct may override this with a nonmutating instance `func toString() -> string`; that method is used by printing, interpolation, and `value.toString()`.

```triad
struct Point {
    public let x: ti<12>
    public let y: ti<12> = 0
    public init(value: ti<12>) {
        self.x = value
        self.y = value + 1
    }
}

@derive(equality)
struct Reading {
    public let samples: [ti<12>] = []
    public let value: tf<18,9> = 0.0
}

func main() -> bool {
    let point: Point = Point(2)
    let a: Reading = Reading()
    let b: Reading = Reading(samples: [], value: 0.0)
    return point.x == 2 && a == b
}
```
- Fields can be scalars, enums, text, floats, arrays of existing supported element types, or previously declared structs.
- Assignment, construction, function arguments, and function returns preserve value semantics. Array fields are copied recursively at these boundaries.
- A field update requires a `var` root binding and `var` at every field along the updated path. `let` fields are initialized during construction and cannot subsequently be assigned.
- Structs and fields are private to their declaring module unless marked `public`. Import the module explicitly and use `Module.Type` for exported types and constructors. Construct values with private fields inside that module, for example through a public factory function.
- Functions can accept and return structs. Branches, three-way selections, loops, break, and continue carry fields through ordinary SSA block parameters.

The compiler retains nominal struct definitions and nested value shape, then flattens fields into existing TIR types and values. No aggregate memory instructions or target-specific struct layout have been added. Existing target restrictions still apply to the component operations and types.

## Current limits

This version has no inheritance, recursive or forward type declarations, empty structs, or arrays of structs. Struct constants cannot contain arrays and cannot execute custom initializers. `main` cannot return a struct.

The field names `toString` and `rawValue` are reserved for built-in members.

Stored fields support `=`, compound assignment (`+=`, `-=`, `*=`, `/=`, `%=`, `&=`, `|=`, `^=` where the field type's algebra supports the operator), and statement `++`/`--` for `ti<N>` fields. These require a mutable root and mutable fields along the entire path. Compound assignment reads the old field value, evaluates the right operand once, then updates that field while preserving other receiver changes made by the right operand. Checked arithmetic and algebra rules are unchanged. Field updates also work in counted-loop update clauses. Direct array-field mutation such as `point.samples.push(1)` or `point.samples[0] = 1` is not yet supported: copy the field to a mutable local array, modify it, then assign the array back to a mutable field.

Limits are 64 fields per declaration, 32 nested struct levels, and 4,096 flattened scalar/buffer fields per type, plus the existing compiler expansion budget.

## Methods

```triad
struct Counter {
    public var value: ti<12>
    public func read() -> ti<12> { return self.value }
    public mutating func add(amount: ti<12>) -> ti<12> {
        self.value = self.value + amount
        return self.value
    }
}
```

Call methods with `counter.read()` and `counter.add(3)`. `self` is implicit and cannot be redeclared or assigned wholesale. Ordinary `func` methods have an immutable receiver. `mutating func` methods may update mutable fields, but cannot modify `let` fields. They can return a value or `void`; all explicit returns and void fallthrough preserve receiver updates.

Mutating calls require a named `var` receiver or a nested path whose root and every field are mutable, such as `box.counter.add(3)`. They cannot mutate temporaries, `let` bindings, or ordinary immutable function parameters. Copy a parameter into a `var` local first. Nonmutating methods also work on temporary values and may return structs for chaining.

Methods are private to the declaring module unless marked `public`. They can access that module's private fields and helpers. Arguments are positional and checked against their declared types, including enum and struct identity. Methods inherit the module's algebra and rounding defaults. Per-method attributes, overloading, and dynamic dispatch are not implemented. All methods, including unused ones, are checked. Calls are inlined, so recursion and expansion deeper than 32 calls are rejected.

Evaluation order is explicit: nonmutating calls snapshot their receiver before evaluating arguments left to right. Mutating calls evaluate arguments left to right first, then read the current receiver path and invoke the method; this preserves mutations performed by argument expressions such as `counter.add(counter.add(2))`. Receiver changes are written back after the call. Short-circuiting skips the entire call when its operand is skipped.

Methods lower to ordinary functions with an explicit receiver internally. Mutating methods carry both their result (if any) and updated receiver through flattened TIR return blocks. No object identity, pointers, or aggregate memory instructions are introduced.

Run `examples/triad/struct-methods.triad` to see a copied counter update from 2 to 7 while the original remains 2.

## Statically resolved protocols

Protocols declare instance-method requirements. A struct conforms in its declaration, and a constrained generic function can use only the methods declared by its protocol:

```triad
public protocol Measurable {
    func measure() -> ti<12>
    func label() -> string { return "measurement: {self.measure()}"; }
}

struct Reading: Measurable {
    public let value: ti<12>
    public func measure() -> ti<12> { return self.value }
}

func describe<T: Measurable>(item: T) -> string {
    return item.label()
}

func main() -> string {
    return describe(Reading(value: 7))
}
```

Protocol requirements match by method name, parameter and result types, enum identity, and `mutating` status. Requirements on a `public protocol` must be implemented by public struct methods. A protocol method may provide a default body; conformers use it unless they declare a matching override. Default bodies can call other required methods, which resolve to the conforming struct's implementation.

Generic arguments are inferred from call arguments (or the expected result type when applicable). The compiler specializes and inlines a generic function for each concrete struct type; protocol calls therefore lower to ordinary statically resolved code, with no runtime dispatch or method tables. A generic body is checked when specialized, and it cannot access fields or methods outside its protocol requirements.

Structs may list multiple protocols, for example `struct Reading: Measurable, ComparableReading`. Protocols and conformances are module-visible under the existing `public` and `import` rules.

The current protocol subset has no protocol inheritance, associated types, generic methods, property/static-method requirements, unconstrained type parameters, or generic arrays. Each generic type parameter has one protocol constraint, and only structs conform. Protocols must be declared before their conforming structs and constrained functions.

## Static methods and computed properties

```triad
struct Rectangle {
    public var width: ti<12>
    public var height: ti<12>
    public static func make(w: ti<12>, h: ti<12>) -> Rectangle {
        return Rectangle(width:w, height:h)
    }
    public var area: ti<12> { return self.width * self.height }
}
```

`Rectangle.make(2,3)` is an ordinary function call without a receiver or `self`. Static methods must be called through their type, including `Module.Rectangle.make(...)` for imported types. They cannot be `mutating`.

`rectangle.area` invokes a read-only getter each time it is accessed. Despite the `var` declaration syntax, the property cannot be assigned or incremented: setters are not implemented. The getter has immutable `self`, requires a return on every path, and may read stored fields or call other members. Computed properties are excluded from construction arguments and storage layout. They share the field/method namespace, visibility rules, nominal typing, recursion checks, and module defaults. Access them without parentheses. Static computed properties are not supported.

These features introduce no stored property slots, object headers, or dispatch tables. Getter calls retain existing value-receiver copying semantics, including copies of array fields; bodies can still allocate or produce side effects. They are not guaranteed to be allocation-free or pure.

Run `examples/triad/struct-members.triad` to exercise a static factory, field updates, and a computed area.

Run the chemistry example:

```sh
dotnet run --project src/TRIAD.Cli -c Release -- run examples/triad/value-structs.triad
```

It prints direction `1` for the original reaction and `0` for a copy with a wider tolerance, then returns `0 : trit`.

## Validation

After adding field updates, static methods, and computed properties, all 831 tests passed: 190 RV32I/REBEL6 differential cases and 551 native cases executed twice. The Release build had zero warnings/errors. The member example printed `before: 6`, `after: 16`, and returned `16 : ti<12>`. Reports use the `struct-members` prefix. Tests cover visibility, receiver restrictions, getter evaluation, nested updates, counted-loop updates, overflow, and argument validation.

After adding methods, all 818 tests passed, including 185 RV32I/REBEL6 differential cases and 545 native cases executed twice. The Release build had zero warnings/errors. The method CLI example printed `original=2, updated=7` and returned `7 : ti<12>`. Coverage includes nested mutation, early returns, receiver evaluation order, short-circuiting, module visibility, nominal argument types, and invalid or recursive methods. Reports use the `struct-methods` prefix.

After adding struct constants and formatting, all 842 tests passed (790 TIR tests and 52 float tests; one TIR test skipped). The Release build had zero warnings/errors. Struct examples still run successfully. Regression tests cover nested and imported constants, rejected array/custom-initializer constants, default and custom rendering, arrays in printed structs, and print/interpolation behavior.

The Release solution build passed with zero warnings/errors. All 808 tests passed, including 179 RV32I/REBEL6 differential cases and 538 native cases executed twice. The CLI chemistry example produced the output above. Regression tests cover nominal type mismatches, field visibility and mutability, constructor argument order, copying array fields, nested fields, enum fields, function boundaries, loops, and branch merges. Reports use the `value-structs` prefix under the test projects' ignored `TestResults` directories.
