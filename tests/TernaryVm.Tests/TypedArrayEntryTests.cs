using System.Globalization;
using System.Numerics;
using Triad.Float;
using Triad.Language;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains typed array entry behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TypedArrayEntryTests
{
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
        "compact" or "packed" => TernaryVmBackend.Compile(p, compactBuffer: true, typedEntry: true),
        _ => throw new ArgumentException(nameof(mode))
    };
    /// <summary>Verifies round trip behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmImage RoundTrip(TernaryVmImage image) => TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(image));
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="input">The input the scenario value supplied by this test or contract helper.</param>
    /// <param name="printed">The printed the value produced by this test or contract helper.</param>
    /// <param name="vm">The vm the value produced by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmRunResult Run(TernaryVmImage image, string input, out string printed,
        out TernaryVmMachine vm, string mode = "bump")
    {
        using var reader = new StringReader(input);
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        vm = new TernaryVmMachine(image, reader, output, usePackedAllocator: mode == "packed");
        var run = vm.Run(500_000);
        printed = output.ToString();
        return run;
    }
    /// <summary>Verifies check owners behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
        private static void CheckOwners(TernaryVmMachine vm, string mode)
    {
        if (mode is "owned" or "optimized" or "compact" or "packed")
        {
            var heap = vm.ManagedHeapDiagnostics!.Value;
            Assert.AreEqual(heap.PinnedWords, heap.LiveWords);
        }
    }
    /// <summary>Verifies reject behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="wire">The wire the scenario value supplied by this test or contract helper.</param>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
        private static void Reject(TernaryVmImage image, string wire, long code, string mode = "bump")
    {
        var run = Run(image, wire, out string printed, out var vm, mode);
        Assert.AreEqual(TernaryVmStopReason.Exited, run.StopReason);
        Assert.AreEqual((long?)code, run.Snapshot.ExitCode);
        Assert.AreEqual("", printed);
        Assert.AreEqual(TernaryVmMachine.RamWordCount, run.Snapshot.StackPointer);
        CheckOwners(vm, mode);
    }
    /// <summary>Verifies all integer widths have exact endpoints and reject out of range elements behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllIntegerWidthsHaveExactEndpointsAndRejectOutOfRangeElements()
    {
        for (int width = 1; width <= 27; width++)
        {
            var p = TirParser.ParseAndValidate($"func @f(%a: buf<ti<{width}>>) -> ti<{width}> {{entry: %i: ti<12> = const 2 %r: ti<{width}> = mem.load %a, %i ret %r}}");
            var image = RoundTrip(Compile(p).Image);
            long max = (long)((BigInteger.Pow(3, width) - 1) / 2);
            var run = Run(image, Wire(FormattableString.Invariant($"[{-max},0,{max}]")), out _, out _);
            Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
            Assert.AreEqual(max, Number(run.Result));
            Reject(image, Wire(FormattableString.Invariant($"[0,0,{max+1}]")), 14);
            Reject(image, Wire(FormattableString.Invariant($"[{-max-1},0,0]")), 14);
        }
    }
    /// <summary>Verifies mixed arrays match interpreter including empty and special values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("bump")][DataRow("managed")][DataRow("owned")][DataRow("optimized")][DataRow("compact")][DataRow("packed")]
    public void MixedArraysMatchInterpreterIncludingEmptyAndSpecialValues(string mode)
    {
        var p = TriadCompiler.Compile("""
            func main(a: [ti<27>], t: [trit], b: [bool], f: [tf<21,6>], label: string, c: char) -> ti<12> {
                print(label); print(c); print(a); print(t); print(b); print(f); print(a.count);
                return 7;
            }
            """).Validated;
        var image = RoundTrip(Compile(p, mode).Image);
        string frozen = TernaryVmImageCodec.Serialize(image);
        foreach (string[] tokens in new string[][] {
            ["[-3812798742493,0,3812798742493]", "[-1,0,1]", "[true,false]", "[1.5,-0.125,0,\"nan\",\"+inf\",\"-inf\"]", "sensor😀", "λ"],
            ["[]", "[]", "[]", "[]", "", "\0"],
            ["[42]", "[1]", "[false]", "[0.333333333333333333333333333333]", "e\u0301", "😀"] })
        {
            using var expected = new StringWriter(CultureInfo.InvariantCulture);
            var reference = new TirInterpreter().RunWithArguments(p, EntryArgumentText.Parse(p, tokens), output: expected);
            string[] wire = [.. tokens.Take(4), System.Text.Json.JsonSerializer.Serialize(tokens[4]), System.Text.Json.JsonSerializer.Serialize(tokens[5])];
            var run = Run(image, Wire(wire), out string printed, out var vm, mode);
            Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
            Assert.AreEqual((long)reference.Number, Number(run.Result));
            Assert.AreEqual(expected.ToString(), printed);
            Assert.AreEqual(TernaryVmMachine.RamWordCount, run.Snapshot.StackPointer);
            CheckOwners(vm, mode);
        }
        Assert.AreEqual(frozen, TernaryVmImageCodec.Serialize(image));
    }
    /// <summary>Verifies independent buffers and source copies preserve value semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("bump")][DataRow("managed")][DataRow("owned")][DataRow("optimized")][DataRow("compact")][DataRow("packed")]
    public void IndependentBuffersAndSourceCopiesPreserveValueSemantics(string mode)
    {
        var p = TriadCompiler.Compile("""
            func main(a: [ti<27>], b: [ti<27>]) -> ti<27> {
                var local: [ti<27>] = a;
                local[0] = 99;
                print(local); print(a); print(b);
                return b[0];
            }
            """).Validated;
        var image = RoundTrip(Compile(p, mode).Image);
        string frozen = TernaryVmImageCodec.Serialize(image);
        foreach (string array in new[] { "[7,8]", "[-8,0]" })
        {
            using var expected = new StringWriter(CultureInfo.InvariantCulture);
            var reference = new TirInterpreter().RunWithArguments(p, EntryArgumentText.Parse(p, [array, array]), output: expected);
            var run = Run(image, Wire(array, array), out string printed, out var vm, mode);
            Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
            Assert.AreEqual((long)reference.Number, Number(run.Result));
            Assert.AreEqual(expected.ToString(), printed);
            CheckOwners(vm, mode);
        }
        // Also mutate the input buffer directly at the TIR level to prove that
        // the two runtime allocations do not alias (independent of source copies).
        var direct = TirParser.ParseAndValidate("func @f(%a: buf<ti<12>>, %b: buf<ti<12>>) -> ti<12> {entry: %i: ti<12> = const 0 %v: ti<12> = const 99 mem.store %a, %i, %v %r: ti<12> = mem.load %b, %i ret %r}");
        var r = Run(RoundTrip(Compile(direct, mode).Image), Wire("[7]", "[7]"), out _, out var directVm, mode);
        Assert.AreEqual(TernaryVmStopReason.Halted, r.StopReason);
        Assert.AreEqual(7L, Number(r.Result));
        CheckOwners(directVm, mode);
        Assert.AreEqual(frozen, TernaryVmImageCodec.Serialize(image));
    }
    /// <summary>Verifies malformed unused elements and aggregate ram exhaustion fail before output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("bump")][DataRow("managed")][DataRow("owned")][DataRow("optimized")][DataRow("compact")][DataRow("packed")]
    public void MalformedUnusedElementsAndAggregateRamExhaustionFailBeforeOutput(string mode)
    {
        var p = TirParser.ParseAndValidate("func @f(%a: buf<ti<2>>, %b: buf<ti<2>>, %c: buf<bool>) -> void {entry: print %a ret}");
        var image = RoundTrip(Compile(p, mode).Image);
        foreach (string bad in new[] { "null", "{}", "[1,]", "[[1]]", "[1,null]", "[1,\"2\"]", "[1,true]", "[1,1.0]", "[1,1e0]", "[+1]", "[01]" })
            Reject(image, Wire("[1]", bad, "[]"), 16, mode);
        Reject(image, Wire("[1]", "[1,5]", "[]"), 14, mode);
        Reject(image, Wire("[1]", "[]", "[true,1]"), 16, mode);
        Reject(image, Wire("[1]", "[]"), 15, mode);
        Reject(image, Wire("[1]", new string(' ', TernaryVmTypedEntry.MaxArrayTokenChars + 1), "[]"), 17, mode);
        string tooMany = "[" + string.Join(",", Enumerable.Repeat("0", 4095)) + "]";
        Reject(image, Wire("[1]", tooMany, "[]"), 17, mode);
        string big = "[" + string.Join(",", Enumerable.Repeat("0", 2400)) + "]";
        // Each array fits individually; the second cannot fit alongside the first.
        var ok = Run(image, Wire("[]", big, "[]"), out _, out _, mode);
        Assert.AreEqual(TernaryVmStopReason.Halted, ok.StopReason);
        Reject(image, Wire(big, big, "[]"), 17, mode);
    }
    /// <summary>Verifies buffer header and exact f27 payloads use existing guest layout behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BufferHeaderAndExactF27PayloadsUseExistingGuestLayout()
    {
        const int elementTag = 15382;
        var assembler = new TernaryVmAssembler();
        string source = $"LI r3, 0\nLI r2, {TernaryVmTypedEntry.ArrayTagBase + elementTag}\nLI r5, {TernaryVmTypedEntry.ReadSelector}\nSYS 13\nHALT";
        int start = assembler.Assemble(source, 2).Words.Count;
        var image = assembler.Assemble(source.Replace("LI r3, 0", $"LI r3, {start}", StringComparison.Ordinal), 2);
        Assert.HasCount(start, image.Words);
        var format = new FloatFormat(21, 6);
        string max = (format.H * BigInteger.Pow(3, 343)).ToString(CultureInfo.InvariantCulture);
        string tiny = "0." + (BigInteger.Pow(10, 220) / BigInteger.Pow(3, 384)).ToString(CultureInfo.InvariantCulture).PadLeft(220, '0');
        var scalar = TirParser.ParseAndValidate("func @f(%x: tf<21,6>) -> tf<21,6> {entry: ret %x}");
        string[] tokens = ["1.5", "0", "-0.125", tiny, max, "nan", "+inf", "-inf"];
        string array = "[" + string.Join(",", tokens.Select(t => t is "nan" or "+inf" or "-inf" ? "\"" + t + "\"" : t)) + "]";
        var run = Run(image, array, out _, out var vm);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        var snap = vm.Snapshot(includeMemory: true);
        Assert.AreEqual((long)start, Number(snap.Registers[0]));
        Assert.AreEqual(0L, Number(snap.Registers[1]));
        Assert.AreEqual((long)(start + 2 + tokens.Length), Number(snap.Registers[3]));
        Assert.AreEqual((long)tokens.Length, Number(snap.Memory[start]));
        Assert.AreEqual((long)elementTag, Number(snap.Memory[start + 1]));
        for (int i = 0; i < tokens.Length; i++)
        {
            var value = new TirInterpreter().RunWithArguments(scalar, EntryArgumentText.Parse(scalar, [tokens[i]])).Float!;
            var actual = TernaryVmFloatCodec.Decode(snap.Memory[start + 2 + i]);
            Assert.AreEqual(value.Kind.ToString(), actual.Kind.ToString());
            Assert.AreEqual(value.Exponent, actual.Exponent);
            Assert.AreEqual(value.Significand, new BigInteger(Number(actual.Significand)));
        }
        var invalid = Run(image, "[1,\"2\"]", out _, out var invalidVm);
        Assert.AreEqual(TernaryVmStopReason.Halted, invalid.StopReason);
        Assert.AreEqual(1L, Number(invalidVm.Snapshot().Registers[1]));
    }
    /// <summary>Verifies exact bump heap capacity and empty descriptor accounting behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactBumpHeapCapacityAndEmptyDescriptorAccounting()
    {
        var p = TirParser.ParseAndValidate("func @f(%a: buf<ti<1>>) -> ti<12> {entry: %n: ti<12> = mem.len %a ret %n}");
        var artifact = Compile(p);
        int capacity = TernaryVmMachine.RamWordCount - artifact.Image.Words.Count - artifact.StackWords - 2;
        // Executes a local helper step used by the surrounding test scenario.
                string ArrayOf(int count) => "[" + string.Join(",", Enumerable.Repeat("0", count)) + "]";
        var image = RoundTrip(artifact.Image);
        foreach (int count in new[] { 0, capacity })
        {
            var run = Run(image, Wire(ArrayOf(count)), out _, out _);
            Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
            Assert.AreEqual((long)count, Number(run.Result));
        }
        Reject(image, Wire(ArrayOf(capacity + 1)), 17);
    }
    /// <summary>Verifies float array arithmetic uses native f27 and rejects out of range values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FloatArrayArithmeticUsesNativeF27AndRejectsOutOfRangeValues()
    {
        var p = TirParser.ParseAndValidate("func @f(%a: buf<tf<21,6>>) -> tf<21,6> {entry: %i: ti<12> = const 0 %j: ti<12> = const 1 %x: tf<21,6> = mem.load %a, %i %y: tf<21,6> = mem.load %a, %j %r: tf<21,6> = fadd %x, %y, evenrank ret %r}");
        var artifact = Compile(p, "compact");
        StringAssert.Contains(artifact.Assembly, "FADD");
        var image = RoundTrip(artifact.Image);
        foreach (string token in new[] { "[1.5,2.25]", "[-0.125,0.125]", "[\"+inf\",\"-inf\"]", "[\"nan\",1]" })
        {
            var value = new TirInterpreter().RunWithArguments(p, EntryArgumentText.Parse(p, [token])).Float!;
            var run = Run(image, Wire(token), out _, out _, "compact");
            Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
            var actual = TernaryVmFloatCodec.Decode(run.Result);
            Assert.AreEqual(value.Kind.ToString(), actual.Kind.ToString());
            Assert.AreEqual(value.Exponent, actual.Exponent);
            Assert.AreEqual(value.Significand, new BigInteger(Number(actual.Significand)));
        }
        var format = new FloatFormat(21, 6);
        string over = (format.H * BigInteger.Pow(3, 343) + 1).ToString(CultureInfo.InvariantCulture);
        Reject(image, Wire("[0," + over + "]"), 14, "compact");
        foreach (string token in new[] { "[1,\"1.5\"]", "[1,\"NaN\"]", "[1,\"\\uD800\"]", "[1,true]", "[1,1e2]" })
            Reject(image, Wire(token), 16, "compact");
    }
}
