using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;

[TestClass]
public sealed class TernaryVmFieldInstructionTests
{
    private static TernaryVmInstruction Field(TernaryVmFieldFunction function, int rd, int rs, int start, int width) =>
        new(TernaryVmOpcode.Field, rd, rs, FieldFunction: function, FieldStart: start, FieldWidth: width);

    [TestMethod]
    public void EveryLegalRangeAndRegisterPairRoundTrips()
    {
        foreach (var function in Enum.GetValues<TernaryVmFieldFunction>())
        for (int start = 0; start < 27; start++)
        for (int width = 1; width <= 27 - start; width++)
        for (int rd = 0; rd < 9; rd++)
        for (int rs = 0; rs < 9; rs++)
        {
            var instruction = Field(function, rd, rs, start, width);
            var word = TernaryVmInstructionCodec.Encode(instruction);
            Assert.AreEqual(instruction, TernaryVmInstructionCodec.Decode(word, 3));
        }
    }

    [TestMethod]
    public void CanonicalEncodingAndAssemblyRendering()
    {
        var assembler = new TernaryVmAssembler();
        foreach (var function in Enum.GetValues<TernaryVmFieldFunction>())
        {
            var instruction = Field(function, 4, 4, 13, 14);
            var word = TernaryVmInstructionCodec.Encode(instruction);
            Assert.AreEqual("000" + (function == TernaryVmFieldFunction.Extract ? "-" : "+") + new string('0', 23), word.ToString());
            var image = assembler.Assemble(TernaryVmInstructionCodec.FormatField(instruction) + "\nHALT");
            Assert.AreEqual(3, image.Version);
            Assert.AreEqual(word, image.Words[0]);
            Assert.HasCount(2, image.Words);
            var loaded = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(image));
            Assert.AreEqual(3, loaded.Version);
            Assert.AreEqual(word, loaded.Words[0]);
        }
    }

    [TestMethod]
    public void OldProfilesRejectFieldInstructionsAndReservedPatternsStillTrap()
    {
        var word = TernaryVmInstructionCodec.Encode(Field(TernaryVmFieldFunction.Extract, 0, 1, 0, 8));
        foreach (int version in new[] { 1, 2 })
        {
            Assert.ThrowsExactly<FormatException>(() => new TernaryVmAssembler().Assemble("TEXTRACT r0, r1, 0, 8", version));
            var run = new TernaryVmMachine(new TernaryVmImage([word], version: version)).Run(1);
            Assert.AreEqual(TernaryVmTrap.InvalidOpcode, run.Snapshot.Trap);
            Assert.AreEqual(0, run.Snapshot.ProgramCounter);
        }
        var chars = word.ToString().ToCharArray();
        chars[3] = '0';
        Assert.AreEqual(TernaryVmTrap.InvalidOpcode, TernaryVmInstructionCodecError(new string(chars)));
        for (int i = 14; i < 27; i++)
        {
            chars = word.ToString().ToCharArray();
            chars[i] = '+';
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding, TernaryVmInstructionCodecError(new string(chars)));
        }
        chars = word.ToString().ToCharArray();
        // Start 26, width 27, individually encodable but not a legal range.
        for (int i = 8; i < 14; i++) chars[i] = '+';
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, TernaryVmInstructionCodecError(new string(chars)));
    }

    private static TernaryVmTrap TernaryVmInstructionCodecError(string digits) =>
        Assert.ThrowsExactly<TernaryVmDecodeException>(() => TernaryVmInstructionCodec.Decode(TritNumber.Parse(digits), 3)).Trap;

    [TestMethod]
    public void ExtractInsertAndAliasedRegistersExecuteWithBalancedDigits()
    {
        var image = new TernaryVmAssembler().Assemble("""
            LI r0, -2
            LI r1, 0
            TINSERT r1, r0, 8, 19
            LI r2, 4
            TINSERT r1, r2, 0, 8
            TEXTRACT r3, r1, 8, 19
            TEXTRACT r1, r1, 0, 8
            TINSERT r1, r1, 2, 3
            TEXTRACT r0, r1, 0, 27
            HALT
            """);
        var run = new TernaryVmMachine(image).Run(10);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual(10L, run.StepsExecuted);
        Assert.AreEqual(-2L, Number(run.Snapshot.Registers[3]));
        Assert.AreEqual(40L, Number(run.Result)); // 4 + 9*4
        Assert.AreEqual(4L, Number(run.Snapshot.Registers[2]));
    }

    [TestMethod]
    public void CheckedInsertionTrapsWithoutChangingDestinationOrPc()
    {
        var machine = new TernaryVmMachine(new TernaryVmAssembler().Assemble("LI r0, 7\nLI r1, -2\nTINSERT r0, r1, 0, 1\nHALT"));
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, machine.Run(2).StopReason);
        var before = machine.Snapshot(true);
        var run = machine.Run(1);
        Assert.AreEqual(TernaryVmStopReason.Trapped, run.StopReason);
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, run.Snapshot.Trap);
        Assert.AreEqual(before.ProgramCounter, run.Snapshot.ProgramCounter);
        CollectionAssert.AreEqual(before.Registers.ToArray(), run.Snapshot.Registers.ToArray());
        CollectionAssert.AreEqual(before.Memory.ToArray(), machine.Snapshot(true).Memory.ToArray());
    }

    [TestMethod]
    public void InvalidOperandsAreRejectedAndVersionThreeInheritsEarlierServices()
    {
        var assembler = new TernaryVmAssembler();
        foreach (string source in new[] { "TEXTRACT r0, r1, -1, 1", "TINSERT r0, r1, 26, 2",
            "TEXTRACT r0, r1, 0, 0", "TEXTRACT r9, r1, 0, 1", "TINSERT r0, r1, 0, 9223372036854775807",
            "TEXTRACT r0, r1, 0" })
            Assert.ThrowsExactly<FormatException>(() => assembler.Assemble(source));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TernaryVmInstructionCodec.Encode(Field(TernaryVmFieldFunction.Insert, 0, 1, 27, 1)));
        Assert.ThrowsExactly<ArgumentException>(() => TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.Halt, FieldWidth: 1)));
        var legacy = assembler.Assemble("FLI r0, 0, EvenRank\nSYS 4\nHALT", 2);
        var upgraded = new TernaryVmImage(legacy.Words, version: 3, resultFormat: TernaryVmResultFormat.F27);
        var loaded = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(upgraded));
        Assert.AreEqual(TernaryVmResultFormat.F27, loaded.ResultFormat);
        using var a = new StringWriter();
        using var b = new StringWriter();
        var oldRun = new TernaryVmMachine(legacy, output: a).Run(100);
        var newRun = new TernaryVmMachine(loaded, output: b).Run(100);
        Assert.AreEqual(TernaryVmStopReason.Halted, oldRun.StopReason);
        Assert.AreEqual(oldRun.StopReason, newRun.StopReason);
        Assert.AreEqual(oldRun.Result, newRun.Result);
        Assert.AreEqual(a.ToString(), b.ToString());
    }

    private static long Number(TritNumber word)
    {
        long result = 0;
        for (int i = word.Width - 1; i >= 0; i--) result = result * 3 + word.GetDigit(i);
        return result;
    }
}
