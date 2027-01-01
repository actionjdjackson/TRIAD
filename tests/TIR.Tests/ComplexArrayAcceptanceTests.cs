using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;
using Triad.Verification;

namespace Tir.Tests;
/// <summary>Contains complex array acceptance behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ComplexArrayAcceptanceTests
{
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="steps">The steps the scenario value supplied by this test or contract helper.</param>
    /// <param name="cells">The cells the scenario value supplied by this test or contract helper.</param>
    /// <param name="allocations">The allocations the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Run(ValidatedProgram program, int steps = 100_000,
        long cells = 1_000_000, long allocations = 10_000)
    {
        try { return new TirInterpreter().Run(program, steps, cells, allocations).ToString(); }
        catch (MemoryTrapException e) { return "trap:" + e.Code; }
        catch (ExecutionLimitExceededException) { return "trap:budget"; }
    }
    /// <summary>Verifies generated source oracle matches both interpreter representations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies host snapshot obeys cell allocation and exact instruction limits behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void HostSnapshotObeysCellAllocationAndExactInstructionLimits()
    {
        foreach (var c in ComplexArrayAcceptanceCases.HostLimits())
            Assert.AreEqual(c.Expected, Run(c.Program, c.Steps, c.Cells, c.Allocations));
    }
}
