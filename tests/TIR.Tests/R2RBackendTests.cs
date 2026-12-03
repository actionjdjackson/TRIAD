using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class R2RBackendTests
{
    private static TirProgram Parse(string body, string type = "ti<2>") =>
        TirParser.Parse($"func @test() -> {type} {{ {body} }}");

    [TestMethod]
    public void ValidatedAndRawPathsAreIdenticalAndDeterministic()
    {
        var p=Parse("entry: %a: ti<2> = const 4 ret %a");
        Assert.AreEqual(R2RBackend.Emit(p), R2RBackend.Emit(TirValidator.Validate(p)));
        Assert.AreEqual(R2RBackend.Emit(p), R2RBackend.Emit(p));
    }

    [TestMethod]
    public void RawInputMustPassStaticValidation()
    {
        var p=Parse("entry: ret %missing");
        Assert.ThrowsExactly<TirValidationException>(()=>R2RBackend.Emit(p));
    }

    [TestMethod]
    public void WidthAndUnsupportedOperationsFailBeforeEmission()
    {
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(Parse("entry: %a: ti<13> = const 0 ret %a","ti<13>")));
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(Parse("entry: %a: ti<2> = const 1 %b: ti<2> = tmul.checked %a, %a ret %b")));
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(Parse("entry: %n: ti<2> = const 1 %b: buf<trit> = mem.alloc %n ret %n")));
    }

    [TestMethod]
    public void BudgetHasExplicitSupportedBounds()
    {
        var p=Parse("entry: %a: ti<2> = const 0 ret %a");
        foreach(int n in new[]{int.MinValue,0,1_000_001,int.MaxValue})
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>R2RBackend.Emit(p,n));
        _=R2RBackend.Emit(p,1); _=R2RBackend.Emit(p,1_000_000);
    }

    [TestMethod]
    public void RegisterExhaustionIsRejected()
    {
        string defs=string.Join(" ",Enumerable.Range(0,22).Select(i=>$"%a{i}: ti<2> = const 0"));
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(Parse($"entry: {defs} ret %a0")));
    }

    [TestMethod]
    public void BranchCopySpaceCountsTowardCapacity()
    {
        string defs=string.Join(" ",Enumerable.Range(0,20).Select(i=>$"%a{i}: ti<2> = const 0"));
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(Parse($"entry: {defs} br done(%a0) done(%p: ti<2>): ret %p")));
    }

    [TestMethod]
    public void AssemblySizeIsBoundedEvenWithoutManyDefinitions()
    {
        var blocks=new Dictionary<string,TirBlock>();
        for(int i=0;i<150;i++) blocks.Add($"b{i}", new([],[],new Branch(new BranchTarget($"b{(i+1)%150}"))));
        // Entry cannot have predecessors; use a separate parameterless entry.
        blocks.Add("entry",new([],[],new Branch(new BranchTarget("b0"))));
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(new TirProgram("entry",TirType.Trit,blocks)));
    }

    [TestMethod]
    public void ValidatedSnapshotCannotBeMutatedByCaller()
    {
        var ops=new List<TirInstruction>{new ConstOp("%a",TirValue.Create(TirType.Trit,1))};
        var p=new TirProgram("entry",TirType.Trit,new Dictionary<string,TirBlock>{{"entry",new([],ops,new Return("%a"))}});
        var valid=TirValidator.Validate(p);
        string before=R2RBackend.Emit(valid);
        ops.Clear();
        Assert.AreEqual(before,R2RBackend.Emit(valid));
    }
}
