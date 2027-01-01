using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains native rebel6 backend behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class NativeRebel6BackendTests
{
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirProgram Parse(string body, string type = "ti<2>") =>
        TirParser.Parse($"func @test() -> {type} {{ {body} }}");
    /// <summary>Verifies validated and raw paths are identical and deterministic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ValidatedAndRawPathsAreIdenticalAndDeterministic()
    {
        var p=Parse("entry: %a: ti<2> = const 4 ret %a");
        Assert.AreEqual(NativeRebel6Backend.Emit(p), NativeRebel6Backend.Emit(TirValidator.Validate(p)));
        Assert.AreEqual(NativeRebel6Backend.Emit(p), NativeRebel6Backend.Emit(p));
    }
    /// <summary>Verifies raw input must pass static validation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RawInputMustPassStaticValidation()
    {
        var p=Parse("entry: ret %missing");
        Assert.ThrowsExactly<TirValidationException>(()=>NativeRebel6Backend.Emit(p));
    }
    /// <summary>Verifies width and unsupported operations fail before emission behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void WidthAndUnsupportedOperationsFailBeforeEmission()
    {
        Assert.ThrowsExactly<NotSupportedException>(()=>NativeRebel6Backend.Emit(Parse("entry: %a: ti<13> = const 0 ret %a","ti<13>")));
        Assert.ThrowsExactly<NotSupportedException>(()=>NativeRebel6Backend.Emit(Parse("entry: %n: ti<2> = const 1 %b: buf<ti<13>> = mem.alloc %n ret %n")));
    }
    /// <summary>Verifies budget has explicit supported bounds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BudgetHasExplicitSupportedBounds()
    {
        var p=Parse("entry: %a: ti<2> = const 0 ret %a");
        foreach(int n in new[]{int.MinValue,0,1_000_001,int.MaxValue})
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>NativeRebel6Backend.Emit(p,n));
        _=NativeRebel6Backend.Emit(p,1); _=NativeRebel6Backend.Emit(p,1_000_000);
    }
    /// <summary>Verifies register pressure uses deterministic spills behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RegisterPressureUsesDeterministicSpills()
    {
        var program = Rebel6CompatRegisterTests.Pressure(22);
        string assembly = NativeRebel6Backend.Emit(program);
        Assert.AreEqual(assembly, NativeRebel6Backend.Emit(program));
        StringAssert.Contains(assembly, "addi.t sp, sp, -4");
        StringAssert.Contains(assembly, "sw.t sp, x59, 0");
        StringAssert.Contains(assembly, "lw.t x55, sp, 0");
        StringAssert.Contains(assembly, "finish:\naddi.t sp, sp, 4");
    }
    /// <summary>Verifies twenty one live values need no frame behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TwentyOneLiveValuesNeedNoFrame()
    {
        var assembly = NativeRebel6Backend.Emit(Rebel6CompatRegisterTests.Pressure(21));
        Assert.DoesNotContain(" sp,", assembly);
    }
    /// <summary>Verifies spill instructions count against image limit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SpillInstructionsCountAgainstImageLimit()
    {
        Assert.ThrowsExactly<NotSupportedException>(() =>
            NativeRebel6Backend.Emit(Rebel6CompatRegisterTests.Pressure(45)));
    }
    /// <summary>Verifies branch copies reuse registers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BranchCopiesReuseRegisters()
    {
        string defs=string.Join(" ",Enumerable.Range(0,20).Select(i=>$"%a{i}: ti<2> = const 0"));
        _=NativeRebel6Backend.Emit(Parse($"entry: {defs} br done(%a0) done(%p: ti<2>): ret %p"));
    }
    /// <summary>Verifies assembly size is bounded even without many definitions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AssemblySizeIsBoundedEvenWithoutManyDefinitions()
    {
        var blocks=new Dictionary<string,TirBlock>();
        for(int i=0;i<150;i++) blocks.Add($"b{i}", new([],[],new Branch(new BranchTarget($"b{(i+1)%150}"))));
        // Entry cannot have predecessors; use a separate parameterless entry.
        blocks.Add("entry",new([],[],new Branch(new BranchTarget("b0"))));
        Assert.ThrowsExactly<NotSupportedException>(()=>NativeRebel6Backend.Emit(new TirProgram("entry",TirType.Trit,blocks)));
    }
    /// <summary>Verifies validated snapshot cannot be mutated by caller behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ValidatedSnapshotCannotBeMutatedByCaller()
    {
        var ops=new List<TirInstruction>{new ConstOp("%a",TirValue.Create(TirType.Trit,1))};
        var p=new TirProgram("entry",TirType.Trit,new Dictionary<string,TirBlock>{{"entry",new([],ops,new Return("%a"))}});
        var valid=TirValidator.Validate(p);
        string before=NativeRebel6Backend.Emit(valid);
        ops.Clear();
        Assert.AreEqual(before,NativeRebel6Backend.Emit(valid));
    }
    /// <summary>Verifies comparison uses one native compare and native exit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ComparisonUsesOneNativeCompareAndNativeExit()
    {
        string assembly = NativeRebel6Backend.Emit(Parse("entry: %a: ti<2> = const -1 %b: ti<2> = const 1 %c: trit = tcmp3 %a, %b ret %c", "trit"));
        Assert.AreEqual(1, assembly.Split('\n').Count(l => l.StartsWith("cmp.t ")));
        StringAssert.Contains(assembly, "addi.t a0, a2, 0\nli.t a7, 93\necall.t");
        Assert.DoesNotContain("jalr", assembly);
        Assert.DoesNotContain("slt", assembly);
        foreach (string line in assembly.Split('\n').Where(l => l.Length > 0 && !l.StartsWith('.') && !l.EndsWith(':')))
            Assert.EndsWith(".t", line.Split(' ')[0], line);
    }
    /// <summary>Verifies loop copies capture both sources before binding either parameter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LoopCopiesCaptureBothSourcesBeforeBindingEitherParameter()
    {
        var p=Parse("entry: %a: ti<2> = const 1 %b: ti<2> = const 2 br loop(%a, %b) loop(%x: ti<2>, %y: ti<2>): br loop(%y, %x)");
        string assembly=NativeRebel6Backend.Emit(p);
        StringAssert.Contains(assembly, "addi.t t5, x32, 0\naddi.t x32, x33, 0\naddi.t x33, t5, 0");
    }
    /// <summary>Verifies arithmetic has both destination range checks behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ArithmeticHasBothDestinationRangeChecks()
    {
        string assembly=NativeRebel6Backend.Emit(Parse("entry: %a: ti<2> = const 4 %r: ti<2> = tadd.checked %a, %a ret %r"));
        StringAssert.Contains(assembly, "add.t x32, x32, x32\nli.t t3, -4\nblt.t x32, t3, overflow\nli.t t3, 4\nblt.t t3, x32, overflow");
        StringAssert.Contains(assembly, "overflow:\nli.t a2, 1");
        StringAssert.Contains(assembly, "limit:\nli.t a2, 2");
    }
}
