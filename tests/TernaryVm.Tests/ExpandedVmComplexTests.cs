using System.Globalization;
using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm complex behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmComplexTests
{
    private static readonly string[] Mnemonics = ["CADD", "CSUB", "CMUL", "CDIV", "CNEG", "CCONJ", "CABS2", "CCMP"];
    private static readonly int[] Pairs = [0, 2, 4, 6];
    /// <summary>Verifies all complex functions formats modes and aligned registers round trip behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllComplexFunctionsFormatsModesAndAlignedRegistersRoundTrip()
    {
        int cases = 0;
        for (int id = 14; id <= 21; id++)
        foreach (int format in new[] { 0, 1 })
        foreach (int mode in id is 18 or 19 ? new[] { 0 } : new[] { 0, 1 })
        foreach (int a in Pairs)
        foreach (int b in id is <= 17 or 21 ? Pairs : new[] { 0 })
        foreach (int d in id >= 20 ? Enumerable.Range(0, 9).ToArray() : Pairs)
        {
            var instruction = new TernaryVmInstruction(TernaryVmOpcode.Float, d, a, b,
                FloatFunction: (TernaryVmFloatFunction)id, Mode: mode, FloatFormatId: format);
            var word = TernaryVmInstructionCodec.Encode(instruction);
            Assert.AreEqual(instruction, TernaryVmInstructionCodec.Decode(word, 6));
            string asm = Mnemonics[id - 14] + (format == 1 ? ".R" : "") + $" r{d}, r{a}";
            if (id is <= 17 or 21) asm += $", r{b}";
            if (id is <= 17 or 20) asm += mode == 0 ? ", EvenRank" : ", TowardZero";
            if (id == 21) asm += mode == 0 ? ", equal" : ", notEqual";
            Assert.AreEqual(word.ToString(), new TernaryVmAssembler().Assemble(asm, 6).Words[0].ToString());
            cases++;
        }
        Assert.AreEqual(1808, cases);
    }
    /// <summary>Verifies capability is explicit and reserved encodings stay invalid behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CapabilityIsExplicitAndReservedEncodingsStayInvalid()
    {
        const string asm = "CADD r0, r2, r4, EvenRank";
        Assert.ThrowsExactly<FormatException>(() => new TernaryVmAssembler().Assemble(asm));
        var word = new TernaryVmAssembler().Assemble(asm, 6).Words[0];
        for (int version = 1; version <= 5; version++)
        {
            int v = version;
            Assert.ThrowsExactly<FormatException>(() => new TernaryVmAssembler().Assemble(asm, v));
            var image = new TernaryVmImage([word], version: version);
            if (version < 5)
                Assert.AreEqual(TernaryVmTrap.InvalidOpcode, new TernaryVmMachine(image).Run(1).Snapshot.Trap);
            else
            {
                var machine = new ExpandedVmMachine(image);
                machine.Step();
                Assert.AreEqual(TernaryVmTrap.InvalidOpcode, machine.Snapshot().Trap);
            }
        }
        Assert.ThrowsExactly<NotSupportedException>(() => new TernaryVmMachine(new TernaryVmImage([word], version: 6)));
        foreach (string invalid in new[] {
            "CADD r1, r2, r4, EvenRank", "CADD r0, r3, r4, EvenRank", "CADD r0, r2, r8, EvenRank",
            "CNEG r7, r0", "CCONJ r0, r5", "CCMP r8, r0, r6, less", "CABS2 r8, r1, TowardZero",
            "CNEG r0, r2, EvenRank"
        }) Assert.ThrowsExactly<FormatException>(() => new TernaryVmAssembler().Assemble(invalid, 6));

        var neg = new TernaryVmAssembler().Assemble("CNEG r0, r2", 6).Words[0];
        // Reserved trit, illegal format, nonzero inactive rb, nonzero unary mode.
        foreach (var invalid in new[] { Change(word, 15, "+"), Change(word, 14, "-"),
            Change(neg, 10, "+"), Change(neg, 12, "0"),
            Change(word, 6, "0"), Change(word, 8, "++"), Change(word, 10, "++") })
        {
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding,
                Assert.ThrowsExactly<TernaryVmDecodeException>(() => TernaryVmInstructionCodec.Decode(invalid, 6)).Trap);
            var malformed = new ExpandedVmMachine(new TernaryVmImage([invalid], version: 6));
            var before = malformed.Snapshot();
            malformed.Step();
            var after = malformed.Snapshot();
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding, after.Trap);
            Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
            CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
            CheckMemoryGeometry(before, after);
        }
        Assert.AreEqual(TernaryVmTrap.InvalidOpcode,
            Assert.ThrowsExactly<TernaryVmDecodeException>(() => TernaryVmInstructionCodec.Decode(Change(word, 3, "000"), 6)).Trap);

        const string old = "FLI.R r0, 1, EvenRank\nFNEG.R r0, r0\nHALT";
        var assembler = new TernaryVmAssembler();
        Assert.AreEqual(4, assembler.Assemble(old).Version);
        var v5 = assembler.Assemble(old, 5);
        var v6 = assembler.Assemble(old, 6);
        CollectionAssert.AreEqual(v5.Words.Select(w => w.ToString()).ToArray(), v6.Words.Select(w => w.ToString()).ToArray());
        var m5 = new ExpandedVmMachine(v5); var m6 = new ExpandedVmMachine(v6);
        Assert.AreEqual(TernaryVmStopReason.Halted, m5.Run(100));
        Assert.AreEqual(TernaryVmStopReason.Halted, m6.Run(100));
        CollectionAssert.AreEqual(m5.Snapshot().Registers.ToArray(), m6.Snapshot().Registers.ToArray());
        Assert.AreEqual(m5.Layout, m6.Layout);
        Assert.AreEqual(m5.FloatMetrics, m6.FloatMetrics);
        Assert.AreEqual(default(TernaryComplexAluMetrics), m6.ComplexMetrics);
        Assert.AreEqual(6, m6.Snapshot().ImageVersion);
    }
    /// <summary>Verifies independent cx2 oracle replays through real guest instructions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IndependentCx2OracleReplaysThroughRealGuestInstructions()
    {
        string[] rows = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "complex-oracle.tsv"));
        Assert.HasCount(172, rows);
        int checks = 0;
        foreach (string row in rows)
        {
            string[] f = row.Split('\t');
            int precision = int.Parse(f[0], CultureInfo.InvariantCulture);
            string suffix = precision == 18 ? ".R" : "";
            string source = string.Join("\n", Enumerable.Range(0, 4)
                .Select(i => FormattableString.Invariant($"LI r{i}, {Pack(f[i + 2], precision)}"))) + "\nLI r8, 99\n";
            source += string.Join("\n", Mnemonics.Take(4).Select(n => $"{n}{suffix} r4, r0, r2, {f[1]}")) +
                $"\nCABS2{suffix} r6, r0, {f[1]}\nCCONJ{suffix} r4, r0\nHALT";
            var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(new TernaryVmAssembler().Assemble(source, 6)));
            var machine = new ExpandedVmMachine(image);
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, machine.Run(image.Words.Count - 7));
            var baseline = machine.Snapshot();
            int cursor = 6;
            for (int operation = 0; operation < 6; operation++)
            {
                var before = machine.Snapshot();
                machine.Step();
                var after = machine.Snapshot();
                Assert.AreEqual(TernaryVmState.Running, after.State, row);
                Assert.AreEqual(before.ProgramCounter + 1, after.ProgramCounter);
                Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
                int dest = operation == 4 ? 6 : 4;
                int width = operation == 4 ? 1 : 2;
                for (int j = 0; j < 9; j++)
                {
                    if (j >= dest && j < dest + width)
                    {
                        Assert.AreEqual(Pack(f[cursor++], precision), TernaryVmInteger.ToInt64(after.Registers[j]), row);
                        checks++;
                    }
                    else Assert.AreEqual(before.Registers[j], after.Registers[j]);
                }
                CheckMemoryGeometry(baseline, after);
                Assert.AreEqual(default(TernaryFloatAluMetrics), machine.FloatMetrics);
            }
            Assert.AreEqual(f.Length, cursor);
            Assert.IsGreaterThanOrEqualTo(precision, machine.ComplexMetrics.LargestVectorTrits);
            Assert.AreEqual(TernaryVmStopReason.Halted, machine.Run(1));
        }
        Assert.AreEqual(1892, checks);
    }
    /// <summary>Verifies overlap comparison negation and metrics preserve register contract behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OverlapComparisonNegationAndMetricsPreserveRegisterContract()
    {
        foreach (string suffix in new[] { "", ".R" })
        {
            int format = suffix == "" ? 0 : 1;
            int p = format == 0 ? 21 : 18;
            string source = $"FLI{suffix} r0, 2, EvenRank\nFLI{suffix} r1, 3, EvenRank\nFLI{suffix} r2, 4, EvenRank\nFLI{suffix} r3, -1, EvenRank\nLI r8, 87\n" +
                $"CMUL{suffix} r2, r0, r2, EvenRank\nCNEG{suffix} r2, r2\nCCMP{suffix} r1, r2, r2, equal\nCABS2{suffix} r3, r2, EvenRank\nHALT";
            var image = new TernaryVmAssembler().Assemble(source, 6);
            var machine = new ExpandedVmMachine(image);
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, machine.Run(image.Words.Count - 5));
            var start = machine.Snapshot();
            var x = new TernaryComplexValue(TernaryVmFloatCodec.Decode(start.Registers[0], format), TernaryVmFloatCodec.Decode(start.Registers[1], format));
            var y = new TernaryComplexValue(TernaryVmFloatCodec.Decode(start.Registers[2], format), TernaryVmFloatCodec.Decode(start.Registers[3], format));
            var product = BalancedTernaryComplexAlu.Run(TernaryComplexAluOperation.Multiply, x, y, TernaryFloatTieMode.EvenRank);
            machine.Step();
            Assert.AreEqual(product.Metrics, machine.ComplexMetrics);
            Assert.AreEqual(TernaryVmFloatCodec.Encode(product.Value.Real, format), machine.Snapshot().Registers[2]);
            Assert.AreEqual(TernaryVmFloatCodec.Encode(product.Value.Imaginary, format), machine.Snapshot().Registers[3]);
            var neg = BalancedTernaryComplexAlu.Negate(product.Value);
            machine.Step();
            Assert.AreEqual(TernaryVmFloatCodec.Encode(neg.Value.Real, format), machine.Snapshot().Registers[2]);
            Assert.AreEqual(TernaryVmFloatCodec.Encode(neg.Value.Imaginary, format), machine.Snapshot().Registers[3]);
            Assert.AreEqual(product.Metrics.DigitWork.DigitwiseNegations + neg.Metrics.DigitWork.DigitwiseNegations, machine.ComplexMetrics.DigitWork.DigitwiseNegations);
            Assert.AreEqual(Math.Max(product.Metrics.LargestVectorTrits, neg.Metrics.LargestVectorTrits), machine.ComplexMetrics.LargestVectorTrits);
            machine.Step();
            Assert.AreEqual(1L, TernaryVmInteger.ToInt64(machine.Snapshot().Registers[1]));
            machine.Step();
            var norm = BalancedTernaryComplexAlu.AbsSquared(neg.Value, TernaryFloatTieMode.EvenRank);
            Assert.AreEqual(TernaryVmFloatCodec.Encode(norm.Value, format), machine.Snapshot().Registers[3]);
            Assert.AreEqual(87L, TernaryVmInteger.ToInt64(machine.Snapshot().Registers[8]));
            Assert.AreEqual(default(TernaryFloatAluMetrics), machine.FloatMetrics);

            string nanAsm = $"LI r0, {Pack("nan", p)}\nLI r1, {Pack($"0:{-(Pow3(27-p)-1)/2}", p)}\nCCMP{suffix} r4, r0, r0, equal\nCCMP{suffix} r5, r0, r0, notEqual\nHALT";
            var nanMachine = new ExpandedVmMachine(new TernaryVmAssembler().Assemble(nanAsm, 6));
            Assert.AreEqual(TernaryVmStopReason.Halted, nanMachine.Run(100));
            Assert.AreEqual(0L, TernaryVmInteger.ToInt64(nanMachine.Snapshot().Registers[4]));
            Assert.AreEqual(1L, TernaryVmInteger.ToInt64(nanMachine.Snapshot().Registers[5]));
        }
    }
    /// <summary>Verifies strict input validation traps without publishing any destination or metrics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StrictInputValidationTrapsWithoutPublishingAnyDestinationOrMetrics()
    {
        foreach (string suffix in new[] { "", ".R" })
        foreach (int corrupt in Enumerable.Range(0, 4))
        foreach (bool comparison in new[] { false, true })
        {
            string source = string.Join("\n", Enumerable.Range(0, 4).Select(i => $"FLI{suffix} r{i}, {(i == 0 ? "nan" : "1, EvenRank")}")) +
                $"\nCNEG{suffix} r4, r0\nLI r{corrupt}, 0\n" +
                (comparison ? $"CCMP{suffix} r4, r0, r2, equal" : $"CMUL{suffix} r4, r0, r2, EvenRank") + "\nHALT";
            var image = new TernaryVmAssembler().Assemble(source, 6);
            var machine = new ExpandedVmMachine(image);
            Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, machine.Run(image.Words.Count - 2));
            var before = machine.Snapshot();
            var metrics = machine.ComplexMetrics;
            machine.Step();
            var after = machine.Snapshot();
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, after.Trap);
            Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
            Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
            CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
            CheckMemoryGeometry(before, after);
            Assert.AreEqual(metrics, machine.ComplexMetrics);
            machine.Step();
            Assert.AreEqual(after.MachineSteps, machine.Snapshot().MachineSteps);
        }

        // Pair destination would overwrite the invalid left imaginary component on partial publication.
        var pairImage = new TernaryVmAssembler().Assemble("FLI r0, 1, EvenRank\nCNEG r0, r0\nHALT", 6);
        var pair = new ExpandedVmMachine(pairImage);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, pair.Run(pairImage.Words.Count - 2));
        var b = pair.Snapshot();
        pair.Step();
        Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding, pair.Snapshot().Trap);
        CollectionAssert.AreEqual(b.Registers.ToArray(), pair.Snapshot().Registers.ToArray());
    }
    /// <summary>Verifies change behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <param name="replacement">The replacement the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Change(TritNumber word, int offset, string replacement)
    {
        string s = word.ToString();
        return TritNumber.Parse(s[..offset] + replacement + s[(offset + replacement.Length)..]);
    }
    /// <summary>Verifies pow3 behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Pow3(int n) { long result = 1; while (n-- > 0) result *= 3; return result; }
    /// <summary>Verifies pack behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="field">The field the scenario value supplied by this test or contract helper.</param>
    /// <param name="precision">The precision the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        // Independent integer packing of the oracle's exact significand/exponent tokens.
    private static long Pack(string field, int precision)
    {
        long scale = Pow3(precision), special = (Pow3(27 - precision) - 1) / 2;
        if (field == "nan") return special * scale;
        if (field == "+inf") return special * scale + (scale - 1) / 2;
        if (field == "-inf") return special * scale - (scale - 1) / 2;
        string[] pair = field.Split(':');
        return checked(long.Parse(pair[0], CultureInfo.InvariantCulture) + long.Parse(pair[1], CultureInfo.InvariantCulture) * scale);
    }
    /// <summary>Verifies check memory geometry behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="before">The before the scenario value supplied by this test or contract helper.</param>
    /// <param name="after">The after the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckMemoryGeometry(ExpandedVmSnapshot before, ExpandedVmSnapshot after)
    {
        Assert.AreEqual(before.StackPointer, after.StackPointer);
        Assert.AreEqual(before.FreeFrames, after.FreeFrames);
        Assert.AreEqual(before.HeapPages, after.HeapPages);
        Assert.AreEqual(before.StackPages, after.StackPages);
        Assert.AreEqual(before.ReservedTableEntries, after.ReservedTableEntries);
    }
}
