using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class ArrayMemoryTests
{
    private const string Setup="%n: ti<12> = const 2 %z: ti<12> = const 0 %v: ti<12> = const 7 %b: buf<ti<12>> = mem.alloc %n mem.store %b, %z, %v ";
    private static TirProgram P(string text)=>TirParser.Parse($"func @f() -> ti<12> {{ entry: {text} }}");
    [TestMethod]
    public void CopiesConcatenationsAndSlicesAllocateIndependentStorage()
    {
        var p=P(Setup+"""
            %c: buf<ti<12>> = mem.copy %b
            %d: buf<ti<12>> = mem.concat %b, %c
            %s: buf<ti<12>> = mem.slice %d, %n, %n
            mem.store %b, %z, %z
            print %b print %c print %d print %s
            %r: ti<12> = mem.load %s, %z ret %r
            """);
        using var output=new StringWriter();var result=new TirInterpreter().Run(p,output:output);
        Assert.AreEqual(new BigInteger(7),result.Number);
        Assert.AreEqual("[0, 0]\n[7, 0]\n[7, 0, 7, 0]\n[7, 0]\n",output.ToString().Replace("\r\n","\n"));
        Assert.ThrowsExactly<MemoryTrapException>(()=>new TirInterpreter().Run(p,maxCells:9,output:TextWriter.Null));
        Assert.ThrowsExactly<MemoryTrapException>(()=>new TirInterpreter().Run(p,maxAllocations:3,output:TextWriter.Null));
    }
    [TestMethod]
    [DataRow(-1,0)] [DataRow(0,-1)] [DataRow(3,0)] [DataRow(1,2)]
    public void SlicesCheckRangesBeforeAllocation(int start,int count)
    {
        var p=P(Setup+$"%start: ti<12> = const {start} %count: ti<12> = const {count} %s: buf<ti<12>> = mem.slice %b, %start, %count ret %n");
        Assert.AreEqual("IndexOutOfBounds",Assert.ThrowsExactly<MemoryTrapException>(()=>new TirInterpreter().Run(p,maxAllocations:1)).Code);
    }
    [TestMethod]
    public void SliceChecksHugeIndicesBeforeNarrowingAndAllowsEmptySuffix()
    {
        var p=P(Setup+$"%start: ti<256> = const {BigInteger.Pow(3,100)} %s: buf<ti<12>> = mem.slice %b, %start, %z ret %n");
        Assert.AreEqual("IndexOutOfBounds",Assert.ThrowsExactly<MemoryTrapException>(()=>new TirInterpreter().Run(p)).Code);
        p=P(Setup+"%s: buf<ti<12>> = mem.slice %b, %n, %z %length: ti<12> = mem.len %s ret %length");
        Assert.AreEqual(BigInteger.Zero,new TirInterpreter().Run(p,maxCells:2).Number);
    }
    [TestMethod]
    public void OutputIsValidatedAndBudgetedBeforeItsEffect()
    {
        using var output=new StringWriter();
        var invalid=P("%v: ti<12> = const 1 print %v print %missing ret %v");
        Assert.ThrowsExactly<TirValidationException>(()=>new TirInterpreter().Run(invalid,output:output));Assert.AreEqual("",output.ToString());
        var p=P("%v: ti<12> = const 1 print %v ret %v");
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>new TirInterpreter().Run(p,1,output:output));Assert.AreEqual("",output.ToString());
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>new TirInterpreter().Run(p,2,output:output));Assert.AreEqual("1\n",output.ToString().Replace("\r\n","\n"));
    }
    [TestMethod]
    [DataRow("%c: ti<12> = mem.copy %b")]
    [DataRow("%c: buf<tf<2,2>> = mem.copy %b")]
    [DataRow("%c: buf<ti<12>> = mem.copy %n")]
    [DataRow("%c: buf<ti<12>> = mem.concat %b, %n")]
    [DataRow("%c: buf<ti<13>> = mem.concat %b, %b")]
    [DataRow("%c: buf<ti<12>> = mem.slice %b, %b, %n")]
    [DataRow("%c: buf<ti<12>> = mem.slice %b, %z, %b")]
    [DataRow("%c: buf<ti<13>> = mem.slice %b, %z, %n")]
    public void BadCopyAndSliceSignaturesFailValidation(string instruction)=>Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(P(Setup+instruction+" ret %n")));
    [TestMethod]
    public void PrintCannotDefineSsaValueAndCopyUsesMustDominate()
    {
        var p=P("%v: ti<12> = const 1 ret %v");
        p=p with {Blocks=new Dictionary<string,TirBlock>{{"entry",new([], [new ConstOp("%v",TirValue.Create(TirType.Ti(12),1)),new PrintOp("%v") with{Dest="%illegal"}],new Return("%v"))}}};
        Assert.AreEqual("InvalidDestination",Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(p)).Code);
        p=P("%n: ti<12> = const 1 %c: trit = const 0 switch3 %c, left, right, right left: %b: buf<ti<12>> = mem.alloc %n br done right: br done done: %copy: buf<ti<12>> = mem.copy %b ret %n");
        Assert.AreEqual("DominanceViolation",Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(p)).Code);
    }
}
