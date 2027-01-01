using System.Globalization;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm print behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmPrintTests
{
    /// <summary>Verifies number behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static long Number(Triad.TernaryAlu.TritNumber word)
    {
        long result = 0;
        for (int i = word.Width - 1; i >= 0; i--) result = checked(result * 3 + word.GetDigit(i));
        return result;
    }
    /// <summary>Verifies signed values match interpreter and preserve return behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SignedValuesMatchInterpreterAndPreserveReturn()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> ti<27> { entry:
                %a: ti<27> = const -3812798742493
                %b: ti<27> = const 3812798742493
                %z: trit = const 0
                %t: trit = const -1
                print %a print %z print %b print %t print %a
                ret %b
            }
            """);
        using var expected = new StringWriter(CultureInfo.InvariantCulture);
        var reference = new TirInterpreter().Run(p, output: expected);
        using var actual = new StringWriter(CultureInfo.InvariantCulture);
        var artifact = TernaryVmBackend.Compile(p);
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        var run = new TernaryVmMachine(image, output: actual).Run(10000);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual(expected.ToString(), actual.ToString());
        Assert.AreEqual(1, image.Version);
        Assert.AreEqual(4, artifact.StackWords);
        Assert.AreEqual(4096, run.Snapshot.StackPointer);
        Assert.AreEqual(new System.Numerics.BigInteger(3812798742493), reference.Number);
        Assert.AreEqual(3812798742493L, Number(run.Result));
    }
    /// <summary>Verifies source numeric print keeps typed operands behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceNumericPrintKeepsTypedOperands()
    {
        var p = TriadCompiler.Compile("""
            func main() -> ti<12> {
                let a: ti<12> = -7;
                let t: trit = 1;
                print(a); print(t); print(a + 7);
                return a;
            }
            """);
        Assert.IsFalse(p.TirText.Contains("text.format", StringComparison.Ordinal));
        using var expected = new StringWriter(CultureInfo.InvariantCulture);
        using var actual = new StringWriter(CultureInfo.InvariantCulture);
        var reference = new TirInterpreter().Run(p.Validated, output: expected);
        var run = new TernaryVmMachine(TernaryVmBackend.Compile(p.Validated).Image, output: actual).Run(10000);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual("-7" + actual.NewLine + "1" + actual.NewLine + "0" + actual.NewLine, actual.ToString());
        Assert.AreEqual(expected.ToString(), actual.ToString());
        Assert.AreEqual(-7L, Number(run.Result));
        Assert.AreEqual(new System.Numerics.BigInteger(-7), reference.Number);
    }
    /// <summary>Verifies prime program prints expected sequence behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PrimeProgramPrintsExpectedSequence()
    {
        var p = TriadCompiler.Compile("""
            func main() -> ti<12> {
                var n: ti<12> = 2;
                var count: ti<12> = 0;
                while n <= 127 {
                    var divisor: ti<12> = 2;
                    var isPrime: bool = true;
                    while divisor * divisor <= n {
                        if n % divisor == 0 { isPrime = false; }
                        divisor = divisor + 1;
                    }
                    if isPrime { print(n); count = count + 1; }
                    n = n + 1;
                }
                return count;
            }
            """).Validated;
        using var actual = new StringWriter(CultureInfo.InvariantCulture);
        using var expected = new StringWriter(CultureInfo.InvariantCulture);
        var reference = new TirInterpreter().Run(p, output: expected);
        var artifact = TernaryVmBackend.Compile(p);
        var run = new TernaryVmMachine(artifact.Image, output: actual).Run(1_000_000);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual(expected.ToString(), actual.ToString());
        CollectionAssert.AreEqual(new[] {2,3,5,7,11,13,17,19,23,29,31,37,41,43,47,53,59,61,67,71,73,79,83,89,97,101,103,107,109,113,127},
            actual.ToString().Split(new[] {'\r','\n'}, StringSplitOptions.RemoveEmptyEntries).Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray());
        Assert.AreEqual(new System.Numerics.BigInteger(31), reference.Number);
        Assert.AreEqual(31L, Number(run.Result));
    }
    /// <summary>Verifies output budget and resumption preserve exactly once effects behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OutputBudgetAndResumptionPreserveExactlyOnceEffects()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<12> { entry: %a: ti<12> = const 7 print %a ret %a }");
        for (int budget = 1; budget <= 3; budget++)
        {
            using var actual = new StringWriter(CultureInfo.InvariantCulture);
            var machine = new TernaryVmMachine(TernaryVmBackend.Compile(p, budget).Image, output: actual);
            TernaryVmRunResult run;
            do { run = machine.Run(1); } while (run.StopReason == TernaryVmStopReason.VmInstructionLimit);
            Assert.AreEqual(budget == 3 ? TernaryVmStopReason.Halted : TernaryVmStopReason.Trapped, run.StopReason);
            if (budget < 3) Assert.AreEqual(TernaryVmTrap.TirInstructionLimit, run.Snapshot.Trap);
            Assert.AreEqual(budget == 1 ? "" : "7" + actual.NewLine, actual.ToString());
        }
    }
    /// <summary>Verifies unsupported print types fail compilation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnsupportedPrintTypesFailCompilation()
    {
        foreach (string source in new[] {
            "func main() -> void { let x: tf<20,7> = 1.0; print(x); return; }" })
            Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(TriadCompiler.Compile(source).Validated));
        var format = TirParser.ParseAndValidate("func @f() -> void { entry: %n: ti<12> = const 1 %b: buf<ti<12>> = mem.alloc %n %s: string = text.format %b print %s ret }");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(format));
        var buffer = TirParser.ParseAndValidate("func @f() -> void { entry: %n: ti<12> = const 1 %b: buf<string> = mem.alloc %n print %b ret }");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(buffer));
    }
}
