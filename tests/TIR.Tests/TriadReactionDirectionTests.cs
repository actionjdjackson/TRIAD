using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class TriadReactionDirectionTests
{
    private static string Source => File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
        "examples", "triad", "reaction-direction.triad"));

    private static Compilation Compile(int forward, int reverse, int tolerance) =>
        TriadCompiler.Compile(Source
            .Replace("forward: ti<12> = 103;", $"forward: ti<12> = {forward};")
            .Replace("reverse: ti<12> = 100;", $"reverse: ti<12> = {reverse};")
            .Replace("tolerance: ti<12> = 2;", $"tolerance: ti<12> = {tolerance};"), "reaction-direction.triad");

    [TestMethod]
    public void ExampleRunsAndGeneratedTirRoundTrips()
    {
        var c = TriadCompiler.Compile(Source);
        Assert.AreEqual(1, c.TirText.Split("tcmp.band").Length - 1);
        Assert.AreEqual(new TirValue(TirType.Trit, 1), new TirInterpreter().Run(c.Validated));
        Assert.AreEqual(new TirValue(TirType.Trit, 1),
            new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText)));
    }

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
    private static TirValue RunExpression(string expression, string declarations = "") =>
        new TirInterpreter().Run(TriadCompiler.Compile(declarations +
            "func main() -> trit { return " + expression + "; }").Validated);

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

    [TestMethod]
    public void OperandsEvaluateLeftToRightAndInferWidthFromAnyArgument()
    {
        const string functions = "func over() -> ti<2> { return 4 + 1; } func zero() -> ti<2> { return 1 / 0; }";
        Assert.ThrowsExactly<OverflowException>(() => RunExpression("BandedComparison(over(), zero(), 0)", functions));
        Assert.ThrowsExactly<DivideByZeroException>(() => RunExpression("BandedComparison(zero(), over(), 0)", functions));
        Assert.AreEqual(new TirValue(TirType.Trit, 1), RunExpression("BandedComparison(4, small(), 1)",
            "func small() -> ti<2> { return 1; }"));
    }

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

    [TestMethod]
    public void IntrinsicNameIsReservedAndResultIsTrit()
    {
        Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile(
            "func BandedComparison() -> trit { return 0; } func main() -> trit { return 0; }"));
        Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile(
            "func main() -> bool { return BandedComparison(1, 2, 0); }"));
    }

}
