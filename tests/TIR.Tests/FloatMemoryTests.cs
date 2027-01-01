using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains float memory behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class FloatMemoryTests
{
    private const string Setup="%n: ti<12> = const 2 %i: ti<12> = const 0 %b: buf<tf<2,2>> = mem.alloc %n ";
    /// <summary>Verifies p behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram P(string body,string type="tf<2,2>")=>TirParser.ParseAndValidate($"func @f() -> {type} {{ entry: {body} }}");
    /// <summary>Verifies native cases behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static IEnumerable<(ValidatedProgram Program,int Steps,long Cells,long Allocations)> NativeCases()
    {
        foreach(string constant in new[]{"0, 1, evenrank","1, 243, evenrank","-1, 3, evenrank","5, 1, towardzero","nan","pinf","ninf"})
            yield return (P(Setup+$"%f: tf<2,2> = fconst {constant} mem.store %b, %i, %f %v: tf<2,2> = mem.load %b, %i ret %v"),100,2,1);
        foreach(var (p,e) in new[]{(2,2),(18,9),(256,9)})
            yield return(P($"%n: ti<12> = const 2 %i: ti<12> = const 1 %b: buf<tf<{p},{e}>> = mem.alloc %n %v: tf<{p},{e}> = mem.load %b, %i ret %v",$"tf<{p},{e}>"),100,2,1);
        yield return(P(Aliasing),100,4,2);
        yield return(P(Loop),100,3,3);
        yield return(P(Loop),100,2,3);
        yield return(P(Loop),100,3,2);
        yield return(P(Setup+"%v: tf<2,2> = mem.load %b, %i ret %v"),4,2,1);
        yield return(P(Setup+"%v: tf<2,2> = mem.load %b, %i ret %v"),5,2,1);
        yield return(P(Setup+"%v: ti<1> = mem.len %b ret %v","ti<1>"),100,2,1);
        foreach(int index in new[]{-1,2})
        {
            string prefix=Setup.Replace("%i: ti<12> = const 0",$"%i: ti<12> = const {index}");
            yield return(P(prefix+"%v: tf<2,2> = mem.load %b, %i ret %v"),100,2,1);
            yield return(P(prefix+"%v: tf<2,2> = fconst nan mem.store %b, %i, %v ret %v"),100,2,1);
        }
        yield return(P(Setup.Replace("const 2","const 0")+"%v: ti<12> = mem.len %b ret %v","ti<12>"),100,0,1);
        yield return(P(Setup.Replace("const 2","const 0")+"%v: tf<2,2> = mem.load %b, %i ret %v"),100,0,1);
        yield return(P(Setup.Replace("const 2","const -1")+"ret %i","ti<12>"),100,2,1);
        yield return(P(Setup+"ret %i","ti<12>"),100,1,1);
        yield return(P(Setup+"ret %i","ti<12>"),100,2,0);
        yield return(P("%n: ti<12> = const 0 br loop loop: %b: buf<tf<2,2>> = mem.alloc %n br loop","ti<12>"),100,0,2);
        yield return(P(Setup+$"%huge: ti<256> = const {BigInteger.Pow(3,100)} %v: tf<2,2> = mem.load %b, %huge ret %v"),100,2,1);
    }
    private const string Aliasing=Setup+"""
        %other: buf<tf<2,2>> = mem.alloc %n %c: trit = const 0
        %alias: buf<tf<2,2>> = tselect3 %c, %other, %b, %other
        %f: tf<2,2> = fconst 1, 3, evenrank br update(%alias)
        update(%parameter: buf<tf<2,2>>):
        mem.store %parameter, %i, %f
        %original: tf<2,2> = mem.load %b, %i
        %untouched: tf<2,2> = mem.load %other, %i
        %r: tf<2,2> = fadd %original, %untouched, evenrank ret %r
        """;
    private const string Loop="""
        %one: ti<12> = const 1 %zero: ti<12> = const 0 %two: ti<12> = const 2
        %f: tf<2,2> = fconst 1, 3, evenrank %initial: buf<tf<2,2>> = mem.alloc %one
        br loop(%zero, %initial)
        loop(%i: ti<12>, %old: buf<tf<2,2>>):
        %fresh: buf<tf<2,2>> = mem.alloc %one
        %before: tf<2,2> = mem.load %old, %zero %new: tf<2,2> = mem.load %fresh, %zero
        %difference: tf<2,2> = fsub %before, %new, evenrank
        mem.store %fresh, %zero, %f %next: ti<12> = tadd.checked %i, %one
        %c: trit = tcmp3 %next, %two switch3 %c, loop(%next, %fresh), exit, exit
        exit: ret %difference
        """;
    /// <summary>Verifies every admitted float format initializes to canonical typed zero behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void EveryAdmittedFloatFormatInitializesToCanonicalTypedZero()
    {
        for(int p=2;p<=256;p++)for(int e=2;e<=9;e++)
        {
            var type=TirType.Tf(p,e);
            var program=P($"%n: ti<1> = const 1 %i: ti<1> = const 0 %b: buf<{type}> = mem.alloc %n %v: {type} = mem.load %b, %i ret %v",type.ToString());
            Assert.AreEqual(TirValue.FromFloat(type,TernaryFloat.Finite(type.FloatFormat,0,type.FloatFormat.Emin)),new TirInterpreter().Run(program));
        }
    }
    /// <summary>Verifies stores preserve finite encodings and specials without rounding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void StoresPreserveFiniteEncodingsAndSpecialsWithoutRounding()
    {
        foreach(string constant in new[]{"0, 1, evenrank","1, 243, evenrank","-1, 3, evenrank","5, 1, towardzero","nan","pinf","ninf"})
        {
            var expected=new TirInterpreter().Run(P($"%v: tf<2,2> = fconst {constant} ret %v"));
            var actual=new TirInterpreter().Run(P(Setup+$"%f: tf<2,2> = fconst {constant} mem.store %b, %i, %f %v: tf<2,2> = mem.load %b, %i ret %v"));
            Assert.AreEqual(expected,actual,constant);
        }
    }
    /// <summary>Verifies aliasing fresh allocations and fresh runs match buffer semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void AliasingFreshAllocationsAndFreshRunsMatchBufferSemantics()
    {
        var expected=FloatRounder.Round(new Rational(1,3),new FloatFormat(2,2),TieMode.EvenRank);
        foreach(string body in new[]{Aliasing,Loop})
        {
            var program=P(body);var interpreter=new TirInterpreter();
            Assert.ThrowsExactly<MemoryTrapException>(()=>interpreter.Run(program,maxCells:1));
            for(int i=0;i<2;i++)Assert.AreEqual(TirValue.FromFloat(TirType.Tf(2,2),expected),interpreter.Run(program));
        }
    }
    /// <summary>Verifies buffers without float operations select native aot behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void BuffersWithoutFloatOperationsSelectNativeAot()
    {
        var program=P(Setup+"%length: ti<12> = mem.len %b ret %length","ti<12>");
        Assert.IsTrue(NativeAotBackend.UsesFloats(program));
        Assert.AreEqual(new BigInteger(2),new TirInterpreter().Run(program).Number);
        StringAssert.Contains(NativeAotBackend.EmitCSharp(program),"TirType.Buffer(TirType.Tf(2,2))");
        Assert.ThrowsExactly<NotSupportedException>(()=>MacOSArm64Backend.EmitC(program));
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(program));
        Assert.ThrowsExactly<NotSupportedException>(()=>NativeRebel6Backend.Emit(program));
    }
    /// <summary>Verifies float memory bounds budgets and step counts are checked behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void FloatMemoryBoundsBudgetsAndStepCountsAreChecked()
    {
        foreach(int index in new[]{-1,2})
        {
            string prefix=Setup.Replace("%i: ti<12> = const 0",$"%i: ti<12> = const {index}");
            Assert.AreEqual("IndexOutOfBounds",Assert.ThrowsExactly<MemoryTrapException>(()=>new TirInterpreter().Run(P(prefix+"%v: tf<2,2> = mem.load %b, %i ret %v"))).Code);
            Assert.AreEqual("IndexOutOfBounds",Assert.ThrowsExactly<MemoryTrapException>(()=>new TirInterpreter().Run(P(prefix+"%v: tf<2,2> = fconst nan mem.store %b, %i, %v ret %v"))).Code);
        }
        var program=P(Setup+"%v: tf<2,2> = fconst nan mem.store %b, %i, %v %r: tf<2,2> = mem.load %b, %i ret %r");
        Assert.AreEqual("nan",new TirInterpreter().Run(program,7,2,1).DisplayValue());
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>new TirInterpreter().Run(program,6,2,1));
        Assert.ThrowsExactly<MemoryTrapException>(()=>new TirInterpreter().Run(program,7,1,1));
        Assert.ThrowsExactly<MemoryTrapException>(()=>new TirInterpreter().Run(program,7,2,0));
        Assert.ThrowsExactly<OverflowException>(()=>new TirInterpreter().Run(P(Setup+"%r: ti<1> = mem.len %b ret %r","ti<1>")));
    }
    /// <summary>Verifies exact element signatures are validated before execution behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("%v: tf<3,2> = mem.load %b, %i", "TypeMismatch")]
    [DataRow("%v: tf<2,3> = mem.load %b, %i", "TypeMismatch")]
    [DataRow("%v: ti<12> = mem.load %b, %i", "TypeMismatch")]
    [DataRow("%v: tf<3,2> = fconst nan mem.store %b, %i, %v", "TypeMismatch")]
    [DataRow("%v: tf<2,3> = fconst nan mem.store %b, %i, %v", "TypeMismatch")]
    [DataRow("mem.store %b, %i, %n", "TypeMismatch")]
    [DataRow("%v: tf<2,2> = fconst nan mem.store %b, %v, %v", "TypeMismatch")]
    [DataRow("mem.store %b, %i, %missing", "UndefinedValue")]
    [DataRow("br next(%b) next(%other: buf<tf<3,2>>):", "BranchArgumentType")]
    public void ExactElementSignaturesAreValidatedBeforeExecution(string op,string code)
        =>Assert.AreEqual(code,Assert.ThrowsExactly<TirValidationException>(()=>P(Setup+op+" ret %n","ti<12>")).Code);
    /// <summary>Verifies nested buffers and malformed float elements remain invalid behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NestedBuffersAndMalformedFloatElementsRemainInvalid()
    {
        var buffer=TirType.Buffer(TirType.Tf(2,2));Assert.IsTrue(buffer.IsValid);
        Assert.IsFalse(new TirType("buf",0,new TirType("tf",1,null,2)).IsValid);
        Assert.ThrowsExactly<ArgumentException>(()=>TirType.Buffer(buffer));
        Assert.ThrowsExactly<TirParseException>(()=>P("%n: ti<1> = const 1 %b: buf<buf<tf<2,2>>> = mem.alloc %n ret %n","ti<1>"));
        Assert.ThrowsExactly<TirValidationException>(()=>P(Setup+"ret %b","buf<tf<2,2>>"));
    }
}
