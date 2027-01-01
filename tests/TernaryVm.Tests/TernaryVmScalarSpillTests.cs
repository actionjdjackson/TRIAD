using Triad.TernaryVm;
using Triad.Tir;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm scalar spill behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmScalarSpillTests
{
    private static readonly TirType I = TirType.Ti(12);
    /// <summary>Verifies int behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ConstOp Int(string name, int value) => new(name, TirValue.Create(I, value));
    /// <summary>Verifies program behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="blocks">The blocks the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Program(params (string Label, TirBlock Block)[] blocks) =>
        TirValidator.Validate(new TirProgram("entry", I, blocks.ToDictionary(b => b.Label, b => b.Block)));
    /// <summary>Verifies compare behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static (TernaryVmArtifact Baseline, TernaryVmArtifact Compact) Compare(ValidatedProgram program)
    {
        using var expected = new StringWriter();
        var value = new TirInterpreter().Run(program, output: expected);
        var baseline = TernaryVmBackend.Compile(program, optimizeEdges: true);
        var compact = TernaryVmBackend.Compile(program, reuseScalarSlots: true);
        var repeated = TernaryVmBackend.Compile(program, reuseScalarSlots: true);
        Assert.AreEqual(compact.Assembly, repeated.Assembly);
        long? steps = null;
        foreach (var artifact in new[] { baseline, compact })
        {
            using var actual = new StringWriter();
            var vm = new TernaryVmMachine(artifact.Image, output: actual);
            var result = vm.Run(100_000);
            Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
            Assert.AreEqual(expected.ToString(), actual.ToString());
            long number = 0;
            var word = result.Snapshot.Registers[0];
            for (int i = word.Width - 1; i >= 0; i--) number = checked(number * 3 + word.GetDigit(i));
            Assert.AreEqual((long)value.Number, number);
            Assert.AreEqual(4096, result.Snapshot.StackPointer);
            if (steps is { } previous) Assert.AreEqual(previous, result.Snapshot.MachineSteps);
            steps = result.Snapshot.MachineSteps;
        }
        Assert.IsLessThanOrEqualTo(baseline.StackWords, compact.StackWords);
        return (baseline, compact);
    }
    /// <summary>Verifies sequential scalar definitions share three words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SequentialScalarDefinitionsShareThreeWords()
    {
        var ops = new List<TirInstruction> { Int("one", 1), Int("v0", 0) };
        for (int i = 1; i <= 40; i++) ops.Add(new AddOp($"v{i}", I, $"v{i-1}", "one"));
        var (baseline, compact) = Compare(Program(("entry", new([], ops, new Return("v40")))));
        Assert.AreEqual(42, baseline.StackWords);
        // Conservative destination/operand interference keeps three homes.
        Assert.AreEqual(3, compact.StackWords);
    }
    /// <summary>Verifies dead writes and unused parameters preserve live through behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="sign">The sign the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(-1)]
    [DataRow(0)]
    [DataRow(1)]
    public void DeadWritesAndUnusedParametersPreserveLiveThrough(int sign)
    {
        var program = Program(
            ("entry", new([], [Int("keep", 70), Int("a", 3), Int("b", 9),
                new ConstOp("sign", TirValue.Create(TirType.Trit, sign))],
                new Switch3("sign", new("join", "a", "b"), new("join", "b", "a"), new("join", "a", "a")))),
            ("join", new([new("x", I), new("unused", I)], [Int("dead", 99),
                new AddOp("sum", I, "keep", "x"), new PrintOp("sum")], new Return("sum"))));
        _ = Compare(program);
    }
    /// <summary>Verifies scalar loop parallel copies preserve swaps and duplicate arguments behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ScalarLoopParallelCopiesPreserveSwapsAndDuplicateArguments()
    {
        var program = Program(
            ("entry", new([], [Int("a", 3), Int("b", 9), Int("zero", 0), Int("one", 1), Int("limit", 7)],
                new Branch(new("loop", "a", "b", "zero", "a")))),
            ("loop", new([new("x", I), new("y", I), new("n", I), new("unused", I)],
                [new PrintOp("x"), new PrintOp("y"), new AddOp("next", I, "n", "one"), new Cmp3Op("sign", "next", "limit")],
                new Switch3("sign", new("loop", "y", "x", "next", "y"), new("exit"), new("exit")))),
            ("exit", new([], [new AddOp("sum", I, "x", "y")], new Return("sum"))));
        _ = Compare(program);
    }
}
