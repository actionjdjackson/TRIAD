using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains unified rv32 behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class UnifiedRv32Tests
{
    /// <summary>Verifies cases behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static IEnumerable<ValidatedProgram> Cases()
    {
        var t=TirType.Ti(3);
        // Executes a local helper step used by the surrounding test scenario.
                ValidatedProgram P(int a,int b,TirInstruction op)=>TirValidator.Validate(new TirProgram("entry",
            op is CmpBandOp or RangeOp or TritExtractOp?TirType.Trit:t,
            new Dictionary<string,TirBlock>{{"entry",new([], [new ConstOp("a",TirValue.Create(t,a)),new ConstOp("b",TirValue.Create(t,b)),new ConstOp("digit",TirValue.Create(TirType.Trit,1)),op],new Return("r"))}}));
        foreach(int a in new[]{-5,0,5})foreach(int b in new[]{-2,0,2})
        {
            yield return P(a,b,new MulOp("r",t,"a","b"));
            yield return P(a,b,new DivOp("r",t,"a","b"));
            yield return P(a,b,new RemOp("r",t,"a","b"));
            yield return P(a,b,new CmpBandOp("r","a","b","b"));
            yield return P(a,b,new RangeOp("r","a","b","a"));
            yield return P(a,b,new MinOp("r",t,"a","b"));
            yield return P(a,b,new MaxOp("r",t,"a","b"));
            foreach(var kind in Enum.GetValues<TritwiseKind>())yield return P(a,b,new TritwiseOp("r",t,kind,"a","b"));
        }
        foreach(int a in new[]{-13,-5,0,5,13})
        {
            yield return P(a,0,new AbsOp("r",t,"a"));
            yield return P(a,0,new TritwiseNegOp("r",t,"a"));
            foreach(int b in new[]{-1,0,1,2,3,4})
            {
                foreach(var kind in Enum.GetValues<TritShiftKind>())yield return P(a,b,new TritShiftOp("r",t,kind,"a","b"));
                yield return P(a,b,new TritExtractOp("r","a","b"));
                yield return P(a,b,new TritInsertOp("r",t,"a","b","digit"));
            }
        }
        yield return P(13,2,new MulOp("r",t,"a","b"));
        foreach(int n in new[]{0,1,2})yield return P(n,0,new EnumCheckOp("r",t,"a",[0,1]));
        yield return TirParser.ParseAndValidate("func @f() -> void { entry: ret }");
        foreach(string source in new[]{
            "func main() -> trit { return Trit.True; }",
            "@derive(equality) struct S { let x: ti<12> = 2; init(n: ti<12>) { self.x = n; } } func main() -> bool { let a: S = S(4); return a == S(4); }",
            "struct S { let x: ti<12> = 3; } const A: S = S(); func main() -> ti<12> { return A.x; }",
            "protocol P { mutating func add() -> ti<12>; mutating func twice() -> ti<12> { self.add(); return self.add(); } } struct S: P { var x: ti<12> = 0; mutating func add() -> ti<12> { self.x++; return self.x; } } func run<T: P>(s:T) -> ti<12> { var c:T = s; return c.twice(); } func main() -> ti<12> { return run(S()); }"
        })yield return TriadCompiler.Compile(source).Validated;
    }
    /// <summary>Verifies all rv32 entry points share capabilities and programs have no oracle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void AllRv32EntryPointsShareCapabilitiesAndProgramsHaveNoOracle()
    {
        foreach(var program in Cases())
        {
            string assembly=R2RBackend.Emit(program);
            Assert.DoesNotContain("pass:",assembly);
            Assert.DoesNotContain("fail:",assembly);
            _=Rebel6Rv32CompatBackend.Compile(program);
        }
        var annotated=TriadCompiler.Compile("@target(RV32I); func main() -> ti<19> { return 1; }");
        Assert.AreEqual(R2RBackend.Emit(annotated.Validated),TriadTargets.EmitAssembly(annotated));
    }
    /// <summary>Verifies program emission does not execute infinite programs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ProgramEmissionDoesNotExecuteInfinitePrograms()
    {
        var program=TirParser.ParseAndValidate("func @f() -> void { entry: br loop loop: br loop }");
        StringAssert.Contains(R2RBackend.Emit(program,1),"finish:");
        Assert.AreEqual(2,Rebel6Rv32CompatBackend.Compile(program,1).ExpectedStatus);
    }
}
