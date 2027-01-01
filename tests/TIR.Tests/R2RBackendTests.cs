using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains r2 r backend behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class R2RBackendTests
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
        Assert.AreEqual(R2RBackend.Emit(p), R2RBackend.Emit(TirValidator.Validate(p)));
        Assert.AreEqual(R2RBackend.Emit(p), R2RBackend.Emit(p));
    }
    /// <summary>Verifies raw input must pass static validation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RawInputMustPassStaticValidation()
    {
        var p=Parse("entry: ret %missing");
        Assert.ThrowsExactly<TirValidationException>(()=>R2RBackend.Emit(p));
    }
    /// <summary>Verifies width and unsupported operations fail before emission behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void WidthAndUnsupportedOperationsFailBeforeEmission()
    {
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(Parse("entry: %a: ti<20> = const 0 ret %a","ti<20>")));
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(Parse("entry: %n: ti<2> = const 1 %b: buf<tf<3,2>> = mem.alloc %n ret %n")));
    }
    /// <summary>Verifies scalar buffers lower and memory profiles are bounded behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ScalarBuffersLowerAndMemoryProfilesAreBounded()
    {
        var p=Parse("""
            entry:
              %n: ti<2> = const 1
              %i: ti<2> = const 0
              %v: trit = const -1
              %b: buf<trit> = mem.alloc %n
              mem.store %b, %i, %v
              %r: trit = mem.load %b, %i
              ret %r
            ""","trit");
        string assembly=R2RBackend.Emit(p);
        StringAssert.Contains(assembly,"imageend:");
        StringAssert.Contains(assembly,"invalid_allocation_size:");
        StringAssert.Contains(assembly,"out_of_bounds:");
        StringAssert.Contains(assembly,"li t0, 2048\n    add t0, sp, t0");
        Assert.IsFalse(assembly.Contains("addi t0, sp, 2048",StringComparison.Ordinal));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>R2RBackend.Emit(p,maxCells:6_385,maxAllocations:10_000));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>R2RBackend.Emit(p,maxCells:-1));
        _=R2RBackend.Emit(TirParser.ParseAndValidate("""
            func @bool_buffer() -> bool {
              entry:
                %one: ti<19> = const 1
                %zero: ti<19> = const 0
                %buffer: buf<bool> = mem.alloc %one
                %value: bool = mem.load %buffer, %zero
                ret %value
            }
            """));
        _=R2RBackend.Emit(TirParser.ParseAndValidate("""
            func @wide_buffer() -> ti<19> {
              entry:
                %one: ti<19> = const 1
                %buffer: buf<ti<19>> = mem.alloc %one
                %length: ti<19> = mem.len %buffer
                ret %length
            }
            """));
        _=R2RBackend.Emit(TirParser.ParseAndValidate("""
            func @wide_count() -> ti<12> {
              entry:
                %one: ti<20> = const 1
                %buffer: buf<trit> = mem.alloc %one
                %result: ti<12> = const 0
                ret %result
            }
            """));
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(TirParser.ParseAndValidate("""
            func @wider_count() -> ti<12> {
              entry:
                %one: ti<41> = const 1
                %buffer: buf<trit> = mem.alloc %one
                %result: ti<12> = const 0
                ret %result
            }
            """)));
        StringAssert.Contains(R2RBackend.Emit(BufferPressureProgram()),"sw ");
    }
    /// <summary>Verifies buffer pressure program behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static TirProgram BufferPressureProgram()
    {
        string values=string.Join(" ",Enumerable.Range(0,21).Select(i=>$"%v{i}: ti<12> = const {i}"));
        string sums=string.Join(" ",Enumerable.Range(1,20).Select(i=>$"%s{i}: ti<12> = tadd.checked {(i==1?"%v0":$"%s{i-1}")}, %v{i}"));
        return Parse($"entry: {values} %n: ti<12> = const 1 %b: buf<trit> = mem.alloc %n {sums} %length: ti<12> = mem.len %b ret %s20","ti<12>");
    }
    /// <summary>Verifies budget has explicit supported bounds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BudgetHasExplicitSupportedBounds()
    {
        var p=Parse("entry: %a: ti<2> = const 0 ret %a");
        foreach(int n in new[]{int.MinValue,0,1_000_001,int.MaxValue})
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>R2RBackend.Emit(p,n));
        _=R2RBackend.Emit(p,1); _=R2RBackend.Emit(p,1_000_000);
    }
    /// <summary>Verifies register pressure spills to stack behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RegisterPressureSpillsToStack()
    {
        StringAssert.Contains(R2RBackend.Emit(Rebel6CompatRegisterTests.Pressure(21)),"sw ");
    }
    /// <summary>Verifies branch copies reuse registers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BranchCopiesReuseRegisters()
    {
        string defs=string.Join(" ",Enumerable.Range(0,20).Select(i=>$"%a{i}: ti<2> = const 0"));
        _=R2RBackend.Emit(Parse($"entry: {defs} br done(%a0) done(%p: ti<2>): ret %p"));
    }
    /// <summary>Verifies assembly size is bounded even without many definitions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AssemblySizeIsBoundedEvenWithoutManyDefinitions()
    {
        var blocks=new Dictionary<string,TirBlock>();
        for(int i=0;i<150;i++) blocks.Add($"b{i}", new([],[],new Branch(new BranchTarget($"b{(i+1)%150}"))));
        // Entry cannot have predecessors; use a separate parameterless entry.
        blocks.Add("entry",new([],[],new Branch(new BranchTarget("b0"))));
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(new TirProgram("entry",TirType.Trit,blocks)));
    }
    /// <summary>Verifies validated snapshot cannot be mutated by caller behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
