using Triad.Language;
using Triad.Tir;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Tir.Tests;
/// <summary>Contains triad float alias behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadFloatAliasTests
{
    /// <summary>Verifies normal and precision aliases match explicit formats behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NormalAndPrecisionAliasesMatchExplicitFormats()
    {
        foreach (var (alias, type, precision, exponent) in new[] {
            ("float", "tf<18,9>", 18, 9), ("floatp", "tf<21,6>", 21, 6) })
        {
            foreach (string expression in new[] { "2.5", $"{alias}(2.5)", $"{alias}.nan", $"{alias}.infinity" })
            {
                var p = TriadCompiler.Compile($"func main() -> {alias} {{ let a: [{alias}] = [{expression}]; let b: [{type}] = a; return b[0]; }}").Validated;
                var reference = TriadCompiler.Compile($"func main() -> {type} {{ return {expression.Replace(alias, type)}; }}").Validated;
                var actual = new TirInterpreter().Run(p);
                Assert.AreEqual(TirType.Tf(precision, exponent), actual.Type);
                Assert.AreEqual(new TirInterpreter().Run(reference), actual);
            }
        }
    }
}
