using System.Numerics;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm buffer behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmBufferTests
{
    /// <summary>Verifies p behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram P(string body, string type = "ti<12>") =>
        TirParser.ParseAndValidate($"func @f() -> {type} {{ {body} }}");
    /// <summary>Verifies number behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static BigInteger Number(Triad.TernaryAlu.TritNumber n)
    {
        BigInteger v = 0;
        for (int i = n.Width - 1; i >= 0; i--) v = v * 3 + n.GetDigit(i);
        return v;
    }
    /// <summary>Verifies compare behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="steps">The steps the scenario value supplied by this test or contract helper.</param>
        private static void Compare(ValidatedProgram p, long steps = 1000)
    {
        TirValue? expected = null;
        TernaryVmTrap? trap = null;
        try { expected = new TirInterpreter().Run(p, steps); }
        catch (MemoryTrapException e) { trap = Enum.Parse<TernaryVmTrap>(e.Code); }
        catch (OverflowException) { trap = TernaryVmTrap.ArithmeticOverflow; }
        catch (ExecutionLimitExceededException) { trap = TernaryVmTrap.TirInstructionLimit; }
        var artifact = TernaryVmBackend.Compile(p, steps);
        var machine = new TernaryVmMachine(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)));
        var actual = machine.Run(500_000);
        Assert.AreEqual(trap, actual.Snapshot.Trap);
        Assert.AreEqual(trap is null ? TernaryVmStopReason.Halted : TernaryVmStopReason.Trapped, actual.StopReason);
        if (trap is null)
        {
            var value = expected!.Value;
            BigInteger packed = value.Type.IsFloat
                ? value.Float!.Exponent * BigInteger.Pow(3, 21) + value.Float.Significand : value.Number;
            Assert.AreEqual(packed, Number(actual.Result));
            Assert.AreEqual(4096, actual.Snapshot.StackPointer);
        }
        CollectionAssert.AreEqual(artifact.Image.Words.ToArray(), machine.Snapshot(true).Memory.Take(artifact.Image.Words.Count).ToArray());
    }
    /// <summary>Verifies scalar and float cells initialize and round trip exactly behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ScalarAndFloatCellsInitializeAndRoundTripExactly()
    {
        foreach (string type in new[] { "bool", "trit", "ti<1>", "ti<12>", "ti<27>", "tf<21,6>" })
        foreach (int index in new[] { 0, 2 })
        {
            string setup = $"entry: %n: ti<12> = const 3 %i: ti<12> = const {index} %b: buf<{type}> = mem.alloc %n ";
            Compare(P(setup + $"%r: {type} = mem.load %b, %i ret %r", type));
            string[] constants = type == "tf<21,6>" ? ["fconst 1, 3, evenrank", "fconst nan", "fconst pinf", "fconst ninf"]
                : type == "bool" ? ["const 1"] : ["const -1", "const 1"];
            foreach (string constant in constants)
                Compare(P(setup + $"%v: {type} = {constant} mem.store %b, %i, %v %r: {type} = mem.load %b, %i ret %r", type));
        }
    }
    /// <summary>Verifies full width indices sizes and length conversions are checked behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FullWidthIndicesSizesAndLengthConversionsAreChecked()
    {
        foreach (string type in new[] { "ti<12>", "tf<21,6>" })
        foreach (long index in new long[] { -3812798742493, -1, 0, 2, 3812798742493 })
        foreach (int count in new[] { 0, 2 })
        {
            string setup = $"entry: %n: ti<12> = const {count} %i: ti<27> = const {index} %b: buf<{type}> = mem.alloc %n ";
            Compare(P(setup + $"%r: {type} = mem.load %b, %i ret %r", type));
            string value = type == "ti<12>" ? "const 7" : "fconst nan";
            Compare(P(setup + $"%v: {type} = {value} mem.store %b, %i, %v ret %v", type));
        }
        foreach (long count in new long[] { -3812798742493, -1, 0, 2, 3812798742493 })
            Compare(P($"entry: %n: ti<27> = const {count} %b: buf<ti<12>> = mem.alloc %n %r: ti<12> = mem.len %b ret %r"));
        Compare(P("entry: %n: ti<12> = const 3 %b: buf<ti<12>> = mem.alloc %n %r: ti<1> = mem.len %b ret %r", "ti<1>"));
    }
    /// <summary>Verifies aliases and cyclic block arguments preserve buffer identity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AliasesAndCyclicBlockArgumentsPreserveBufferIdentity()
    {
        foreach (string type in new[] { "ti<12>", "tf<21,6>" })
        {
            string value = type == "ti<12>" ? "const 42" : "fconst 1, 3, evenrank";
            Compare(P($"""
                entry: %n: ti<12> = const 1 %zero: ti<12> = const 0
                %v: {type} = {value} %a: buf<{type}> = mem.alloc %n %b: buf<{type}> = mem.alloc %n
                %c: trit = const 0 %alias: buf<{type}> = tselect3 %c, %b, %a, %b
                mem.store %alias, %zero, %v
                br loop(%alias, %b, %zero)
                loop(%x: buf<{type}>, %y: buf<{type}>, %i: ti<12>):
                %next: ti<12> = tadd.checked %i, %n %cmp: trit = tcmp3 %i, %n
                switch3 %cmp, again, done, done
                again: br loop(%y, %x, %next)
                done: %r: {type} = mem.load %y, %zero ret %r
                """, type));
            Compare(P($"entry: %n: ti<12> = const 1 %i: ti<12> = const 0 %a: buf<{type}> = mem.alloc %n %b: buf<{type}> = mem.alloc %n %v: {type} = {value} mem.store %a, %i, %v %r: {type} = mem.load %b, %i ret %r", type));
        }
    }
    /// <summary>Verifies exact heap fit and failed allocation leave code and existing data intact behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactHeapFitAndFailedAllocationLeaveCodeAndExistingDataIntact()
    {
        // Executes a local helper step used by the surrounding test scenario.
                ValidatedProgram Program(int count, bool more) => P($"entry: %n: ti<12> = const {count} %z: ti<12> = const 0 %b: buf<ti<12>> = mem.alloc %n " +
            (more ? "%empty: buf<ti<12>> = mem.alloc %z " : "") + "%r: ti<12> = mem.len %b ret %r");
        foreach (bool more in new[] { false, true })
        {
            var sizing = TernaryVmBackend.Compile(Program(0, more));
            int count = 4096 - sizing.StackWords - sizing.Image.Words.Count - 2;
            var artifact = TernaryVmBackend.Compile(Program(count, more));
            Assert.HasCount(sizing.Image.Words.Count, artifact.Image.Words);
            var machine = new TernaryVmMachine(artifact.Image);
            var run = machine.Run(100_000);
            Assert.AreEqual(more ? TernaryVmStopReason.Trapped : TernaryVmStopReason.Halted, run.StopReason);
            if (more) Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, run.Snapshot.Trap);
            else Assert.AreEqual(new BigInteger(count), Number(run.Result));
            var memory = machine.Snapshot(true).Memory;
            CollectionAssert.AreEqual(artifact.Image.Words.ToArray(), memory.Take(artifact.Image.Words.Count).ToArray());
            Assert.AreEqual(new BigInteger(count), Number(memory[artifact.Image.Words.Count]));
            Assert.AreEqual(new BigInteger(112), Number(memory[artifact.Image.Words.Count + 1]));
            Assert.IsTrue(memory.Skip(artifact.Image.Words.Count + 2).Take(count).All(w => Number(w).IsZero));
        }
    }
    /// <summary>Verifies repeated empty and nonempty allocations exhaust the heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatedEmptyAndNonemptyAllocationsExhaustTheHeap()
    {
        foreach (int count in new[] { 0, 2 })
        {
            var p = P($"entry: %n: ti<12> = const {count} br loop loop: %b: buf<ti<12>> = mem.alloc %n br loop");
            var artifact = TernaryVmBackend.Compile(p, 100_000);
            int allocations = (4096 - artifact.StackWords - artifact.Image.Words.Count) / (count + 2);
            var expected = Assert.ThrowsExactly<MemoryTrapException>(() => new TirInterpreter().Run(p, 100_000, maxAllocations: allocations));
            Assert.AreEqual("MemoryLimitExceeded", expected.Code);
            var result = new TernaryVmMachine(artifact.Image).Run(500_000);
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, result.Snapshot.Trap);
        }
    }
    /// <summary>Verifies tir budget precedes memory traps and initialization can resume behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TirBudgetPrecedesMemoryTrapsAndInitializationCanResume()
    {
        var invalid = P("entry: %n: ti<12> = const -1 %b: buf<ti<12>> = mem.alloc %n ret %n");
        Compare(invalid, 1); Compare(invalid, 2);
        var p = P("entry: %n: ti<12> = const 100 %i: ti<12> = const 99 %b: buf<tf<21,6>> = mem.alloc %n %r: tf<21,6> = mem.load %b, %i ret %r", "tf<21,6>");
        var artifact = TernaryVmBackend.Compile(p);
        var machine = new TernaryVmMachine(artifact.Image);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, machine.Run(100).StopReason);
        var resumed = machine.Run(10000);
        Assert.AreEqual(TernaryVmStopReason.Halted, resumed.StopReason);
        Assert.IsTrue(TernaryVmFloatCodec.Decode(resumed.Result).IsZero);
        Compare(p);
    }
    /// <summary>Verifies failed store preserves cells and descriptor tags are checked behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedStorePreservesCellsAndDescriptorTagsAreChecked()
    {
        var p = P("""
            entry: %n: ti<12> = const 1 %z: ti<12> = const 0
            %v: ti<12> = const 7 %bad: ti<12> = const 9
            %b: buf<ti<12>> = mem.alloc %n
            mem.store %b, %z, %v mem.store %b, %n, %bad ret %v
            """);
        var artifact = TernaryVmBackend.Compile(p);
        var machine = new TernaryVmMachine(artifact.Image);
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, machine.Run(10000).Snapshot.Trap);
        Assert.AreEqual(new BigInteger(7), Number(machine.Snapshot(true).Memory[artifact.Image.Words.Count + 2]));
        // Fault injection changes only the descriptor initialization tag, not code size.
        string corrupt = artifact.Assembly.Replace("LI r2, 112", "LI r2, 113", StringComparison.Ordinal);
        var mismatch = new TernaryVmMachine(new TernaryVmAssembler().Assemble(corrupt)).Run(10000);
        Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, mismatch.Snapshot.Trap);
    }
    /// <summary>Verifies unsupported element types and slice operations are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnsupportedElementTypesAndSliceOperationsAreRejected()
    {
        foreach (string type in new[] { "ti<28>", "tf<20,7>", "tf<18,6>", "string" })
            Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(P($"entry: %n: ti<12> = const 1 %b: buf<{type}> = mem.alloc %n ret %n")));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(P("entry: %n: ti<28> = const 1 %b: buf<ti<12>> = mem.alloc %n %r: ti<12> = mem.len %b ret %r")));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(P("entry: %n: ti<12> = const 1 %b: buf<ti<12>> = mem.alloc %n %c: buf<ti<12>> = mem.slice %b, %n, %n ret %n")));
    }
}
