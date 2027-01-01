using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad struct behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadStructTests
{
    private const string Pair="struct Pair { public var x: ti<12>; public let y: ti<12>; } ";
    /// <summary>Verifies native programs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static IEnumerable<string> NativePrograms()
    {
        yield return Pair+"func main() -> ti<12> { var a: Pair = Pair(y: 2, x: 1); var b: Pair = a; b.x = 9; return a.x + b.x; }";
        yield return Pair+"func change(p: Pair) -> Pair { var copy: Pair = p; copy.x = 7; return copy; } func main() -> ti<12> { let a: Pair = Pair(x: 1, y: 2); let b: Pair = change(a); return a.x + b.x; }";
        yield return Pair+"func main() -> ti<12> { var p: Pair = Pair(x: 0, y: 2); while p.x < 4 { p.x = p.x + 1; if p.x == 2 { continue; } if p.x == 4 { break; } } if p.x == 4 { p.x = 8; } return p.x; }";
        yield return Pair+"struct Box { public var p: Pair; public let tag: ti<12>; } func main() -> ti<12> { var a: Box = Box(p: Pair(x: 1,y: 2),tag: 3); var b: Box = a; b.p.x = 5; return a.p.x + b.p.x; }";
        yield return "struct Samples { public var values: [ti<12>]; } func main() -> ti<12> { var a: [ti<12>] = [1,2]; let s: Samples = Samples(values:a); a[0] = 9; var b: [ti<12>] = s.values; b[0] = 8; return s.values[0]; }";
        yield return Pair+"func main() -> ti<12> { let t: trit = 0; let p: Pair = t : Pair(x:1,y:2) : Pair(x:3,y:4) : Pair(x:5,y:6); return p.x; }";
        yield return "struct Measure { public let value: tf<18,9>; public let valid: bool; } func main() -> string { let m: Measure = Measure(valid:true,value:1.0/3.0); return \"{m.value}:{m.valid}\"; }";
    }
    /// <summary>Verifies copies calls nested fields loops and merges lower to validated scalar ir behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void CopiesCallsNestedFieldsLoopsAndMergesLowerToValidatedScalarIr()
    {
        var expected=new[]{"10","8","8","6","1","3","0.3333333333:true"};int i=0;
        foreach(string source in NativePrograms())
        {
            var c=TriadCompiler.Compile(source);
            Assert.AreEqual(expected[i++],new TirInterpreter().Run(c.Validated).DisplayValue());
            Assert.AreEqual(new TirInterpreter().Run(c.Validated),new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText)));
            Assert.DoesNotContain("struct ",c.TirText);
        }
    }
    /// <summary>Verifies imported types and private factory fields behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ImportedTypesAndPrivateFactoryFields()
    {
        string module="public struct Item { var hidden: ti<12>; public let code: ti<12>; } public func make() -> Item { return Item(hidden:3,code:7); }";
        var c=TriadCompiler.Compile("import Library\nfunc main() -> ti<12> { let x: Library.Item = Library.make(); return x.code; }","Main.triad",_=>module);
        Assert.AreEqual(7,(int)new TirInterpreter().Run(c.Validated).Number);
        foreach(string body in new[]{"let x: Library.Item = Library.make(); return x.hidden;","let x: Library.Item = Library.Item(hidden:1,code:2); return x.code;"})
            Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("import Library\nfunc main() -> ti<12> { "+body+" }","Main.triad",_=>module));
    }
    /// <summary>Verifies invalid construction and mutation are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("let p: Pair = Pair(x:1,y:2); p.x = 3; return p.x;")]
    [DataRow("var p: Pair = Pair(x:1,y:2); p.y = 3; return p.x;")]
    [DataRow("let p: Pair = Pair(x:1); return p.x;")]
    [DataRow("let p: Pair = Pair(x:1,x:2); return p.x;")]
    [DataRow("let p: Pair = Pair(x:1,z:2); return p.x;")]
    [DataRow("let p: Pair = Pair(x:true,y:2); return p.x;")]
    [DataRow("let p: Pair = Pair(1,2); return p.x;")]
    [DataRow("let p: Pair = Pair(x:1,y:2); return p.missing;")]
    public void InvalidConstructionAndMutationAreRejected(string body)=>Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Pair+"func main() -> ti<12> { "+body+" }"));
    /// <summary>Verifies structs are nominal and recursive layouts are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void StructsAreNominalAndRecursiveLayoutsAreRejected()
    {
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Pair+"struct Other { var x: ti<12>; let y: ti<12>; } func main() -> ti<12> { let p: Pair = Other(x:1,y:2); return p.x; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("struct Node { var next: Node; } func main() -> ti<12> { return 0; }"));
    }
    /// <summary>Verifies constructor arguments execute once in written order behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ConstructorArgumentsExecuteOnceInWrittenOrder()
    {
        var c=TriadCompiler.Compile(Pair+"func main() -> ti<12> { var a: [ti<12>] = [1,2,3]; let p: Pair = Pair(y:a.pop,x:a.pop); return p.y - p.x; }");
        Assert.AreEqual(1,(int)new TirInterpreter().Run(c.Validated).Number);
        var interpolated=TriadCompiler.Compile(Pair+"func main() -> string { return \"{Pair(x:1,y:2).x}\"; }");
        Assert.AreEqual("1",new TirInterpreter().Run(interpolated.Validated).Text);
    }
    /// <summary>Verifies enum fields keep nominal identity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void EnumFieldsKeepNominalIdentity()
    {
        var c=TriadCompiler.Compile("enum Color: ti<12> { red, blue } struct Item { let color: Color; } func main() -> bool { let p: Item = Item(color:Color.red); return p.color == Color.red; }");
        Assert.AreEqual(1,(int)new TirInterpreter().Run(c.Validated).Number);
    }
    /// <summary>Verifies exported constructor and private type visibility behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ExportedConstructorAndPrivateTypeVisibility()
    {
        var source="import Library\nfunc main() -> ti<12> { let p: Library.Pair = Library.Pair(y:2,x:5); return p.x; }";
        var c=TriadCompiler.Compile(source,"Main.triad",_=>"public "+Pair);
        Assert.AreEqual(5,(int)new TirInterpreter().Run(c.Validated).Number);
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(source,"Main.triad",_=>Pair));
    }
    /// <summary>Verifies nested let and unused invalid definitions are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NestedLetAndUnusedInvalidDefinitionsAreRejected()
    {
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Pair+"struct Box { let p: Pair; } func main() -> ti<12> { var b: Box = Box(p:Pair(x:1,y:2)); b.p.x = 4; return 0; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Pair+"func unused(p: Pair) -> ti<12> { return p.missing; } func main() -> ti<12> { return 0; }"));
    }
    /// <summary>Verifies defaults fill omitted fields after explicit arguments behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DefaultsFillOmittedFieldsAfterExplicitArguments()
    {
        const string source="""
            func explicitValue() -> ti<12> { print("argument"); return 3; }
            func defaultX() -> ti<12> { print("default x"); return 4; }
            func defaultY() -> ti<12> { print("default y"); return 2; }
            struct Item { public var x: ti<12> = defaultX(); public let y: ti<12> = defaultY(); }
            func main() -> ti<12> {
                let first: Item = Item();
                let second: Item = Item(x: explicitValue());
                return first.x + first.y + second.x + second.y;
            }
            """;
        var compilation=TriadCompiler.Compile(source);
        using var output=new StringWriter();
        Assert.AreEqual(11,(int)new TirInterpreter().Run(compilation.Validated,output:output).Number);
        Assert.AreEqual("default x\ndefault y\nargument\ndefault y\n",output.ToString().Replace("\r\n","\n"));
    }
    /// <summary>Verifies custom initializers can set immutable fields and require complete initialization behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CustomInitializersCanSetImmutableFieldsAndRequireCompleteInitialization()
    {
        const string source="""
            func argument() -> ti<12> { print("argument"); return 5; }
            func defaultY() -> ti<12> { print("default"); return 0; }
            struct Point {
                public let x: ti<12>;
                public let y: ti<12> = defaultY();
                public init(value: ti<12>) { self.x = value; self.y = value + 1; }
            }
            func main() -> ti<12> {
                let point: Point = Point(argument());
                return point.x + point.y;
            }
            """;
        var compilation=TriadCompiler.Compile(source);
        using var output=new StringWriter();
        Assert.AreEqual(11,(int)new TirInterpreter().Run(compilation.Validated,output:output).Number);
        Assert.AreEqual("argument\ndefault\n",output.ToString().Replace("\r\n","\n"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "struct Bad { let x: ti<12>; let y: ti<12>; init(value: ti<12>) { self.x = value; } } func main() -> ti<12> { return 0; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "struct Bad { let x: ti<12>; let y: ti<12>; init(value: ti<12>) { if value > 0 { self.y = value; } self.x = value; } } func main() -> ti<12> { return 0; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "struct Bad { let x: ti<12>; init(value: ti<12>) { let copy: ti<12> = self.x; self.x = value; } } func main() -> ti<12> { return 0; }"));
    }
    /// <summary>Verifies derived equality compares fields arrays nested structs and floats behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DerivedEqualityComparesFieldsArraysNestedStructsAndFloats()
    {
        const string source="""
            @derive(equality)
            struct Inner { public let value: ti<12>; }
            @derive(equality)
            struct Record {
                public let inner: Inner;
                public let values: [ti<12>];
                public let ratio: tf<18,9>;
            }
            func main() -> bool {
                let first: Record = Record(inner: Inner(value: 3), values: [1, 2], ratio: 1.0);
                let same: Record = Record(inner: Inner(value: 3), values: [1, 2], ratio: 1.0);
                let different: Record = Record(inner: Inner(value: 3), values: [1, 3], ratio: 1.0);
                let differentLength: Record = Record(inner: Inner(value: 3), values: [1], ratio: 1.0);
                return first == same && first != different && first != differentLength;
            }
            """;
        var compilation=TriadCompiler.Compile(source);
        Assert.AreEqual(1,(int)new TirInterpreter().Run(compilation.Validated).Number);
        var nan=TriadCompiler.Compile("""
            @derive(equality)
            struct Reading { let value: tf<18,9>; }
            func main() -> bool {
                let first: Reading = Reading(value: tf<18,9>.nan);
                let second: Reading = Reading(value: tf<18,9>.nan);
                return first != second;
            }
            """);
        Assert.AreEqual(1,(int)new TirInterpreter().Run(nan.Validated).Number);
    }
    /// <summary>Verifies equality requires opt in and does not add ordering behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EqualityRequiresOptInAndDoesNotAddOrdering()
    {
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "struct Item { let value: ti<12>; } func main() -> bool { let a: Item = Item(value:1); return a == a; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "@derive(equality) struct Item { let value: ti<12>; } func main() -> bool { let a: Item = Item(value:1); return a < a; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "@derive(equality) struct Item { let value: ti<12>; } struct Box { let item: Item; } func main() -> bool { let a: Box = Box(item:Item(value:1)); return a == a; }"));
    }
    /// <summary>Verifies derived equality supports all scalar array element kinds and empty arrays behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DerivedEqualitySupportsAllScalarArrayElementKindsAndEmptyArrays()
    {
        const string source="""
            @derive(equality)
            struct Scalars {
                let enabled: bool;
                let direction: trit;
                let flags: [bool];
                let directions: [trit];
                let letters: [char];
                let names: [string];
                let values: [tf<18,9>];
            }
            func main() -> bool {
                let first: Scalars = Scalars(enabled:true, direction:-1, flags:[], directions:[-1,0,1],
                    letters:['a','b'], names:["one","two"], values:[1.0,2.0]);
                let second: Scalars = Scalars(enabled:true, direction:-1, flags:[], directions:[-1,0,1],
                    letters:['a','b'], names:["one","two"], values:[1.0,2.0]);
                return first == second;
            }
            """;
        var compilation=TriadCompiler.Compile(source);
        Assert.AreEqual(1,(int)new TirInterpreter().Run(compilation.Validated).Number);
    }
    /// <summary>Verifies imported custom initializers can initialize private fields behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ImportedCustomInitializersCanInitializePrivateFields()
    {
        const string library="""
            public struct Item {
                let secret: ti<12>;
                public init(value: ti<12>) { self.secret = value; }
            }
            public func read(item: Item) -> ti<12> { return item.secret; }
            """;
        var compilation=TriadCompiler.Compile(
            "import Library\nfunc main() -> ti<12> { let item: Library.Item = Library.Item(7); return Library.read(item); }",
            "Main.triad",_=>library);
        Assert.AreEqual(7,(int)new TirInterpreter().Run(compilation.Validated).Number);
    }
    /// <summary>Verifies struct constants support nested values and defaults behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StructConstantsSupportNestedValuesAndDefaults()
    {
        const string source="""
            const BASE: ti<12> = 3;
            enum Level: ti<12> { low, high }
            struct Inner {
                public let value: ti<12> = BASE;
                public let level: Level = Level.high;
            }
            struct Outer {
                public let inner: Inner;
                public let label: string = "ready";
            }
            const INNER_VALUE: Inner = Inner(value: BASE + 2);
            const DEFAULT_VALUE: Outer = Outer(inner: INNER_VALUE);
            func main() -> ti<12> {
                let result: Outer = DEFAULT_VALUE;
                return result.inner.value + result.inner.level.rawValue;
            }
            """;
        var compilation=TriadCompiler.Compile(source);
        Assert.AreEqual(6,(int)new TirInterpreter().Run(compilation.Validated).Number);
    }
    /// <summary>Verifies imported struct constants evaluate in their declaring module behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ImportedStructConstantsEvaluateInTheirDeclaringModule()
    {
        const string library="""
            const BASE: ti<12> = 4;
            public struct Item { public let value: ti<12> = BASE; }
            public const DEFAULT: Item = Item();
            """;
        var compilation=TriadCompiler.Compile(
            "import Library\nfunc main() -> ti<12> { return Library.DEFAULT.value; }",
            "Main.triad",_=>library);
        Assert.AreEqual(4,(int)new TirInterpreter().Run(compilation.Validated).Number);
    }
    /// <summary>Verifies struct constants reject arrays and custom initializers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StructConstantsRejectArraysAndCustomInitializers()
    {
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "const VALUES: [ti<12>] = [1]; func main() -> ti<12> { return 0; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "struct Item { let values: [ti<12>]; } const ITEM: Item = Item(values: [1]); func main() -> ti<12> { return 0; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "struct Item { let value: ti<12>; init(value: ti<12>) { self.value = value; } } const ITEM: Item = Item(1); func main() -> ti<12> { return 0; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "func compute() -> ti<12> { return 1; } struct Item { let value: ti<12> = compute(); } const ITEM: Item = Item(); func main() -> ti<12> { return 0; }"));
    }
    /// <summary>Verifies struct printing and interpolation use default field formatting behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StructPrintingAndInterpolationUseDefaultFieldFormatting()
    {
        const string source="""
            struct Inner { public let value: ti<12> = 2; }
            struct Item {
                public let nested: Inner;
                public let samples: [ti<12>];
                public let label: string = "ready";
            }
            func main() -> string {
                let item: Item = Item(nested: Inner(), samples: [1, 2]);
                let empty: Item = Item(nested: Inner(), samples: []);
                print(item);
                print(empty);
                return "{item} | {item.toString()} | {empty}";
            }
            """;
        var compilation=TriadCompiler.Compile(source);
        using var output=new StringWriter();
        const string expected="Item(nested: Inner(value: 2), samples: [1, 2], label: ready)";
        const string empty="Item(nested: Inner(value: 2), samples: [], label: ready)";
        Assert.AreEqual(expected+" | "+expected+" | "+empty,new TirInterpreter().Run(compilation.Validated,output:output).Text);
        Assert.AreEqual(expected+"\n"+empty+"\n",output.ToString().Replace("\r\n","\n"));
    }
    /// <summary>Verifies custom to string overrides printing and interpolation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CustomToStringOverridesPrintingAndInterpolation()
    {
        const string source="""
            struct Person {
                public let name: string;
                public func toString() -> string { return "person:{self.name}"; }
            }
            func main() -> string {
                let person: Person = Person(name: "Ada");
                print(person);
                return "{person} | {person.toString()}";
            }
            """;
        var compilation=TriadCompiler.Compile(source);
        using var output=new StringWriter();
        Assert.AreEqual("person:Ada | person:Ada",new TirInterpreter().Run(compilation.Validated,output:output).Text);
        Assert.AreEqual("person:Ada\n",output.ToString().Replace("\r\n","\n"));
    }
    /// <summary>Verifies custom to string requires the supported instance signature behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CustomToStringRequiresTheSupportedInstanceSignature()
    {
        foreach(string declaration in new[]
        {
            "public static func toString() -> string { return \"x\"; }",
            "public mutating func toString() -> string { return \"x\"; }",
            "public func toString(value: ti<12>) -> string { return \"x\"; }",
            "public func toString() -> ti<12> { return 0; }"
        })
            Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
                "struct Item { "+declaration+" } func main() -> ti<12> { return 0; }"));
    }
}
