using System.Numerics;
using System.Text;
using Triad.TernaryAlu.Runner;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryAlu.Tests;
/// <summary>Contains tir alu runner behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TirAluRunnerTests
{
    /// <summary>Verifies hybrid arithmetic matches interpreter and reports conversions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void HybridArithmeticMatchesInterpreterAndReportsConversions()
    {
        var program = TirParser.ParseAndValidate("""
            func @f() -> trit {
            entry:
                %a: ti<3> = const -4
                %b: ti<3> = const 3
                %sum: ti<3> = tadd.checked %a, %b
                %cmp: trit = tcmp3 %sum, %b
                ret %cmp
            }
            """);

        var runner = new TirAluRunner();
        TirValue actual = runner.Run(program);

        Assert.AreEqual(new TirInterpreter().Run(program), actual);
        Assert.AreEqual(new TirValue(TirType.Trit, -1), actual);
        Assert.AreEqual(2L, runner.Metrics.AluOperations);
        Assert.AreEqual(12L, runner.Metrics.InputTritConversions);
        Assert.AreEqual(4L, runner.Metrics.OutputTritConversions);
        Assert.AreEqual(3L, runner.Metrics.AlgorithmSteps.FullAdderSteps);
    }
    /// <summary>Verifies boundary values round trip through the adapter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BoundaryValuesRoundTripThroughTheAdapter()
    {
        foreach (int width in new[] { 1, 2, 3, 32, 256 })
        {
            TirType type = TirType.Ti(width);
            foreach (BigInteger value in new[] { type.MinValue, type.MaxValue, BigInteger.MinusOne, BigInteger.Zero, BigInteger.One }.Distinct())
            {
                var program = TirParser.ParseAndValidate($$"""
                    func @f() -> {{type}} {
                    entry:
                        %value: {{type}} = const {{value}}
                        %result: {{type}} = tneg.checked %value
                        ret %result
                    }
                    """);

                TirValue expected = new TirInterpreter().Run(program);
                var runner = new TirAluRunner();
                Assert.AreEqual(expected, runner.Run(program), $"width={width}, value={value}");
                Assert.AreEqual(1L, runner.Metrics.AluOperations);
            }
        }
    }
    /// <summary>Verifies checked overflow and division by zero preserve traps and metrics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CheckedOverflowAndDivisionByZeroPreserveTrapsAndMetrics()
    {
        var overflow = TirParser.ParseAndValidate("""
            func @f() -> ti<2> {
            entry:
                %a: ti<2> = const 4
                %b: ti<2> = const 1
                %result: ti<2> = tadd.checked %a, %b
                ret %result
            }
            """);
        var overflowRunner = new TirAluRunner();
        Assert.ThrowsExactly<OverflowException>(() => overflowRunner.Run(overflow));
        Assert.ThrowsExactly<OverflowException>(() => new TirInterpreter().Run(overflow));
        Assert.AreEqual(1L, overflowRunner.Metrics.AluOperations);
        Assert.AreEqual(0L, overflowRunner.Metrics.OutputTritConversions);
        Assert.AreEqual(2L, overflowRunner.Metrics.AlgorithmSteps.FullAdderSteps);

        var divideByZero = TirParser.ParseAndValidate("""
            func @f() -> ti<3> {
            entry:
                %a: ti<3> = const -7
                %b: ti<3> = const 0
                %result: ti<3> = tdiv.checked %a, %b
                ret %result
            }
            """);
        var divisionRunner = new TirAluRunner();
        Assert.ThrowsExactly<DivideByZeroException>(() => divisionRunner.Run(divideByZero));
        Assert.ThrowsExactly<DivideByZeroException>(() => new TirInterpreter().Run(divideByZero));
        Assert.AreEqual(1L, divisionRunner.Metrics.AluOperations);
    }
    /// <summary>Verifies interpreter still handles printing and memory and enforces its budgets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InterpreterStillHandlesPrintingAndMemoryAndEnforcesItsBudgets()
    {
        var program = TirParser.ParseAndValidate("""
            func @f() -> ti<3> {
            entry:
                %count: ti<3> = const 1
                %index: ti<3> = const 0
                %value: ti<3> = const 2
                %buffer: buf<ti<3>> = mem.alloc %count
                mem.store %buffer, %index, %value
                %loaded: ti<3> = mem.load %buffer, %index
                print %loaded
                %result: ti<3> = tadd.checked %loaded, %value
                ret %result
            }
            """);

        using var output = new StringWriter(new StringBuilder());
        var runner = new TirAluRunner();
        TirValue actual = runner.Run(program, output: output);

        Assert.AreEqual(new TirInterpreter().Run(program, output: TextWriter.Null), actual);
        Assert.AreEqual("2" + Environment.NewLine, output.ToString());
        Assert.AreEqual(1L, runner.Metrics.AluOperations);

        Assert.ThrowsExactly<MemoryTrapException>(() =>
            new TirAluRunner().Run(program, maxCells: 0));
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() =>
            new TirAluRunner().Run(program, maxInstructions: 1));
    }
    /// <summary>Verifies float arithmetic uses the digit alu and float comparison uses interpreter fallback behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FloatArithmeticUsesTheDigitAluAndFloatComparisonUsesInterpreterFallback()
    {
        var program = TirParser.ParseAndValidate("""
            func @f() -> bool {
            entry:
                %third: tf<2,2> = fconst 1, 3, evenrank
                %sum: tf<2,2> = fadd %third, %third, evenrank
                %product: tf<2,2> = fmul %sum, %third, towardzero
                %quotient: tf<2,2> = fdiv %product, %third, evenrank
                %zero: tf<2,2> = fconst 0, 1, evenrank
                %nan: tf<2,2> = fdiv %zero, %zero, evenrank
                %unordered: bool = fcmp.uno %nan, %quotient
                ret %unordered
            }
            """);

        var runner = new TirAluRunner();
        TirValue actual = runner.Run(program);

        Assert.AreEqual(new TirInterpreter().Run(program), actual);
        Assert.AreEqual(new TirValue(TirType.Bool, 1), actual);
        Assert.AreEqual(4L, runner.Metrics.FloatAluOperations);
        Assert.AreEqual(16L, runner.Metrics.FloatInputTritConversions);
        Assert.AreEqual(6L, runner.Metrics.FloatOutputTritConversions);
        Assert.IsGreaterThan(0L, runner.Metrics.FloatAlgorithmSteps.FullAdderSteps);
    }
}
