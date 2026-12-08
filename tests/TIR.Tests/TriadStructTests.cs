using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class TriadStructTests
{
    private const string Pair="struct Pair { public var x: ti<12>; public let y: ti<12>; } ";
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
    [TestMethod]
    public void ImportedTypesAndPrivateFactoryFields()
    {
        string module="public struct Item { var hidden: ti<12>; public let code: ti<12>; } public func make() -> Item { return Item(hidden:3,code:7); }";
        var c=TriadCompiler.Compile("import Library\nfunc main() -> ti<12> { let x: Library.Item = Library.make(); return x.code; }","Main.triad",_=>module);
        Assert.AreEqual(7,(int)new TirInterpreter().Run(c.Validated).Number);
        foreach(string body in new[]{"let x: Library.Item = Library.make(); return x.hidden;","let x: Library.Item = Library.Item(hidden:1,code:2); return x.code;"})
            Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("import Library\nfunc main() -> ti<12> { "+body+" }","Main.triad",_=>module));
    }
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
    [TestMethod]
    public void StructsAreNominalAndRecursiveLayoutsAreRejected()
    {
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Pair+"struct Other { var x: ti<12>; let y: ti<12>; } func main() -> ti<12> { let p: Pair = Other(x:1,y:2); return p.x; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("struct Node { var next: Node; } func main() -> ti<12> { return 0; }"));
    }

    [TestMethod]
    public void ConstructorArgumentsExecuteOnceInWrittenOrder()
    {
        var c=TriadCompiler.Compile(Pair+"func main() -> ti<12> { var a: [ti<12>] = [1,2,3]; let p: Pair = Pair(y:a.pop,x:a.pop); return p.y - p.x; }");
        Assert.AreEqual(1,(int)new TirInterpreter().Run(c.Validated).Number);
        var interpolated=TriadCompiler.Compile(Pair+"func main() -> string { return \"{Pair(x:1,y:2).x}\"; }");
        Assert.AreEqual("1",new TirInterpreter().Run(interpolated.Validated).Text);
    }
    [TestMethod]
    public void EnumFieldsKeepNominalIdentity()
    {
        var c=TriadCompiler.Compile("enum Color: ti<12> { red, blue } struct Item { let color: Color; } func main() -> bool { let p: Item = Item(color:Color.red); return p.color == Color.red; }");
        Assert.AreEqual(1,(int)new TirInterpreter().Run(c.Validated).Number);
    }
    [TestMethod]
    public void ExportedConstructorAndPrivateTypeVisibility()
    {
        var source="import Library\nfunc main() -> ti<12> { let p: Library.Pair = Library.Pair(y:2,x:5); return p.x; }";
        var c=TriadCompiler.Compile(source,"Main.triad",_=>"public "+Pair);
        Assert.AreEqual(5,(int)new TirInterpreter().Run(c.Validated).Number);
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(source,"Main.triad",_=>Pair));
    }
    [TestMethod]
    public void NestedLetAndUnusedInvalidDefinitionsAreRejected()
    {
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Pair+"struct Box { let p: Pair; } func main() -> ti<12> { var b: Box = Box(p:Pair(x:1,y:2)); b.p.x = 4; return 0; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Pair+"func unused(p: Pair) -> ti<12> { return p.missing; } func main() -> ti<12> { return 0; }"));
    }
}
