using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains rv32 spill behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class Rv32SpillTests
{
    /// <summary>Verifies with pressure behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="input">The input the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static ValidatedProgram WithPressure(ValidatedProgram input)
    {
        var p=input.Program;
        var t=TirType.Ti(12);
        var blocks=p.Blocks.ToDictionary(k=>k.Key,k=>k.Value);
        foreach(var (name,b) in p.Blocks)
        {
            var instructions=b.Instructions.ToList();
            if(name==p.Entry)
                instructions.InsertRange(0,Enumerable.Range(0,24).Select(i=>
                    new ConstOp("pressure"+i,TirValue.Create(t,i-12))));
            if(b.Terminator is Return or ReturnVoid)
                for(int i=1;i<24;i++)
                    instructions.Add(new AddOp("pressureSum"+name+i,t,i==1?"pressure0":"pressureSum"+name+(i-1),"pressure"+i));
            blocks[name]=b with {Instructions=instructions};
        }
        return TirValidator.Validate(p with {Blocks=blocks});
    }
    /// <summary>Verifies cases behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static IEnumerable<(ValidatedProgram Program,int Budget)> Cases()
    {
        foreach(int count in new[]{1,3,25})
        {
            string defs=string.Join(" ",Enumerable.Range(0,24).Select(i=>$"%v{i}: ti<12> = const {i+1}"));
            string parameters=string.Join(",",Enumerable.Range(0,24).Select(i=>$"%p{i}: ti<12>"));
            string args=string.Join(",",Enumerable.Range(0,24).Select(i=>$"%v{i}"));
            string rotated=string.Join(",",Enumerable.Range(0,24).Select(i=>$"%p{(i+1)%24}"));
            yield return (TirParser.ParseAndValidate($"func @rotate() -> ti<12> {{ entry: {defs} %zero: ti<12> = const 0 %one: ti<12> = const 1 %n: ti<12> = const {count} br loop({args},%n) loop({parameters},%left: ti<12>): %cmp: trit = tcmp3 %left,%zero switch3 %cmp,exit,exit,body body: %next: ti<12> = tsub.checked %left,%one br loop({rotated},%next) exit: ret %p0 }}"),10000);
        }
        foreach(int n in new[]{21,40,80})yield return (Rebel6CompatRegisterTests.Pressure(n),10000);
        foreach(var p in UnifiedRv32Tests.Cases())yield return (WithPressure(p),10000);
        foreach(var (p,_) in Rebel6CompatRegisterTests.Cases().Skip(18))
            yield return (WithPressure(p),10000);
        foreach(var (p,budget,_,_) in Rebel6CompatLoopTests.Cases())
            yield return (WithPressure(p),budget+24);
    }
    /// <summary>Verifies stack smoke behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static string StackSmoke()
    {
        // Adjacent words, signed extrema, largest supported frame and restored sp.
        var s=new System.Text.StringBuilder(".text\n.align 6\n.globl main\nmain:\n    li gp, 1\n    addi s0, sp, 0\n    addi sp, sp, -2032\n");
        int[] values=[int.MinValue,-581130733,-1,0,1,581130733,int.MaxValue];
        for(int i=0;i<values.Length;i++)s.AppendLine($"    li t0, {values[i]}\n    sw t0, {i*4}(sp)");
        s.AppendLine("    li t0, -123\n    sw t0, 2028(sp)");
        for(int i=0;i<values.Length;i++)s.AppendLine($"    lw t1, {i*4}(sp)\n    li t0, {values[i]}\n    bne t0, t1, fail");
        s.AppendLine("    lw t1, 2028(sp)\n    li t0, -123\n    bne t0, t1, fail\n    addi sp, sp, 2032\n    bne sp, s0, fail\n    jal zero, pass\nfail:\n    li a0, 1\n    ecall\npass:\n    li a0, 0\n    ecall\n.data");
        return s.ToString();
    }
    /// <summary>Verifies spills are deterministic bounded and leave small programs unchanged behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SpillsAreDeterministicBoundedAndLeaveSmallProgramsUnchanged()
    {
        Assert.IsFalse(R2RBackend.Emit(Rebel6CompatRegisterTests.Pressure(20)).Contains("(sp)",StringComparison.Ordinal));
        var p=Rebel6CompatRegisterTests.Pressure(40);
        string a=R2RBackend.Emit(p);
        StringAssert.Contains(a,"lw ");
        StringAssert.Contains(a,"sw ");
        StringAssert.Contains(a,"verify:\n    addi sp, sp, ");
        Assert.AreEqual(a,R2RBackend.Emit(p));
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(Rebel6CompatRegisterTests.Pressure(530)));
    }
    /// <summary>Verifies pressure cases validate before emission behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PressureCasesValidateBeforeEmission()
    {
        int spilled=0;
        foreach(var (p,budget) in Cases())
        {
            string a=R2RBackend.Emit(p,budget);
            if(a.Contains("(sp)",StringComparison.Ordinal))spilled++;
        }
        Assert.IsGreaterThan(300,spilled);
    }
}
