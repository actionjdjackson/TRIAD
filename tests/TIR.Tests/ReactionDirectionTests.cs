using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains reaction direction behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ReactionDirectionTests
{
    /// <summary>Verifies inclusive boundary and widened difference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="forward">The forward the scenario value supplied by this test or contract helper.</param>
    /// <param name="reverse">The reverse the scenario value supplied by this test or contract helper.</param>
    /// <param name="tolerance">The tolerance the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow(97, 100, 2, -1)]
    [DataRow(98, 100, 2, 0)]
    [DataRow(99, 100, 2, 0)]
    [DataRow(100, 100, 2, 0)]
    [DataRow(101, 100, 2, 0)]
    [DataRow(102, 100, 2, 0)]
    [DataRow(103, 100, 2, 1)]
    [DataRow(99, 100, 0, -1)]
    [DataRow(100, 100, 0, 0)]
    [DataRow(101, 100, 0, 1)]
    [DataRow(265720, -265720, 2, 1)]
    [DataRow(-265720, 265720, 2, -1)]
    public void InclusiveBoundaryAndWidenedDifference(int forward, int reverse, int tolerance, int expected)
    {
        Assert.AreEqual(new TirValue(TirType.Trit, expected), Run(forward, reverse, tolerance));
    }
    /// <summary>Verifies small domain matches absolute difference rule behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SmallDomainMatchesAbsoluteDifferenceRule()
    {
        for (int f = -5; f <= 5; f++)
        for (int r = -5; r <= 5; r++)
        for (int tolerance = 0; tolerance <= 5; tolerance++)
        {
            var net = new BigInteger(f) - r;
            int expected = BigInteger.Abs(net) <= tolerance ? 0 : net.Sign;
            Assert.AreEqual(new TirValue(TirType.Trit, expected), Run(f, r, tolerance), $"f={f}, r={r}, tolerance={tolerance}");
        }
    }
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="forward">The forward the scenario value supplied by this test or contract helper.</param>
    /// <param name="reverse">The reverse the scenario value supplied by this test or contract helper.</param>
    /// <param name="tolerance">The tolerance the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TirValue Run(int forward, int reverse, int tolerance)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "examples", "reaction-direction.tir"))
            .Replace("%forward: ti<12> = const 103", $"%forward: ti<12> = const {forward}")
            .Replace("%reverse: ti<12> = const 100", $"%reverse: ti<12> = const {reverse}")
            .Replace("%tolerance: ti<12> = const 2", $"%tolerance: ti<12> = const {tolerance}");
        return new TirInterpreter().Run(TirParser.ParseAndValidate(text));
    }
}
