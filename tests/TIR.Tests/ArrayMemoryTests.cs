using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains array memory behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ArrayMemoryTests
{
    private const string Setup="%n: ti<12> = const 2 %z: ti<12> = const 0 %v: ti<12> = const 7 %b: buf<ti<12>> = mem.alloc %n mem.store %b, %z, %v ";
    /// <summary>Verifies p behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirProgram P(string text)=>TirParser.Parse($"func @f() -> ti<12> {{ entry: {text} }}");
    /// <summary>Verifies copies concatenations and slices allocate independent storage behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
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
    /// <summary>Verifies slices check ranges before allocation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="start">The start the scenario value supplied by this test or contract helper.</param>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow(-1,0)] [DataRow(0,-1)] [DataRow(3,0)] [DataRow(1,2)]
    public void SlicesCheckRangesBeforeAllocation(int start,int count)
    {
        var p=P(Setup+$"%start: ti<12> = const {start} %count: ti<12> = const {count} %s: buf<ti<12>> = mem.slice %b, %start, %count ret %n");
        Assert.AreEqual("IndexOutOfBounds",Assert.ThrowsExactly<MemoryTrapException>(()=>new TirInterpreter().Run(p,maxAllocations:1)).Code);
    }
    /// <summary>Verifies slice checks huge indices before narrowing and allows empty suffix behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void SliceChecksHugeIndicesBeforeNarrowingAndAllowsEmptySuffix()
    {
        var p=P(Setup+$"%start: ti<256> = const {BigInteger.Pow(3,100)} %s: buf<ti<12>> = mem.slice %b, %start, %z ret %n");
        Assert.AreEqual("IndexOutOfBounds",Assert.ThrowsExactly<MemoryTrapException>(()=>new TirInterpreter().Run(p)).Code);
        p=P(Setup+"%s: buf<ti<12>> = mem.slice %b, %n, %z %length: ti<12> = mem.len %s ret %length");
        Assert.AreEqual(BigInteger.Zero,new TirInterpreter().Run(p,maxCells:2).Number);
    }
    /// <summary>Verifies output is validated and budgeted before its effect behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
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
    /// <summary>Verifies bad copy and slice signatures fail validation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="instruction">The instruction the scenario value supplied by this test or contract helper.</param>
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
    /// <summary>Verifies print cannot define ssa value and copy uses must dominate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void PrintCannotDefineSsaValueAndCopyUsesMustDominate()
    {
        var p=P("%v: ti<12> = const 1 ret %v");
        p=p with {Blocks=new Dictionary<string,TirBlock>{{"entry",new([], [new ConstOp("%v",TirValue.Create(TirType.Ti(12),1)),new PrintOp("%v") with{Dest="%illegal"}],new Return("%v"))}}};
        Assert.AreEqual("InvalidDestination",Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(p)).Code);
        p=P("%n: ti<12> = const 1 %c: trit = const 0 switch3 %c, left, right, right left: %b: buf<ti<12>> = mem.alloc %n br done right: br done done: %copy: buf<ti<12>> = mem.copy %b ret %n");
        Assert.AreEqual("DominanceViolation",Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(p)).Code);
    }
    /// <summary>Verifies only live elements participate in print concat and slice behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OnlyLiveElementsParticipateInPrintConcatAndSlice()
    {
        var p = P("""
            %n: ti<12> = const 2 %c: ti<12> = const 15 %z: ti<12> = const 0
            %a: buf<ti<12>> = mem.alloc.fixed %n,%c
            mem.store %a,%z,%c
            %b: buf<ti<12>> = mem.concat %a,%a
            %s: buf<ti<12>> = mem.slice %b,%n,%n
            print %a print %b print %s
            %k: ti<12> = mem.capacity %b %l: ti<12> = mem.capacity %s
            %r: ti<12> = tadd.checked %k,%l ret %r
            """);
        using var output = new StringWriter();
        Assert.AreEqual(new BigInteger(6), new TirInterpreter().Run(p, maxCells: 21, output: output).Number);
        Assert.AreEqual("[15, 0]\n[15, 0, 15, 0]\n[15, 0]\n", output.ToString().Replace("\r\n", "\n"));
        var invalid = P("%n: ti<12> = const 2 %c: ti<12> = const 15 " +
            "%a: buf<trit> = mem.alloc.capacity %n,%c %b: buf<trit> = mem.slice %a,%n,%n ret %n");
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(invalid)).Code);
    }
    /// <summary>Verifies explicit capacity requires integer sizes and buffer operands behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitCapacityRequiresIntegerSizesAndBufferOperands()
    {
        foreach (var instruction in new[] {
            "%a: buf<trit> = mem.alloc.capacity %b,%n",
            "%a: buf<trit> = mem.alloc.fixed %n,%b",
            "%a: ti<12> = mem.alloc.fixed %n,%n",
            "%a: ti<12> = mem.capacity %n",
            "%a: trit = mem.capacity %b" })
        {
            var p = P(Setup + instruction + " ret %n");
            Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(
                () => TirValidator.Validate(p)).Code);
        }
    }
}
