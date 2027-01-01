using System.Numerics;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm backend behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmBackendTests
{
    /// <summary>Verifies number behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static BigInteger Number(Triad.TernaryAlu.TritNumber n)
    {
        BigInteger result = 0;
        for (int i = n.Width - 1; i >= 0; i--) result = result * 3 + n.GetDigit(i);
        return result;
    }
    /// <summary>Verifies compare behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    
    private static void Compare(ValidatedProgram program, long budget = 1000)
    {
        TirValue? expected = null;
        TernaryVmTrap? trap = null;
        try { expected = new TirInterpreter().Run(program, budget); }
        catch (OverflowException) { trap = TernaryVmTrap.ArithmeticOverflow; }
        catch (DivideByZeroException) { trap = TernaryVmTrap.DivideByZero; }
        catch (ExecutionLimitExceededException) { trap = TernaryVmTrap.TirInstructionLimit; }
        var artifact = TernaryVmBackend.Compile(program, budget);
        // All compiled words also pass the public serialized-image loader.
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        var result = new TernaryVmMachine(image).Run(200_000);
        Assert.AreEqual(trap, result.Snapshot.Trap);
        Assert.AreEqual(trap is null ? TernaryVmStopReason.Halted : TernaryVmStopReason.Trapped, result.StopReason);
        if (trap is null)
        {
            Assert.AreEqual(expected!.Value.Type == TirType.Void ? BigInteger.Zero : expected.Value.Number, Number(result.Result));
            Assert.AreEqual(4096, result.Snapshot.StackPointer);
        }
    }
    /// <summary>Verifies arithmetic and comparisons match interpreter at narrow and word bounds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ArithmeticAndComparisonsMatchInterpreterAtNarrowAndWordBounds()
    {
        int cases = 0;
        foreach (int width in new[] { 1, 3, 12, 27 })
        {
            var t = TirType.Ti(width);
            foreach (var a in new[] { -t.MaxValue, -BigInteger.One, BigInteger.Zero, BigInteger.One, t.MaxValue }.Distinct())
            foreach (var b in new[] { -t.MaxValue, -BigInteger.One, BigInteger.Zero, BigInteger.One, t.MaxValue }.Distinct())
            {
                TirInstruction[] operations = [
                    new AddOp("r",t,"a","b"), new SubOp("r",t,"a","b"),
                    new MulOp("r",t,"a","b"), new DivOp("r",t,"a","b"),
                    new RemOp("r",t,"a","b"), new Cmp3Op("r","a","b")];
                foreach (var op in operations)
                {
                    var p = new TirProgram("entry", op is Cmp3Op ? TirType.Trit : t,
                        new Dictionary<string, TirBlock> { ["entry"] = new([], [
                            new ConstOp("a",TirValue.Create(t,a)), new ConstOp("b",TirValue.Create(t,b)), op], new Return("r")) });
                    Compare(TirValidator.Validate(p));
                    cases++;
                }
            }
            foreach (var a in new[] { -t.MaxValue, BigInteger.Zero, t.MaxValue })
                Compare(TirValidator.Validate(new TirProgram("entry", t,
                    new Dictionary<string, TirBlock> { ["entry"] = new([], [
                        new ConstOp("a",TirValue.Create(t,a)), new NegOp("r",t,"a")], new Return("r")) })));
        }
        Console.WriteLine($"Compared {cases} binary arithmetic/comparison cases plus 12 negations.");
    }
    /// <summary>Verifies conversions select and boolean values match interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ConversionsSelectAndBooleanValuesMatchInterpreter()
    {
        foreach (int value in new[] { -2, -1, 0, 1, 2 })
        {
            Compare(TirParser.ParseAndValidate($"func @f() -> trit {{ entry: %a: ti<27> = const {value} %r: trit = tconvert.checked %a ret %r }}"));
            Compare(TirParser.ParseAndValidate($"func @f() -> ti<1> {{ entry: %a: ti<27> = const {value} %r: ti<1> = tconvert.checked %a ret %r }}"));
        }
        foreach (int condition in new[] { -1, 0, 1 })
            Compare(TirValidator.Validate(new TirProgram("entry", TirType.Bool, new Dictionary<string, TirBlock>
            {
                ["entry"] = new([], [
                    new ConstOp("c",TirValue.Create(TirType.Trit,condition)),
                    new ConstOp("yes",TirValue.Create(TirType.Bool,1)),
                    new ConstOp("no",TirValue.Create(TirType.Bool,0)),
                    new Select3Op("r",TirType.Bool,"c","yes","no","yes")], new Return("r"))
            })));
    }
    /// <summary>Verifies source loops diamond short circuit and void match interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceLoopsDiamondShortCircuitAndVoidMatchInterpreter()
    {
        string[] sources = [
            "func main() -> ti<12> { var s: ti<12> = 0; for (var i: ti<12> = 1; i <= 10; i++) { s += i; } return s; }",
            "func main() -> bool { return false && (1 / 0 == 0); }",
            "func main() -> bool { return true || (1 / 0 == 0); }",
            "func main() -> void { return; }",
            "func main() -> ti<12> { var n: ti<12> = 0; while n < 7 { n++; if n == 2 { continue; } if n == 5 { break; } } return n; }"
        ];
        foreach (string source in sources) Compare(TriadCompiler.Compile(source).Validated);
        foreach (int condition in new[] { -1, 0, 1 })
            Compare(TriadCompiler.Compile($"func main() -> ti<12> {{ let c: trit = {condition}; var r: ti<12> = 0; if c {{ -=> r = -7; 0=> r = 11; +=> r = 23; }} return r; }}").Validated);
    }
    /// <summary>Verifies spilled loop parameters are simultaneous and survive repeated visits behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SpilledLoopParametersAreSimultaneousAndSurviveRepeatedVisits()
    {
        const int count = 20;
        string defs = string.Join(" ", Enumerable.Range(0,count).Select(i=>$"%v{i}: ti<12> = const {i+1}"));
        string args = string.Join(",", Enumerable.Range(0,count).Select(i=>$"%v{i}"));
        string pars = string.Join(",", Enumerable.Range(0,count).Select(i=>$"%p{i}: ti<12>"));
        string rotated = string.Join(",", Enumerable.Range(0,count).Select(i=>$"%p{(i+1)%count}"));
        var p = TirParser.ParseAndValidate($"func @f() -> ti<12> {{ entry: {defs} %n: ti<12> = const 23 %one: ti<12> = const 1 %zero: ti<12> = const 0 br loop({args},%n) loop({pars},%left: ti<12>): %c: trit = tcmp3 %left,%zero switch3 %c,done,done,body body: %next: ti<12> = tsub.checked %left,%one br loop({rotated},%next) done: br result(%p0,%p0) result(%a: ti<12>,%b: ti<12>): %sum: ti<12> = tadd.checked %a,%b ret %sum }}");
        Compare(p);
        StringAssert.Contains(TernaryVmBackend.Compile(p).Assembly, "STSP");
    }
    /// <summary>Verifies tir budget precedence and machine budget resumption are independent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TirBudgetPrecedenceAndMachineBudgetResumptionAreIndependent()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<2> { entry: %a: ti<2> = const 4 %b: ti<2> = const 1 %r: ti<2> = tadd.checked %a,%b ret %r }");
        foreach (int budget in new[] { 1, 2, 3, 4 }) Compare(p,budget);
        var finite = TirParser.ParseAndValidate("func @f() -> ti<2> { entry: %a: ti<2> = const 2 ret %a }");
        Compare(finite,1); Compare(finite,2);
        var artifact = TernaryVmBackend.Compile(finite,2);
        var machine = new TernaryVmMachine(artifact.Image);
        var first = machine.Run(1);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit,first.StopReason);
        Assert.IsNull(first.Snapshot.Trap);
        var resumed = machine.Run(100);
        Assert.AreEqual(TernaryVmStopReason.Halted,resumed.StopReason);
        Assert.AreEqual(new BigInteger(2),Number(resumed.Result));
        var forever = TirParser.ParseAndValidate("func @f() -> void { entry: br loop loop: br loop }");
        Compare(forever,10);
        _ = TernaryVmBackend.Compile(forever,TernaryVmBackend.MaximumTirBudget);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>TernaryVmBackend.Compile(finite,0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>TernaryVmBackend.Compile(finite,TernaryVmBackend.MaximumTirBudget+1));
    }
    /// <summary>Verifies unsupported ir invalid ir and oversized images fail before execution behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnsupportedIrInvalidIrAndOversizedImagesFailBeforeExecution()
    {
        foreach (string body in new[] {
            "func @f() -> ti<28> { entry: %a: ti<28> = const 0 ret %a }",
            "func @f() -> ti<2> { entry: %a: ti<2> = const 1 %b: buf<ti<28>> = mem.alloc %a ret %a }",
            "func @f() -> trit { entry: %a: ti<2> = const 1 %r: trit = tcmp.band %a,%a,%a ret %r }"
        })
            Assert.ThrowsExactly<NotSupportedException>(()=>TernaryVmBackend.Compile(TirParser.ParseAndValidate(body)));
        Assert.ThrowsExactly<TirValidationException>(()=>TernaryVmBackend.Compile(TirParser.Parse("func @f() -> trit { entry: ret %missing }")));
        string defs = string.Join(" ",Enumerable.Range(0,700).Select(i=>$"%a{i}: ti<2> = const 0"));
        Assert.ThrowsExactly<NotSupportedException>(()=>TernaryVmBackend.Compile(TirParser.ParseAndValidate($"func @f() -> ti<2> {{ entry: {defs} ret %a0 }}")));
    }
    /// <summary>Verifies assembler and compiler share canonical encoding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AssemblerAndCompilerShareCanonicalEncoding()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: %a: ti<27> = const -3812798742493 ret %a }");
        var artifact = TernaryVmBackend.Compile(p);
        var reassembled = new TernaryVmAssembler().Assemble(artifact.Assembly);
        Assert.AreEqual(TernaryVmImageCodec.Serialize(artifact.Image),TernaryVmImageCodec.Serialize(reassembled));
        Assert.AreEqual(artifact.Assembly,TernaryVmBackend.Compile(p).Assembly);
        Compare(p);
    }
}
