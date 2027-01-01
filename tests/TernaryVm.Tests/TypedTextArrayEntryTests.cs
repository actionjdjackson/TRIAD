using System.Globalization;
using System.Text.Json;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains typed text array entry behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TypedTextArrayEntryTests
{
    /// <summary>Verifies wire behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="tokens">The tokens the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Wire(params string[] tokens) =>
        tokens.Length.ToString(CultureInfo.InvariantCulture) + "\n" + string.Join("\n", tokens) + "\n";
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmArtifact Compile(ValidatedProgram p, string mode) => mode switch
    {
        "bump" => TernaryVmBackend.Compile(p, typedEntry: true),
        "managed" => TernaryVmBackend.Compile(p, managedMemory: true, typedEntry: true),
        "owned" => TernaryVmBackend.Compile(p, ownershipSlots: true, typedEntry: true),
        "optimized" => TernaryVmBackend.Compile(p, optimizeOwnership: true, typedEntry: true),
        "compact" or "packed" => TernaryVmBackend.Compile(p, compactBuffer: true, typedEntry: true),
        _ => throw new ArgumentException(nameof(mode))
    };
    /// <summary>Verifies image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmImage Image(ValidatedProgram p, string mode) =>
        TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(Compile(p, mode).Image));
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <param name="wire">The wire the scenario value supplied by this test or contract helper.</param>
    /// <param name="printed">The printed the value produced by this test or contract helper.</param>
    /// <param name="vm">The vm the value produced by this test or contract helper.</param>
    /// <param name="generations">The generations the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmRunResult Run(TernaryVmImage image, string mode, string wire,
        out string printed, out TernaryVmMachine vm, long generations = CompactHeapReference.MaximumGeneration)
    {
        using var reader = new StringReader(wire);
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        vm = new TernaryVmMachine(image, reader, output, compactGenerationLimit: generations, usePackedAllocator: mode == "packed");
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
    /// <summary>Verifies match behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <param name="tokens">The tokens the scenario values supplied by this test or contract helper.</param>
        private static void Match(ValidatedProgram p, TernaryVmImage image, string mode, params string[] tokens)
    {
        using var expected = new StringWriter(CultureInfo.InvariantCulture);
        _ = new TirInterpreter().RunWithArguments(p, EntryArgumentText.Parse(p, tokens), output: expected);
        var run = Run(image, mode, Wire(tokens), out string printed, out var vm);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual(expected.ToString(), printed);
        Assert.AreEqual(TernaryVmMachine.RamWordCount, run.Snapshot.StackPointer);
        CheckOwners(vm, mode);
    }
    /// <summary>Verifies reject behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <param name="status">The status the scenario value supplied by this test or contract helper.</param>
    /// <param name="tokens">The tokens the scenario value supplied by this test or contract helper.</param>
    /// <param name="generations">The generations the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmMachine Reject(TernaryVmImage image, string mode, long status, string[] tokens,
        long generations = CompactHeapReference.MaximumGeneration)
    {
        var run = Run(image, mode, Wire(tokens), out string printed, out var vm, generations);
        Assert.AreEqual(TernaryVmStopReason.Exited, run.StopReason);
        Assert.AreEqual((long?)status, run.Snapshot.ExitCode);
        Assert.AreEqual("", printed);
        Assert.AreEqual(TernaryVmMachine.RamWordCount, run.Snapshot.StackPointer);
        CheckOwners(vm, mode);
        return vm;
    }
    /// <summary>Verifies character arrays use scalar words and exact literal spelling behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("bump")][DataRow("managed")][DataRow("owned")][DataRow("optimized")][DataRow("compact")][DataRow("packed")]
    public void CharacterArraysUseScalarWordsAndExactLiteralSpelling(string mode)
    {
        var p = TriadCompiler.Compile("""
            func main(a: [char]) -> void {
                print(a); print(a.count); return;
            }
            """).Validated;
        var image = Image(p, mode);
        string frozen = TernaryVmImageCodec.Serialize(image);
        Match(p, image, mode, "[]");
        Match(p, image, mode, JsonSerializer.Serialize(new[] { "A", "😀", "\0", "\n", "'", "\\", "\u0301", "\U0010ffff" }));
        Match(p, image, mode, "[\"é\",\"中\"]");
        Reject(image, mode, 14, ["[\"\"]"]);
        Reject(image, mode, 14, ["[\"e\\u0301\"]"]);
        Reject(image, mode, 16, ["[\"\\uD800\"]"]);
        Reject(image, mode, 16, ["[\"" + '\ud800' + "\"]"]);
        Reject(image, mode, 16, ["[65]"]);
        Assert.AreEqual(frozen, TernaryVmImageCodec.Serialize(image));
    }
    /// <summary>Verifies char copy index and default values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("bump")][DataRow("managed")][DataRow("owned")][DataRow("optimized")][DataRow("compact")][DataRow("packed")]
    public void CharCopyIndexAndDefaultValues(string mode)
    {
        var p = TirParser.ParseAndValidate("""
            func @f(%a: buf<char>) -> void {
            entry:
                %i: ti<12> = const 0
                %n: ti<12> = const 1
                %copy: buf<char> = mem.copy %a
                %c: char = mem.load %copy, %i
                %default: buf<char> = mem.alloc %n
                print %default
                mem.store %default, %i, %c
                print %default
                print %a
                print %c
                ret
            }
            """);
        Match(p, Image(p, mode), mode, "[\"😀\"]");
    }
    /// <summary>Verifies strings use independent arrays and retain loaded elements behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("compact")][DataRow("packed")]
    public void StringsUseIndependentArraysAndRetainLoadedElements(string mode)
    {
        var p = TriadCompiler.Compile("""
            func main(a: [string], b: [string], replacement: string) -> void {
                var local: [string] = a;
                let saved: string = local[0];
                local[0] = replacement;
                print(local); print(a); print(b); print(saved);
                print(saved + replacement); return;
            }
            """).Validated;
        var image = Image(p, mode);
        string frozen = TernaryVmImageCodec.Serialize(image);
        string a = JsonSerializer.Serialize(new[] { "old😀", "", "e\u0301", "\0\n\"\\" });
        // The interpreter CLI accepts raw scalar strings; the VM wire uses JSON quotes.
        using var expected = new StringWriter(CultureInfo.InvariantCulture);
        _ = new TirInterpreter().RunWithArguments(p, EntryArgumentText.Parse(p, [a, a, "世界"]), output: expected);
        var run = Run(image, mode, Wire(a, a, JsonSerializer.Serialize("世界")), out string printed, out var vm);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual(expected.ToString(), printed);
        CheckOwners(vm, mode);
        Assert.AreEqual(frozen, TernaryVmImageCodec.Serialize(image));

        // Direct TIR: a loaded child survives release of its parent, and a
        // self-assignment is safe even when the slot is the only other owner.
        var direct = TirParser.ParseAndValidate("""
            func @f(%a: buf<string>, %b: buf<string>) -> void {
            entry:
                %i: ti<12> = const 0
                %saved: string = mem.load %a, %i
                mem.store %a, %i, %saved
                %other: string = mem.load %b, %i
                mem.store %a, %i, %other
                print %a
                print %saved
                print %other
                ret
            }
            """);
        Match(direct, Image(direct, mode), mode, "[\"old\"]", "[\"new\"]");
    }
    /// <summary>Verifies empty and default string arrays and reference copies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("compact")][DataRow("packed")]
    public void EmptyAndDefaultStringArraysAndReferenceCopies(string mode)
    {
        var p = TirParser.ParseAndValidate("""
            func @f(%a: buf<string>) -> void {
            entry:
                %n: ti<12> = const 2
                %b: buf<string> = mem.alloc %n
                %i: ti<12> = const 1
                %s: string = mem.load %b, %i
                %copy: buf<string> = mem.copy %a
                mem.store %b, %i, %s
                print %b
                print %copy
                print %s
                ret
            }
            """);
        var image = Image(p, mode);
        Match(p, image, mode, "[]");
        Match(p, image, mode, "[\"\",\"😀\",\"a,b\",\"\\u0000\"]");
    }
    /// <summary>Verifies string input validation and partial allocation rollback behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("compact")][DataRow("packed")]
    public void StringInputValidationAndPartialAllocationRollback(string mode)
    {
        var p = TirParser.ParseAndValidate("func @f(%a: buf<string>, %b: buf<string>) -> void {entry: print %a ret}");
        var image = Image(p, mode);
        foreach (string bad in new[] { "null", "[null]", "[1]", "[true]", "[[\"x\"]]", "[\"x\",]", "[\"x\",\"\\uD800\"]", "[\"" + '\udc00' + "\"]" })
            Reject(image, mode, 16, ["[\"prior\"]", bad]);
        Reject(image, mode, 15, ["[]"]);
        Reject(image, mode, 17, ["[]", new string(' ', TernaryVmTypedEntry.MaxArrayTokenChars + 1)]);
        // Use the compact generation budget to deterministically fail after
        // allocating a parent and two children; no huge slow allocator loop.
        var vm = Reject(image, mode, 17, ["[\"first\"]", "[\"a\",\"b\",\"c\"]"], generations: 5);
        var heap = vm.ManagedHeapDiagnostics!.Value;
        Assert.AreEqual(5L, heap.Allocations);
        Assert.AreEqual(heap.Allocations, heap.Reclamations);
        Assert.AreEqual(0, heap.LiveWords);
        string impossible = "[\"" + new string('a', 13000) + "\"]";
        Reject(image, mode, 17, ["[]", impossible]);
    }
    /// <summary>Verifies pinned strings and shared children remain valid through copies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("compact")][DataRow("packed")]
    public void PinnedStringsAndSharedChildrenRemainValidThroughCopies(string mode)
    {
        var p = TirParser.ParseAndValidate("""
            func @f(%a: buf<string>) -> void {
            entry:
                %i: ti<12> = const 0
                %j: ti<12> = const 1
                %literal: string = text.const "pinned😀"
                mem.store %a, %i, %literal
                mem.store %a, %j, %literal
                %copy: buf<string> = mem.copy %a
                %saved: string = mem.load %copy, %i
                print %a
                print %copy
                print %saved
                ret
            }
            """);
        Match(p, Image(p, mode), mode, "[\"old\",\"other\"]");
    }
    /// <summary>Verifies string arrays require explicit compact buffer profile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StringArraysRequireExplicitCompactBufferProfile()
    {
        var p = TirParser.ParseAndValidate("func @f(%a: buf<string>) -> void {entry: print %a ret}");
        foreach (string mode in new[] { "bump", "managed", "owned", "optimized" })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Compile(p, mode)).Message, "UnsupportedEntryTarget");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p, compactBuffer: true));
    }
}
