using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmScalarTests
{
    private static void Compare(TernaryVmInstruction operation, long a, long b)
    {
        var words = new List<TritNumber>();
        void Emit(TernaryVmInstruction instruction) => words.Add(TernaryVmInstructionCodec.Encode(instruction));
        // Build full-width values from small encodable chunks using only LI and MUL3/ADDI.
        void Load(int register, long value)
        {
            Emit(new(TernaryVmOpcode.LoadImmediate, Destination: register, Immediate: 0));
            var digits = TernaryVmInteger.FromInt64(value);
            for (int i = digits.Width - 1; i >= 0; i--)
            {
                Emit(new(TernaryVmOpcode.MultiplyByThree, Destination: register, SourceA: register));
                Emit(new(TernaryVmOpcode.AddImmediate, Destination: register, SourceA: register, Immediate: digits.GetDigit(i)));
            }
        }
        Load(0, a);
        Load(1, b);
        Emit(operation);
        Emit(new(TernaryVmOpcode.Halt));
        var legacy = new TernaryVmMachine(new TernaryVmImage(words, version: 4));
        var expanded = new ExpandedVmMachine(new TernaryVmImage(words, version: 5));
        for (int i = 0; i < words.Count + 1; i++)
        {
            var expected = legacy.Step();
            expanded.Step();
            var actual = expanded.Snapshot();
            Assert.AreEqual(expected.State, actual.State);
            Assert.AreEqual(expected.Trap, actual.Trap);
            Assert.AreEqual(expected.ProgramCounter, actual.ProgramCounter);
            Assert.AreEqual(expected.MachineSteps, actual.MachineSteps);
            for (int r = 0; r < actual.Registers.Count; r++)
                Assert.AreEqual(TernaryVmInteger.ToInt64(expected.Registers[r]), TernaryVmInteger.ToInt64(actual.Registers[r]));
            Assert.IsNull(actual.UnsupportedOpcode);
            Assert.IsNull(actual.AccessFault);
            Assert.AreEqual(actual.Layout.StackBase, actual.StackPointer);
            Assert.AreEqual(0, actual.StackFrames + actual.HeapFrames);
        }
    }

    [TestMethod]
    public void BinaryOperationsMatchLegacy()
    {
        long max = TernaryVmInteger.MaximumForWidth(27);
        foreach (var opcode in new[] { TernaryVmOpcode.Add, TernaryVmOpcode.Subtract, TernaryVmOpcode.Multiply,
            TernaryVmOpcode.Divide, TernaryVmOpcode.Remainder, TernaryVmOpcode.Compare })
        foreach (var (a, b) in new[] { (0L, 0L), (7L, -3L), (-7L, 3L), (-7L, -3L), (max, 1L), (-max, -1L), (max, max), (max, 0L) })
        foreach (int destination in new[] { 0, 1, 2 })
            Compare(new(opcode, Destination: destination, SourceA: 0, SourceB: 1), a, b);
    }

    [TestMethod]
    public void UnaryAndImmediateOperationsMatchLegacy()
    {
        long max = TernaryVmInteger.MaximumForWidth(27);
        foreach (long value in new[] { 0L, 1L, -1L, max, -max })
        {
            foreach (var opcode in new[] { TernaryVmOpcode.Move, TernaryVmOpcode.Negate, TernaryVmOpcode.MultiplyByThree })
                Compare(new(opcode, Destination: 0, SourceA: 0), value, 0);
            Compare(new(TernaryVmOpcode.AddImmediate, Destination: 0, SourceA: 0, Immediate: 1), value, 0);
            foreach (int width in new[] { 0, 1, 2, 27, 28 })
                Compare(new(TernaryVmOpcode.CheckWidth, Destination: 0, Immediate: width), value, 0);
        }
    }

    [TestMethod]
    public void ExplicitTrapsMatchLegacy()
    {
        foreach (int selector in new[] { 0, 1, 2, 10, 11, 12, 13, 14 })
            Compare(new(TernaryVmOpcode.Trap, Immediate: selector), 0, 0);
    }
}
