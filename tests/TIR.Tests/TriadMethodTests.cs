using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad method behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadMethodTests
{
    private const string Counter="""
        struct Counter {
            public var value: ti<12>;
            public func read() -> ti<12> { return self.value; }
            public mutating func add(amount: ti<12>) -> ti<12> {
                self.value = self.value + amount;
                if amount == 0 { return self.value; }
                return self.read();
            }
            public mutating func bump() -> void { self.value = self.value + 1; }
            public func plus(amount: ti<12>) -> Counter { return Counter(value:self.value + amount); }
        }
        """;
    /// <summary>Verifies native programs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static IEnumerable<string> NativePrograms()
    {
        yield return Counter+"func main() -> ti<12> { let a: Counter = Counter(value:2); var b: Counter = a; b.bump(); let c: Counter = a.plus(5); return a.read() + b.read() + c.read(); }";
        yield return Counter+"func main() -> ti<12> { var c: Counter = Counter(value:0); while c.read() < 3 { c.bump(); } return c.add(0); }";
        yield return Counter+"struct Box { public var counter: Counter; } func main() -> ti<12> { var b: Box = Box(counter:Counter(value:2)); b.counter.bump(); return b.counter.read(); }";
        yield return Counter+"func main() -> ti<12> { var c: Counter = Counter(value:1); return c.add(c.add(2)); }";
        yield return Counter+"func main() -> ti<12> { var c: Counter = Counter(value:0); let skipped: bool = false && c.add(9) > 0; let taken: bool = true && c.add(2) > 0; return c.read(); }";
        yield return Counter+"func main() -> ti<12> { return Counter(value:4).plus(3).read(); }";
        yield return "struct Data { public var items: [ti<12>]; public mutating func append(x: ti<12>) -> void { var a: [ti<12>] = self.items; a.push(x); self.items = a; } } func main() -> ti<12> { let a: Data = Data(items:[1]); var b: Data = a; b.append(5); return b.items[1] + a.items[0]; }";
    }
    /// <summary>Verifies methods preserve value semantics across calls loops and short circuiting behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void MethodsPreserveValueSemanticsAcrossCallsLoopsAndShortCircuiting()
    {
        int[] expected=[12,3,3,6,2,7,6];int index=0;
        foreach(string source in NativePrograms())
        {
            var c=TriadCompiler.Compile(source);
            Assert.AreEqual(expected[index++],(int)new TirInterpreter().Run(c.Validated).Number);
            Assert.AreEqual(new TirInterpreter().Run(c.Validated),new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText)));
        }
    }
    /// <summary>Verifies invalid receivers arguments and members are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("let c: Counter = Counter(value:1); c.bump(); return 0;")]
    [DataRow("Counter(value:1).bump(); return 0;")]
    [DataRow("var c: Counter = Counter(value:1); return c.add(true);")]
    [DataRow("var c: Counter = Counter(value:1); return c.read(1);")]
    [DataRow("var c: Counter = Counter(value:1); return c.missing();")]
    public void InvalidReceiversArgumentsAndMembersAreRejected(string body)=>
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Counter+"func main() -> ti<12> { "+body+" }"));
    /// <summary>Verifies readonly methods cannot mutate and unused methods are checked behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ReadonlyMethodsCannotMutateAndUnusedMethodsAreChecked()
    {
        foreach(string member in new[]{"func bad() -> void { self.value = 2; }","mutating func bad() -> void { self.fixed = 2; }","func bad() -> void { self.bad(); }"})
            Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("struct S { var value: ti<12>; let fixed: ti<12>; "+member+" } func main() -> ti<12> { return 0; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Counter+"struct Box { let counter: Counter; } func main() -> ti<12> { var b: Box = Box(counter:Counter(value:1)); b.counter.bump(); return 0; }"));
    }
    /// <summary>Verifies public methods can use private fields and private helpers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void PublicMethodsCanUsePrivateFieldsAndPrivateHelpers()
    {
        string module="public struct Secret { var n: ti<12>; func hidden() -> ti<12> { return self.n; } public func read() -> ti<12> { return self.hidden(); } public mutating func bump() -> void { self.n = self.n + 1; } } public func make() -> Secret { return Secret(n:4); }";
        var c=TriadCompiler.Compile("import Lib\nfunc main() -> ti<12> { var s: Lib.Secret = Lib.make(); s.bump(); return s.read(); }","Main.triad",_=>module);
        Assert.AreEqual(5,(int)new TirInterpreter().Run(c.Validated).Number);
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("import Lib\nfunc main() -> ti<12> { let s: Lib.Secret = Lib.make(); return s.hidden(); }","Main.triad",_=>module));
    }
    /// <summary>Verifies void early returns and nested mutating self calls write back behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void VoidEarlyReturnsAndNestedMutatingSelfCallsWriteBack()
    {
        var c=TriadCompiler.Compile("struct C { var n: ti<12>; mutating func add() -> void { self.n = self.n + 1; } mutating func update(stop: bool) -> void { self.add(); if stop { return; } self.add(); } } func main() -> ti<12> { var c: C = C(n:0); c.update(true); c.update(false); return c.n; }");
        Assert.AreEqual(3,(int)new TirInterpreter().Run(c.Validated).Number);
    }
    /// <summary>Verifies method arguments use nominal types and nonmutating receivers are snapshots behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void MethodArgumentsUseNominalTypesAndNonmutatingReceiversAreSnapshots()
    {
        var c=TriadCompiler.Compile("struct C { var n: ti<12>; mutating func bump() -> ti<12> { self.n = self.n + 1; return self.n; } func sum(x: ti<12>) -> ti<12> { return self.n + x; } } func main() -> ti<12> { var c: C = C(n:1); return c.sum(c.bump()); }");
        Assert.AreEqual(3,(int)new TirInterpreter().Run(c.Validated).Number);
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("enum A: ti<12> { x } enum B: ti<12> { x } struct S { let n: ti<12>; func same(a: A) -> A { return a; } } func main() -> ti<12> { let s: S = S(n:0); let a: A = s.same(B.x); return 0; }"));
    }
}
