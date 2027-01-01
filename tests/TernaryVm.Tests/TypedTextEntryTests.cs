using System.Globalization;
using System.Text.Json;
using Triad.Language;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using Triad.Text;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains typed text entry behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TypedTextEntryTests
{
    /// <summary>Verifies token behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Token(string text) => JsonSerializer.Serialize(text);
    /// <summary>Verifies wire behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tokens">The tokens the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Wire(params string[] tokens) =>
        tokens.Length.ToString(CultureInfo.InvariantCulture) + "\n" + string.Join("\n", tokens) + "\n";
    /// <summary>Verifies number behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static long Number(TritNumber word)
    {
        long n = 0;
        for (int i = word.Width - 1; i >= 0; i--) n = checked(n * 3 + word.GetDigit(i));
        return n;
    }
    /// <summary>Verifies round trip behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmImage RoundTrip(TernaryVmImage image) =>
        TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(image));
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmArtifact Compile(ValidatedProgram p, string mode = "bump") => mode switch
    {
        "bump" => TernaryVmBackend.Compile(p, typedEntry: true),
        "managed" => TernaryVmBackend.Compile(p, managedMemory: true, typedEntry: true),
        "owned" => TernaryVmBackend.Compile(p, ownershipSlots: true, typedEntry: true),
        "optimized" => TernaryVmBackend.Compile(p, optimizeOwnership: true, typedEntry: true),
        "compact" or "packed" => TernaryVmBackend.Compile(p, compactText: true, typedEntry: true),
        _ => throw new ArgumentException(nameof(mode))
    };
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="input">The input the scenario value supplied by this test or contract helper.</param>
    /// <param name="printed">The printed the value produced by this test or contract helper.</param>
    /// <param name="machine">The machine the value produced by this test or contract helper.</param>
    /// <param name="packed">The packed the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmRunResult Run(TernaryVmImage image, string input, out string printed,
        out TernaryVmMachine machine, bool packed = false)
    {
        using var reader = new StringReader(input);
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        machine = new TernaryVmMachine(image, reader, output, usePackedAllocator: packed);
        var run = machine.Run(100_000);
        printed = output.ToString();
        return run;
    }
    /// <summary>Verifies reject behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="input">The input the scenario value supplied by this test or contract helper.</param>
    /// <param name="status">The status the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
        private static void Reject(TernaryVmImage image, string input, long status, string mode = "bump")
    {
        var run = Run(image, input, out string printed, out var vm, mode == "packed");
        Assert.AreEqual(TernaryVmStopReason.Exited, run.StopReason);
        Assert.AreEqual((long?)status, run.Snapshot.ExitCode);
        Assert.AreEqual("", printed);
        Assert.AreEqual(TernaryVmMachine.RamWordCount, run.Snapshot.StackPointer);
        if (mode is "owned" or "optimized" or "compact" or "packed")
            Assert.AreEqual(0, vm.ManagedHeapDiagnostics!.Value.LiveWords);
    }
    /// <summary>Verifies character input preserves every tested unicode scalar behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CharacterInputPreservesEveryTestedUnicodeScalar()
    {
        var p = TirParser.ParseAndValidate("func @f(%c: char) -> char {entry: print %c ret %c}");
        var image = RoundTrip(Compile(p).Image);
        string frozen = TernaryVmImageCodec.Serialize(image);
        foreach (int cp in new[] { 0, 9, 10, 13, 34, 92, 127, 0x301, 0x3bb, 0x4e2d, 0xd7ff, 0xe000, 0xffff, 0x10000, 0x1f600, 0x10ffff })
        {
            string text = char.ConvertFromUtf32(cp);
            string token = "\"" + string.Concat(text.Select(c => "\\u" + ((int)c).ToString("X4", CultureInfo.InvariantCulture))) + "\"";
            var run = Run(image, Wire(token), out string printed, out _);
            Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
            Assert.AreEqual((long)cp, Number(run.Result));
            Assert.AreEqual(text + Environment.NewLine, printed);
        }
        Assert.AreEqual(frozen, TernaryVmImageCodec.Serialize(image));
        Reject(image, Wire(Token("")), 14);
        Reject(image, Wire(Token("e\u0301")), 14);
        Reject(image, Wire(Token("😀😀")), 14);
    }
    /// <summary>Verifies utf9 t descriptor and packed words match existing codec behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void Utf9TDescriptorAndPackedWordsMatchExistingCodec()
    {
        // Observe the descriptor without changing the compiler or exporting a
        // string reference as a public result: use the documented monitor ABI.
        var assembler = new TernaryVmAssembler();
        const string source = "LI r3, 0\nLI r2, 4\nLI r5, 2917\nSYS 13\nHALT";
        int start = assembler.Assemble(source, 2).Words.Count;
        var image = assembler.Assemble(source.Replace("LI r3, 0", $"LI r3, {start}", StringComparison.Ordinal), 2);
        Assert.HasCount(start, image.Words);
        foreach (string text in new[] { "", "ab😀", "\0Aπא中😀e\u0301", "\r\n\t\"\\/", "\U0010ffff" })
        {
            var run = Run(image, Token(text), out string printed, out var vm);
            Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
            Assert.AreEqual("", printed);
            var expected = Utf9TEncoding.Instance.Encode(text);
            var snap = vm.Snapshot(includeMemory: true);
            Assert.AreEqual((long)start, Number(snap.Registers[0]));
            Assert.AreEqual(0L, Number(snap.Registers[1]));
            Assert.AreEqual((long)(start + 3 + expected.Words.Length), Number(snap.Registers[3]));
            Assert.AreEqual((long)expected.ScalarCount, Number(snap.Memory[start]));
            Assert.AreEqual((long)Utf9TEncoding.Id, Number(snap.Memory[start + 1]));
            Assert.AreEqual((long)expected.CodeUnitCount, Number(snap.Memory[start + 2]));
            for (int i = 0; i < expected.Words.Length; i++)
                Assert.AreEqual(expected.Words[i], Number(snap.Memory[start + 3 + i]));
        }
    }
    /// <summary>Verifies mixed runtime text supports existing operations and fresh invocations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("bump")][DataRow("managed")][DataRow("owned")][DataRow("optimized")][DataRow("compact")][DataRow("packed")]
    public void MixedRuntimeTextSupportsExistingOperationsAndFreshInvocations(string mode)
    {
        var p = TriadCompiler.Compile("""
            func main(a: string, b: string, c: char, n: ti<27>, f: tf<21,6>, flag: bool) -> ti<12> {
                print(a); print(b); print(c); print(n); print(f); print(flag);
                let both: string = a + b;
                print(both); print(both.count); print(a <=> b);
                print(both[0]); print(both.slice(1, 2));
                print("{a}: {c}");
                return 7;
            }
            """).Validated;
        var image = RoundTrip(Compile(p, mode).Image);
        string frozen = TernaryVmImageCodec.Serialize(image);
        foreach (string[] values in new string[][] {
            ["ab😀\0e\u0301", "世界", "😀", "3812798742493", "1.5", "true"],
            ["", "中\r\n\t", "\0", "-3812798742493", "-0.125", "false"],
            ["e\u0301", "é", "λ", "0", "nan", "true"] })
        {
            using var expected = new StringWriter(CultureInfo.InvariantCulture);
            var value = new TirInterpreter().RunWithArguments(p, EntryArgumentText.Parse(p, values), output: expected);
            var run = Run(image, Wire(Token(values[0]), Token(values[1]), Token(values[2]), values[3], values[4], values[5]),
                out string printed, out var vm, mode == "packed");
            Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
            Assert.AreEqual((long)value.Number, Number(run.Result));
            Assert.AreEqual(expected.ToString(), printed);
            Assert.AreEqual(TernaryVmMachine.RamWordCount, run.Snapshot.StackPointer);
            if (mode is "owned" or "optimized" or "compact" or "packed")
            {
                var heap = vm.ManagedHeapDiagnostics!.Value;
                Assert.AreEqual(heap.PinnedWords, heap.LiveWords);
            }
        }
        Assert.AreEqual(frozen, TernaryVmImageCodec.Serialize(image));
    }
    /// <summary>Verifies invalid unused text and aggregate ram limit reject before output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("bump")][DataRow("managed")][DataRow("owned")][DataRow("optimized")][DataRow("compact")][DataRow("packed")]
    public void InvalidUnusedTextAndAggregateRamLimitRejectBeforeOutput(string mode)
    {
        var p = TirParser.ParseAndValidate("func @f(%a: string, %b: string, %c: char) -> void {entry: print %a ret}");
        var image = RoundTrip(Compile(p, mode).Image);
        foreach (string bad in new[] { "null", "abc", "\"\\uD800\"", "\"\\uDC00\"", "\"\\uD800x\"", "\"\\u12G4\"", "\"\\x\"", "\"x\" extra", "\"\t\"", "\"" + '\ud800' + "\"" })
            Reject(image, Wire(Token("first"), bad, Token("x")), 16, mode);
        Reject(image, Wire(Token("first"), Token("second"), Token("ab")), 14, mode);
        Reject(image, Wire(Token("first"), Token("second")), 15, mode);
        Reject(image, "3\n" + Token("first") + "\n", 16, mode);
        Reject(image, Wire(Token("first"), "\"" + new string('a', TernaryVmTypedEntry.MaxTextTokenChars) + "\"", Token("x")), 17, mode);
        // Each string fits on its own. Together they exceed 4096 VM words.
        string big = Token(new string('a', 7000));
        var ok = Run(image, Wire(big, Token(""), Token("x")), out _, out _, mode == "packed");
        Assert.AreEqual(TernaryVmStopReason.Halted, ok.StopReason);
        Reject(image, Wire(big, big, Token("x")), 17, mode);
    }
    /// <summary>Verifies bump heap exact boundary includes three word descriptor behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BumpHeapExactBoundaryIncludesThreeWordDescriptor()
    {
        var p = TirParser.ParseAndValidate("func @f(%s: string) -> ti<12> {entry: %n: ti<12> = text.count %s ret %n}");
        var artifact = Compile(p);
        int capacity = (TernaryVmMachine.RamWordCount - artifact.Image.Words.Count - artifact.StackWords - 3) * 3;
        var image = RoundTrip(artifact.Image);
        var run = Run(image, Wire(Token(new string('a', capacity))), out _, out _);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual((long)capacity, Number(run.Result));
        Reject(image, Wire(Token(new string('a', capacity + 1))), 17);
    }
    /// <summary>Verifies json escapes and physical line boundaries are unambiguous behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void JsonEscapesAndPhysicalLineBoundariesAreUnambiguous()
    {
        var p = TirParser.ParseAndValidate("func @f(%s: string) -> void {entry: print %s ret}");
        var image = RoundTrip(Compile(p).Image);
        var run = Run(image, "1\r\n\"\\uD83D\\uDE00\\n\\r\\t\\b\\f\\/\\\\\\\"\\u0000\"", out string printed, out _);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual("😀\n\r\t\b\f/\\\"\0" + Environment.NewLine, printed);
        Reject(image, "1\n", 16);
        Reject(image, Wire("\"\\u+001\""), 16);
        Reject(image, Wire("\"\\u 001\""), 16);
    }
    /// <summary>Verifies older entry profile and unsupported reference results remain rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OlderEntryProfileAndUnsupportedReferenceResultsRemainRejected()
    {
        var p = TirParser.ParseAndValidate("func @f(%s: string) -> void {entry: ret}");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p, monitorEntry: true));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p));
        var ret = TirParser.ParseAndValidate("func @f(%s: string) -> string {entry: ret %s}");
        Assert.ThrowsExactly<NotSupportedException>(() => Compile(ret));
    }
    /// <summary>Verifies cli accepts json text tokens without recompilation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CliAcceptsJsonTextTokensWithoutRecompilation()
    {
        string dir = Path.Combine(Path.GetTempPath(), "triad-typed-text-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string source = Path.Combine(dir, "f.triad"), path = Path.Combine(dir, "f.tvm");
            File.WriteAllText(source, "func main(s: string, c: char) -> void { print(s); print(c); }");
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["compile", source, "-o", path, "--typed-entry"]));
            string frozen = File.ReadAllText(path);
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["run", path, "--", Token("a\n\0😀"), Token("λ")]));
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["run", path, "--", Token(""), Token("\0")]));
            Assert.AreEqual(1, TernaryVmCli.MainEntry(["run", path, "--", Token("a"), Token("ab")]));
            Assert.AreEqual(frozen, File.ReadAllText(path));
        }
        finally { Directory.Delete(dir, true); }
    }
}
