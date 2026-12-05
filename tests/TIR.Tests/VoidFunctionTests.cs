using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class VoidFunctionTests
{
    internal static string[] NativePrograms=>[
        "func main() -> void {}",
        "func main() -> void { return; }",
        """
        func show(n: ti<12>) -> void {
            if n == 2 { return; }
            print(n)
        }
        func main() -> void {
            for (var i: ti<12> = 0; i < 4; i++) { show(i); }
            print("done")
        }
        """,
        """
        func value(n: ti<12>) -> ti<12> { print(n); return n; }
        func pair(a: ti<12>, b: ti<12>) -> void { print("{a},{b}"); }
        func main() -> void {
            pair(value(1), value(2))
            value(3)
        }
        """,
        "func noop() -> void { return; } func main() -> ti<12> { noop(); return 7; }",
        """
        func choose(t: trit) -> void {
            if t {
                -=> { print("negative"); return; }
                0=> { return; }
                +=> { print("positive"); return; }
            }
        }
        func main() -> void { choose(-1); choose(0); choose(1); }
        """
    ];
    private static Compilation C(string source)=>TriadCompiler.Compile(source);
    private static string Output(Compilation c)
    {
        using var output=new StringWriter();var result=new TirInterpreter().Run(c.Validated,output:output);
        Assert.AreEqual(TirType.Void,result.Type);
        Assert.AreEqual(TirValue.Void,result);
        return output.ToString().Replace("\r\n","\n");
    }
    [TestMethod]
    public void EmptyAndExplicitVoidReturnsHaveNoValue()
    {
        foreach(string source in NativePrograms.Take(2))
        {
            var c=C(source);Assert.AreEqual("",Output(c));
            Assert.AreEqual(TirType.Void,new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText)).Type);
            Assert.ThrowsExactly<InvalidOperationException>(()=>_ = new TirInterpreter().Run(c.Validated).Number);
            _=MacOSArm64Backend.EmitC(c.Validated);_=R2RBackend.Emit(c.Validated);_=NativeRebel6Backend.Emit(c.Validated);
        }
    }
    [TestMethod]
    public void BareReturnExitsCalleeAndLoopContinues()=>Assert.AreEqual("0\n1\n3\ndone\n",Output(C(NativePrograms[2])));
    [TestMethod]
    public void ArgumentsAndDiscardedResultsExecuteOnceInOrder()=>Assert.AreEqual("1\n2\n1,2\n3\n",Output(C(NativePrograms[3])));
    [TestMethod]
    public void ScalarCallerAndExhaustiveVoidBranchesWork()
    {
        Assert.AreEqual(7,(int)new TirInterpreter().Run(C(NativePrograms[4]).Validated).Number);
        Assert.AreEqual("negative\npositive\n",Output(C(NativePrograms[5])));
        Assert.AreEqual("",Output(C("func main() -> void { return\n}")));
    }
    [TestMethod]
    public void DiscardingAResultDoesNotDiscardItsTrap()
    {
        var c=C("func f() -> ti<12> { return 1 / 0; } func main() -> void { f(); }");
        Assert.ThrowsExactly<DivideByZeroException>(()=>new TirInterpreter().Run(c.Validated));
    }
    [TestMethod]
    public void ImportedPublicVoidCallsRetainPrivateHelpers()
    {
        var c=TriadCompiler.Compile("import Chemistry\nfunc main() -> void { Chemistry.Show(); }","main.triad",_=>
            "func helper() -> void { print(\"stable\"); } public func Show() -> void { helper(); }");
        Assert.AreEqual("stable\n",Output(c));
    }
    [TestMethod]
    [DataRow("func f() -> void {} func main() -> void { print([f()]); }")]
    [DataRow("algebra A extends std for ti<12> { override infix + (a: ti<12>, b: ti<12>) -> ti<12> { return a; } } func f() -> ti<12> { return 1; } func main() -> void { @algebra(A) { f() + 1; } }")]
    [DataRow("func main() -> void { return 1; }")]
    [DataRow("func main() -> ti<12> { return; }")]
    [DataRow("func main() -> ti<12> { return\n1; }")]
    [DataRow("func main() -> void { let x: void = 0; }")]
    [DataRow("func f(x: void) -> void {} func main() -> void {}")]
    [DataRow("func main() -> void { let xs: [void] = []; }")]
    [DataRow("func f() -> void {} func main() -> void { print(f()); }")]
    [DataRow("func f() -> void {} func main() -> ti<12> { return f(); }")]
    [DataRow("func f() -> void {} func main() -> void { return f(); }")]
    [DataRow("func f() -> void {} func main() -> void { let x: ti<12> = f(); }")]
    [DataRow("func f() -> void {} func main() -> void { if f() {} }")]
    [DataRow("func f() -> void {} func g(x: ti<12>) -> void {} func main() -> void { g(f()); }")]
    [DataRow("func f() -> void {} func main() -> void { print(\"{f()}\"); }")]
    [DataRow("func main() -> void { missing(); }")]
    [DataRow("func f(x: ti<12>) -> void {} func main() -> void { f(); }")]
    [DataRow("func f(x: ti<12>) -> void {} func main() -> void { f(true); }")]
    [DataRow("func main() -> void { return; print(1); }")]
    [DataRow("func f() -> ti<12> {} func main() -> void { f(); }")]
    [DataRow("func f() -> void { f(); } func main() -> void {}")]
    [DataRow("func main() -> void { let x: ti<12> = 1; x.count; }")]
    public void InvalidVoidUsageIsRejected(string source)=>Assert.ThrowsExactly<TriadException>(()=>C(source));
    [TestMethod]
    public void VoidIsOnlyATirReturnSignatureNotAnSsaValue()
    {
        var p=new TirProgram("entry",TirType.Void,new Dictionary<string,TirBlock>{["entry"]=new([],[],new ReturnVoid())});
        var validated=TirValidator.Validate(p);
        Assert.AreEqual(TirValue.Void,new TirInterpreter().Run(validated,1));
        Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(p with {ReturnType=TirType.Ti(12)}));
        foreach(var block in new[]{
            new TirBlock([new("%v",TirType.Void)],[],new ReturnVoid()),
            new TirBlock([],[new ConstOp("%v",TirValue.Void)],new ReturnVoid()),
            new TirBlock([],[new ConstOp("%v",TirValue.Create(TirType.Ti(12),0))],new Return("%v"))})
            Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(p with {Blocks=new Dictionary<string,TirBlock>{["entry"]=block}}));
        Assert.ThrowsExactly<ArgumentException>(()=>TirType.Buffer(TirType.Void));
        Assert.ThrowsExactly<TirValidationException>(()=>TirParser.ParseAndValidate("func @main() -> ti<12> { entry: ret }"));
    }
}
