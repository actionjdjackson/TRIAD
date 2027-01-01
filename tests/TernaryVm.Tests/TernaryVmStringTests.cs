using System.Globalization;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Text;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm string behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmStringTests
{
    /// <summary>Verifies multilingual literals and rebinding match interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void MultilingualLiteralsAndRebindingMatchInterpreter()
    {
        var program = TriadCompiler.Compile("""
            func main() -> ti<12> {
                let greeting: string = "Hello, ternary world!";
                var text: string = greeting;
                print(text);
                text = "ab😀"; print(text); print(greeting);
                print("Greek: λόγος"); print("Hebrew: בראשית");
                print("Chinese: 世界"); print("Emoji: 😀");
                print(""); print("a\0b"); print("e\u{301}");
                print(7); print(true);
                return 0;
            }
            """).Validated;
        using var expected = new StringWriter(CultureInfo.InvariantCulture);
        using var actual = new StringWriter(CultureInfo.InvariantCulture);
        _ = new TirInterpreter().Run(program, output: expected);
        var artifact = TernaryVmBackend.Compile(program);
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        Assert.AreEqual(2, image.Version);
        var result = new TernaryVmMachine(image, output: actual).Run(100000);
        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(expected.ToString(), actual.ToString());
        StringAssert.Contains(actual.ToString(), "a\0b");
        StringAssert.Contains(actual.ToString(), "e\u0301");
        Assert.AreEqual(4096, result.Snapshot.StackPointer);
    }
    /// <summary>Verifies literal in loop is reused across suspensions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LiteralInLoopIsReusedAcrossSuspensions()
    {
        var program = TriadCompiler.Compile("""
            func main() -> ti<12> {
                var i: ti<12> = 0;
                while i < 1000 {
                    print("ab😀");
                    i = i + 1;
                }
                return i;
            }
            """).Validated;
        using var output = new StringWriter();
        var vm = new TernaryVmMachine(TernaryVmBackend.Compile(program).Image, output: output);
        TernaryVmRunResult result;
        int slices = 0;
        do { result = vm.Run(101); }
        while (result.StopReason == TernaryVmStopReason.VmInstructionLimit && ++slices < 10000);
        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(string.Concat(Enumerable.Repeat("ab😀" + output.NewLine, 1000)), output.ToString());
    }
    /// <summary>Verifies monitor decodes packed words and rejects invalid descriptors behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MonitorDecodesPackedWordsAndRejectsInvalidDescriptors()
    {
        var packed = Utf9TEncoding.Instance.Encode("ab😀");
        foreach (var (count, tag, units, end, payload, trap) in new (long,long,long,long,long[],TernaryVmTrap?)[]
        {
            (packed.ScalarCount, 1, packed.CodeUnitCount, 105, packed.Words.ToArray(), null),
            (3, 99, 4, 105, packed.Words.ToArray(), TernaryVmTrap.InvalidEncoding),
            (-1, 1, 4, 105, packed.Words.ToArray(), TernaryVmTrap.InvalidEncoding),
            (3, 1, 4, 104, packed.Words.ToArray(), TernaryVmTrap.MemoryBounds),
            (3, 1, 4, 4097, packed.Words.ToArray(), TernaryVmTrap.MemoryBounds),
            (1, 1, 1, 104, new long[] { -9841 }, TernaryVmTrap.InvalidEncoding),
            (1, 1, 1, 104, new long[] { 19683 }, TernaryVmTrap.InvalidEncoding),
            (2, 1, 4, 105, packed.Words.ToArray(), TernaryVmTrap.InvalidEncoding)
        })
        {
            var words = new long[] { count, tag, units }.Concat(payload).ToArray();
            var lines = new List<string> { "LI r0, 100" };
            for (int i = 0; i < words.Length; i++)
            {
                lines.Add($"LI r4, {words[i].ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"ST r4, r0, {i}");
            }
            lines.Add($"LI r3, {end}"); lines.Add("SYS 7"); lines.Add("HALT");
            using var output = new StringWriter();
            var image = new TernaryVmAssembler().Assemble(string.Join('\n', lines));
            var result = new TernaryVmMachine(image, output: output).Run(1000);
            Assert.AreEqual(trap, result.Snapshot.Trap);
            Assert.AreEqual(trap is null ? TernaryVmStopReason.Halted : TernaryVmStopReason.Trapped, result.StopReason);
            Assert.AreEqual(trap is null ? "ab😀" + output.NewLine : "", output.ToString());
        }
    }
    /// <summary>Verifies sys7 requires version2 behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void Sys7RequiresVersion2()
    {
        var asm = new TernaryVmAssembler();
        var image = asm.Assemble("SYS 7\nHALT");
        Assert.AreEqual(2, image.Version);
        Assert.AreEqual(7L, TernaryVmInstructionCodec.Decode(image.Words[0], 2).Immediate);
        Assert.ThrowsExactly<TernaryVmDecodeException>(() => TernaryVmInstructionCodec.Decode(image.Words[0], 1));
        Assert.ThrowsExactly<FormatException>(() => asm.Assemble("SYS 7\nHALT", 1));
    }
}
