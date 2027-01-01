using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad struct member behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadStructMemberTests
{
    private const string Point="""
        struct Point {
            public var x: ti<12>;
            public var y: ti<12>;
            public static func origin() -> Point { return Point(x:0,y:0); }
            public static func make(x: ti<12>,y: ti<12>) -> Point { return Point(x:x,y:y); }
            public var sum: ti<12> { return self.x + self.y; }
            public mutating func bump() -> ti<12> { self.y++; return self.y; }
        }
        """;
    /// <summary>Verifies native programs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static IEnumerable<string> NativePrograms()
    {
        yield return Point+"func main() -> ti<12> { var p: Point = Point.origin(); p.x += 3; p.y++; p.x--; return p.sum; }";
        yield return Point+"func main() -> ti<12> { var p: Point = Point.make(1,2); for (; p.x < 4; p.x++) { p.y += 2; } return p.sum; }";
        yield return Point+"struct Box { var p: Point; } func main() -> ti<12> { var b: Box = Box(p:Point.origin()); b.p.x += 5; return b.p.sum; }";
        yield return Point+"func main() -> ti<12> { var p: Point = Point.make(2,3); p.x += p.bump(); return p.sum; }";
        yield return Point+"func main() -> ti<12> { return Point.make(3,4).sum; }";
        yield return "struct Measure { var value: tf<18,9>; var doubled: tf<18,9> { return self.value + self.value; } } func main() -> tf<18,9> { var m: Measure = Measure(value:1.0/3.0); m.value *= 3.0; return m.doubled; }";
    }
    /// <summary>Verifies updates factories and properties produce validated scalar ir behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void UpdatesFactoriesAndPropertiesProduceValidatedScalarIr()
    {
        string[] expected=["3","12","5","10","7","2"];int index=0;
        foreach(string source in NativePrograms())
        {
            var c=TriadCompiler.Compile(source);
            Assert.AreEqual(expected[index++],new TirInterpreter().Run(c.Validated).DisplayValue());
            Assert.AreEqual(new TirInterpreter().Run(c.Validated),new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText)));
        }
    }
    /// <summary>Verifies invalid member access and updates are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("let p: Point = Point.origin(); p.x++; return 0;")]
    [DataRow("var p: Point = Point.origin(); p.sum = 4; return 0;")]
    [DataRow("var p: Point = Point.origin(); p.sum++; return 0;")]
    [DataRow("var p: Point = Point.origin(); return p.sum();")]
    [DataRow("var p: Point = Point.origin(); return p.origin().sum;")]
    [DataRow("return Point.bump();")]
    [DataRow("return Point.make(true,2).sum;")]
    [DataRow("return Point.make(1).sum;")]
    [DataRow("Point.origin().x++; return 0;")]
    public void InvalidMemberAccessAndUpdatesAreRejected(string body)=>
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Point+"func main() -> ti<12> { "+body+" }"));
    /// <summary>Verifies getters are readonly and static methods have no self behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void GettersAreReadonlyAndStaticMethodsHaveNoSelf()
    {
        foreach(string member in new[]{"var bad: ti<12> { self.x++; return self.x; }","static func bad() -> ti<12> { return self.x; }","static mutating func bad() -> void { }","var x: ti<12> { return 0; }","var bad: ti<12> { return self.bad; }"})
            Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("struct S { var x: ti<12>; "+member+" } func main() -> ti<12> { return 0; }"));
    }
    /// <summary>Verifies imported factories and computed properties honor visibility behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ImportedFactoriesAndComputedPropertiesHonorVisibility()
    {
        string module="public struct S { var x: ti<12>; public static func make(x: ti<12>) -> S { return S(x:x); } public var value: ti<12> { return self.x; } var secret: ti<12> { return self.x; } static func hidden() -> ti<12> { return 2; } }";
        var c=TriadCompiler.Compile("import Lib\nfunc main() -> ti<12> { return Lib.S.make(7).value; }","Main.triad",_=>module);
        Assert.AreEqual(7,(int)new TirInterpreter().Run(c.Validated).Number);
        foreach(string expression in new[]{"Lib.S.make(7).secret","Lib.S.hidden()"})
            Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("import Lib\nfunc main() -> ti<12> { return "+expression+"; }","Main.triad",_=>module));
    }
    /// <summary>Verifies getters execute once per access and updates remain checked behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void GettersExecuteOncePerAccessAndUpdatesRemainChecked()
    {
        var c=TriadCompiler.Compile("struct S { let x: ti<12>; var value: ti<12> { print(self.x); return self.x; } } func main() -> ti<12> { let s: S = S(x:2); return s.value + s.value; }");
        using var output=new StringWriter();
        Assert.AreEqual(4,(int)new TirInterpreter().Run(c.Validated,output:output).Number);
        Assert.AreEqual("2\n2\n",output.ToString().Replace("\r\n","\n"));
        Assert.ThrowsExactly<OverflowException>(()=>new TirInterpreter().Run(TriadCompiler.Compile("struct S { var x: ti<1>; } func main() -> ti<1> { var s: S = S(x:1); s.x++; return s.x; }").Validated));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("struct S { var x: float; } func main() -> float { var s: S = S(x:1.0); s.x++; return s.x; }"));
    }
}
