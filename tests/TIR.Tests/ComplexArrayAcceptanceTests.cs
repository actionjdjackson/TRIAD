using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;
using Triad.Verification;

namespace Tir.Tests;

[TestClass]
public sealed class ComplexArrayAcceptanceTests
{
    private static string Run(ValidatedProgram program, int steps = 100_000,
        long cells = 1_000_000, long allocations = 10_000)
    {
        try { return new TirInterpreter().Run(program, steps, cells, allocations).ToString(); }
        catch (MemoryTrapException e) { return "trap:" + e.Code; }
        catch (ExecutionLimitExceededException) { return "trap:budget"; }
    }

    [TestMethod]
    public void GeneratedSourceOracleMatchesBothInterpreterRepresentations()
    {
        var fixtures = ComplexArrayAcceptanceCases.All();
        Assert.HasCount(40, fixtures);
        foreach (var fixture in fixtures)
        {
            var compiled = fixture.Compile();
            Assert.AreEqual(fixture.ExpectedText, Run(compiled.Validated), fixture.Name);
            Assert.AreEqual(fixture.ExpectedText, Run(TirParser.ParseAndValidate(compiled.TirText)), fixture.Name);
        }
    }

    [TestMethod]
    public void HostSnapshotObeysCellAllocationAndExactInstructionLimits()
    {
        foreach (var c in ComplexArrayAcceptanceCases.HostLimits())
            Assert.AreEqual(c.Expected, Run(c.Program, c.Steps, c.Cells, c.Allocations));
    }
}
