using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad reaction direction behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadReactionDirectionTests
{
    /// <summary>Gets or sets the source value used by the surrounding test scenario.</summary>
        private static string Source => File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
        "examples", "triad", "reaction-direction.triad"));
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="forward">The forward the scenario value supplied by this test or contract helper.</param>
    /// <param name="reverse">The reverse the scenario value supplied by this test or contract helper.</param>
    /// <param name="tolerance">The tolerance the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static Compilation Compile(int forward, int reverse, int tolerance) =>
        TriadCompiler.Compile(Source
            .Replace("forward: ti<12> = 103;", $"forward: ti<12> = {forward};")
            .Replace("reverse: ti<12> = 100;", $"reverse: ti<12> = {reverse};")
            .Replace("tolerance: ti<12> = 2;", $"tolerance: ti<12> = {tolerance};"), "reaction-direction.triad");
    /// <summary>Verifies example runs and generated tir round trips behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExampleRunsAndGeneratedTirRoundTrips()
    {
        var c = TriadCompiler.Compile(Source);
        Assert.AreEqual(1, c.TirText.Split("tcmp.band").Length - 1);
        Assert.AreEqual(new TirValue(TirType.Trit, 1), new TirInterpreter().Run(c.Validated));
        Assert.AreEqual(new TirValue(TirType.Trit, 1),
            new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText)));
    }
    /// <summary>Verifies nonnegative rates match exact inclusive band behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NonnegativeRatesMatchExactInclusiveBand()
    {
        for (int forward = 0; forward <= 10; forward++)
        for (int reverse = 0; reverse <= 10; reverse++)
        for (int tolerance = 0; tolerance <= 5; tolerance++)
        {
            BigInteger net = new BigInteger(forward) - reverse;
            int expected = BigInteger.Abs(net) <= tolerance ? 0 : net.Sign;
            Assert.AreEqual(new TirValue(TirType.Trit, expected),
                new TirInterpreter().Run(Compile(forward, reverse, tolerance).Validated),
                $"forward={forward}, reverse={reverse}, tolerance={tolerance}");
        }
    }
    /// <summary>Verifies full width rates and boundaries behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="forward">The forward the scenario value supplied by this test or contract helper.</param>
    /// <param name="reverse">The reverse the scenario value supplied by this test or contract helper.</param>
    /// <param name="tolerance">The tolerance the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(265720, 0, 0, 1)]
    [DataRow(0, 265720, 0, -1)]
    [DataRow(265720, 0, 265720, 0)]
    [DataRow(0, 265720, 265720, 0)]
    [DataRow(265720, 265720, 0, 0)]
    [DataRow(103, 100, 2, 1)]
    [DataRow(102, 100, 2, 0)]
    [DataRow(98, 100, 2, 0)]
    [DataRow(97, 100, 2, -1)]
    public void FullWidthRatesAndBoundaries(int forward, int reverse, int tolerance, int expected)
    {
        Assert.AreEqual(new TirValue(TirType.Trit, expected),
            new TirInterpreter().Run(Compile(forward, reverse, tolerance).Validated));
    }
    /// <summary>Verifies run expression behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expression">The expression the scenario value supplied by this test or contract helper.</param>
    /// <param name="declarations">The declarations the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue RunExpression(string expression, string declarations = "") =>
        new TirInterpreter().Run(TriadCompiler.Compile(declarations +
            "func main() -> trit { return " + expression + "; }").Validated);
    /// <summary>Verifies signed extremes and negative tolerance preserve tir semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SignedExtremesAndNegativeTolerancePreserveTirSemantics()
    {
        Assert.AreEqual(new TirValue(TirType.Trit, 1),
            new TirInterpreter().Run(Compile(265720, -265720, 265720).Validated));
        Assert.AreEqual(new TirValue(TirType.Trit, -1),
            new TirInterpreter().Run(Compile(-265720, 265720, 265720).Validated));
        Assert.ThrowsExactly<InvalidToleranceException>(() => RunExpression("BandedComparison(1, 0, -1)"));
        Assert.AreEqual(new TirValue(TirType.Trit, 0),
            RunExpression("0 : BandedComparison(1, 0, -1) : 0 : 1"));
        var max = (BigInteger.Pow(3, 256) - 1) / 2;
        Assert.AreEqual(new TirValue(TirType.Trit, 1), RunExpression(
            "BandedComparison(high(), -" + max + ", " + max + ")",
            "func high() -> ti<256> { return " + max + "; }"));
    }
    /// <summary>Verifies operands evaluate left to right and infer width from any argument behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OperandsEvaluateLeftToRightAndInferWidthFromAnyArgument()
    {
        const string functions = "func over() -> ti<2> { return 4 + 1; } func zero() -> ti<2> { return 1 / 0; }";
        Assert.ThrowsExactly<OverflowException>(() => RunExpression("BandedComparison(over(), zero(), 0)", functions));
        Assert.ThrowsExactly<DivideByZeroException>(() => RunExpression("BandedComparison(zero(), over(), 0)", functions));
        Assert.AreEqual(new TirValue(TirType.Trit, 1), RunExpression("BandedComparison(4, small(), 1)",
            "func small() -> ti<2> { return 1; }"));
    }
    /// <summary>Verifies invalid intrinsic calls fail statically behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expression">The expression the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("BandedComparison()")]
    [DataRow("BandedComparison(1, 2)")]
    [DataRow("BandedComparison(1, 2, 3, 4)")]
    [DataRow("BandedComparison(true, false, true)")]
    [DataRow("BandedComparison(1 <=> 2, 0, 0)")]
    [DataRow("BandedComparison(small(), wide(), 0)")]
    [DataRow("BandedComparison(5, small(), 0)")]
    [DataRow("BandedComparison(missing, 0, 0)")]
    public void InvalidIntrinsicCallsFailStatically(string expression)
    {
        Assert.ThrowsExactly<TriadException>(() => RunExpression(expression,
            "func small() -> ti<2> { return 0; } func wide() -> ti<3> { return 0; }"));
    }
    /// <summary>Verifies intrinsic name is reserved and result is trit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IntrinsicNameIsReservedAndResultIsTrit()
    {
        Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile(
            "func BandedComparison() -> trit { return 0; } func main() -> trit { return 0; }"));
        Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile(
            "func main() -> bool { return BandedComparison(1, 2, 0); }"));
    }

}
