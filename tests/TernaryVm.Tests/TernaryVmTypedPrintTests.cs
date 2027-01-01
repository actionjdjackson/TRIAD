using System.Globalization;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm typed print behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmTypedPrintTests
{
    /// <summary>Verifies source arrays and booleans match interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void SourceArraysAndBooleansMatchInterpreter()
    {
        var compiled = TriadCompiler.Compile("""
            func main() -> ti<12> {
                print(true); print(false);
                var numbers: [ti<12>] = [1, 2, 3, 5, 7];
                let copy: [ti<12>] = numbers;
                numbers[0] = -9;
                print(numbers); print(copy); print(numbers.count);
                let trits: [trit] = [-1, 0, 1]; print(trits);
                let flags: [bool] = [true, false, true]; print(flags);
                let values: [tf<21,6>] = [1.0, 0.0, 1.0 / 3.0]; print(values);
                let empty: [ti<12>] = []; print(empty);
                return 7;
            }
            """);
        Assert.IsFalse(compiled.TirText.Contains("text.format", StringComparison.Ordinal));
        using var expected = new StringWriter(CultureInfo.InvariantCulture);
        using var actual = new StringWriter(CultureInfo.InvariantCulture);
        _ = new TirInterpreter().Run(compiled.Validated, output: expected);
        var artifact = TernaryVmBackend.Compile(compiled.Validated);
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        Assert.AreEqual(2, image.Version);
        var machine = new TernaryVmMachine(image, output: actual);
        TernaryVmRunResult run;
        do { run = machine.Run(17); } while (run.StopReason == TernaryVmStopReason.VmInstructionLimit);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual(expected.ToString(), actual.ToString());
        CollectionAssert.AreEqual(new[] { "true", "false", "[-9, 2, 3, 5, 7]", "[1, 2, 3, 5, 7]", "5", "[-1, 0, 1]", "[true, false, true]", "[1, 0, 0.333333333333]", "[]" },
            actual.ToString().Split(new[] {'\r','\n'}, StringSplitOptions.RemoveEmptyEntries));
        Assert.AreEqual(4096, run.Snapshot.StackPointer);
    }
    /// <summary>Verifies extended services preserve legacy encoding and require v2 behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExtendedServicesPreserveLegacyEncodingAndRequireV2()
    {
        for (int service = 1; service <= 4; service++)
        {
            var instruction = new TernaryVmInstruction(TernaryVmOpcode.SystemCall, Immediate: service);
            var word = TernaryVmInstructionCodec.Encode(instruction);
            Assert.AreEqual(new string('0', 22), word.ToString()[5..]);
            Assert.AreEqual(instruction, TernaryVmInstructionCodec.Decode(word, 1));
            Assert.AreEqual(instruction, TernaryVmInstructionCodec.Decode(word, 2));
        }
        foreach (int service in new[] { 5, 6 })
        {
            var image = new TernaryVmAssembler().Assemble($"SYS {service}\nHALT");
            Assert.AreEqual(2, image.Version);
            Assert.AreEqual((long)service, TernaryVmInstructionCodec.Decode(image.Words[0], 2).Immediate);
            Assert.ThrowsExactly<TernaryVmDecodeException>(() => TernaryVmInstructionCodec.Decode(image.Words[0], 1));
            Assert.ThrowsExactly<FormatException>(() => new TernaryVmAssembler().Assemble($"SYS {service}\nHALT", 1));
        }
    }
    /// <summary>Verifies invalid boolean traps before output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidBooleanTrapsBeforeOutput()
    {
        using var output = new StringWriter();
        var image = new TernaryVmAssembler().Assemble("LI r0, -1\nSYS 5\nHALT");
        var run = new TernaryVmMachine(image, output: output).Run(100);
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, run.Snapshot.Trap);
        Assert.AreEqual("", output.ToString());
    }
    /// <summary>Verifies buffer monitor validates complete span tag and cells before output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BufferMonitorValidatesCompleteSpanTagAndCellsBeforeOutput()
    {
        foreach (var (length, storedTag, expectedTag, end, value, trap) in new[]
        {
            (2, 112, 112, 103, 1, TernaryVmTrap.MemoryBounds),
            (-1, 112, 112, 103, 1, TernaryVmTrap.MemoryBounds),
            (1, 112, 113, 103, 1, TernaryVmTrap.BufferTypeMismatch),
            (1, 112, 112, 4097, 1, TernaryVmTrap.MemoryBounds),
            (1, 1, 1, 103, -1, TernaryVmTrap.InvalidEncoding),
            (1, 101, 101, 103, 2, TernaryVmTrap.ArithmeticOverflow),
            (1, 15382, 15382, 103, 0, TernaryVmTrap.InvalidFloatEncoding)
        })
        {
            string asm = $"""
                LI r0, 100
                LI r4, {length}
                ST r4, r0, 0
                LI r4, {storedTag}
                ST r4, r0, 1
                LI r4, {value}
                ST r4, r0, 2
                LI r2, {expectedTag}
                LI r3, {end}
                SYS 6
                HALT
                """;
            using var output = new StringWriter();
            var run = new TernaryVmMachine(new TernaryVmAssembler().Assemble(asm), output: output).Run(1000);
            Assert.AreEqual(trap, run.Snapshot.Trap);
            Assert.AreEqual("", output.ToString());
        }
    }
    /// <summary>Verifies wide array bookkeeping does not enable wide arithmetic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void WideArrayBookkeepingDoesNotEnableWideArithmetic()
    {
        foreach (string body in new[] {
            "%n: ti<40> = const 3812798742494 ret",
            "%n: ti<40> = const 1 %r: ti<40> = tadd.checked %n, %n ret" })
            Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(
                TirParser.ParseAndValidate($"func @f() -> void {{ entry: {body} }}")));
    }
}
