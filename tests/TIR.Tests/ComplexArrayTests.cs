using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains complex array behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ComplexArrayTests
{
    /// <summary>Verifies source cases behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static IEnumerable<(string Name, Compilation Compilation)> SourceCases() =>
        Triad.Verification.ComplexArraySourceCases.All();
    /// <summary>Verifies source array operations and copy boundaries both formats behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceArrayOperationsAndCopyBoundariesBothFormats()
    {
        foreach (var (name, compilation) in SourceCases())
        {
            Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(compilation.Validated).Number, name);
            Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(TirParser.ParseAndValidate(compilation.TirText)).Number, name);
            Assert.IsTrue(NativeAotBackend.RequiresNativeAot(compilation.Validated), name);
        }
    }
    /// <summary>Verifies operations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static ValidatedProgram Operations(string type)
    {
        string component = type == "complex" ? "tf<18,9>" : "tf<21,6>";
        return TirParser.ParseAndValidate($$"""
            func @f() -> {{type}} {
            entry:
                %zero: ti<27> = const 0
                %one: ti<27> = const 1
                %two: ti<27> = const 2
                %three: ti<27> = const 3
                %a: buf<{{type}}> = mem.alloc.capacity %one, %two
                %initial: {{type}} = mem.load %a, %zero
                print %initial
                %r: {{component}} = fconst 3, 1, evenrank
                %i: {{component}} = fconst -4, 1, evenrank
                %pair: {{type}} = cx.make %r, %i
                mem.store %a, %zero, %pair
                %snapshot: buf<{{type}}> = mem.snapshot %a
                %copy: buf<{{type}}> = mem.copy %a
                mem.push.inplace %a, %initial
                mem.reserve %a, %three
                mem.push.adaptive %a, %pair
                mem.push.adaptive %a, %pair
                %cap: ti<27> = mem.capacity %a
                print %cap
                mem.push.many %a, %a, -1
                %suffix: buf<{{type}}> = mem.pop.many %a, %three
                %last: {{type}} = mem.pop %a
                print %last
                %slice: buf<{{type}}> = mem.slice %suffix, %zero, %two
                %combined: buf<{{type}}> = mem.concat %copy, %slice
                %length: ti<27> = mem.len %combined
                print %length
                %saved: {{type}} = mem.load %snapshot, %zero
                print %saved
                %out: {{type}} = mem.load %combined, %one
                ret %out
            }
            """);
    }
    /// <summary>Verifies raw tir exercises every buffer operation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    
    [DataRow("complex")]
    [DataRow("complexp")]
    [TestMethod]
    public void RawTirExercisesEveryBufferOperation(string type)
    {
        var p = Operations(type);
        using var output = new StringWriter();
        var result = new TirInterpreter().Run(p, output: output);
        Assert.AreEqual("0 + 0i\n9\n3 - 4i\n3\n3 - 4i\n", output.ToString().ReplaceLineEndings("\n"));
        Assert.AreEqual("0 + 0i", result.DisplayValue());
        // The same program must select generated C#, not direct C lowering.
        var generated = NativeAotBackend.EmitCSharp(p);
        StringAssert.Contains(generated, "memory.Copy(");
        StringAssert.Contains(generated, "memory.PushMany(");
        StringAssert.Contains(generated, "memory.PopMany(");
    }
    /// <summary>Verifies zero initialization and exact instruction and cell budgets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    
    [DataRow("complex")]
    [DataRow("complexp")]
    [TestMethod]
    public void ZeroInitializationAndExactInstructionAndCellBudgets(string type)
    {
        var p = TirParser.ParseAndValidate($$"""
            func @zero() -> {{type}} {
            entry: %n: ti<12> = const 1
                %z: ti<12> = const 0
                %a: buf<{{type}}> = mem.alloc %n
                %v: {{type}} = mem.load %a, %z
                ret %v
            }
            """);
        var result = new TirInterpreter().Run(p, maxInstructions: 5, maxCells: 1, maxAllocations: 1);
        var pair = result.Complex!;
        Assert.AreEqual(FloatKind.Finite, pair.Real.Kind);
        Assert.AreEqual(BigInteger.Zero, pair.Real.Significand);
        Assert.AreEqual(pair.Format.Emin, pair.Real.Exponent);
        Assert.AreEqual(pair.Real, pair.Imaginary);
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => new TirInterpreter().Run(p, maxInstructions: 4));
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p, maxCells: 0)).Code);
    }
    /// <summary>Verifies fixed capacity and bounds and resource traps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    
    [DataRow("complex")]
    [DataRow("complexp")]
    [TestMethod]
    public void FixedCapacityAndBoundsAndResourceTraps(string type)
    {
        string setup = $$"""
            %zero: ti<27> = const 0
            %one: ti<27> = const 1
            %two: ti<27> = const 2
            %a: buf<{{type}}> = mem.alloc.fixed %one, %two
            %v: {{type}} = mem.load %a, %zero
            """;
        foreach (var (body, code) in new[]
        {
            ($"mem.reserve %a, %two mem.push.inplace %a, %v mem.push.inplace %a, %v", "IndexOutOfBounds"),
            ($"mem.push.inplace %a, %v mem.push.adaptive %a, %v", "IndexOutOfBounds"),
            ($"mem.push.inplace %a, %v mem.push.many %a, %a, -1", "IndexOutOfBounds"),
            ($"%r: buf<{type}> = mem.pop.many %a, %two", "IndexOutOfBounds"),
            ($"%r: {type} = mem.load %a, %two", "IndexOutOfBounds")
        })
        {
            var p = TirParser.ParseAndValidate($"func @f() -> void {{ entry: {setup} {body} ret }}");
            Assert.AreEqual(code, Assert.ThrowsExactly<MemoryTrapException>(() => new TirInterpreter().Run(p)).Code, body);
        }
        var snapshot = TirParser.ParseAndValidate($"func @f() -> void {{ entry: {setup} %s: buf<{type}> = mem.snapshot %a ret }}");
        Assert.AreEqual(TirValue.Void, new TirInterpreter().Run(snapshot, maxCells: 4, maxAllocations: 2));
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(() =>
            new TirInterpreter().Run(snapshot, maxCells: 3)).Code);
    }
    /// <summary>Verifies type checks entry boundary and unsupported targets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TypeChecksEntryBoundaryAndUnsupportedTargets()
    {
        const string p = """
            func @f() -> void { entry:
                %n: ti<12> = const 1
                %z: ti<12> = const 0
                %a: buf<complex> = mem.alloc %n
                %b: buf<complexp> = mem.alloc %n
                %v: complex = mem.load %a, %z
            """;
        foreach (string op in new[] {
            "mem.store %b, %z, %v", "mem.push.adaptive %b, %v",
            "mem.push.inplace %b, %v", "mem.push.many %a, %b, -1",
            "%r: complexp = mem.pop %a", "%r: buf<complexp> = mem.pop.many %a, %n",
            "%r: buf<complexp> = mem.snapshot %a", "%r: buf<complexp> = mem.copy %a",
            "%r: buf<complex> = mem.concat %a, %b"
        })
            Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(
                () => TirParser.ParseAndValidate(p + "\n" + op + " ret }")).Code, op);

        Assert.AreEqual("UnsupportedEntryType", Assert.ThrowsExactly<TirValidationException>(
            () => TirParser.ParseAndValidate("func @f(%a: buf<complex>) -> void { entry: ret }")).Code);
        Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile("func main(a: [complex]) -> void { return; }"));
        Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile("var a: [[complex]] = []"));
        Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile("let a = [1i]"));
        Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile("let a: [complex] = [1i]; a[0] = 2i"));
        Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile("var a: [complex] = [1i]; var b: [complex] ~= a;"));
        // No arithmetic or loads: a complex buffer type alone must trigger
        // the NativeAOT route and reject unsupported direct compilation.
        var program = TirParser.ParseAndValidate("func @f() -> ti<12> { entry: %n: ti<12> = const 1 %a: buf<complex> = mem.alloc %n ret %n }");
        Assert.IsTrue(NativeAotBackend.RequiresNativeAot(program));
        Assert.ThrowsExactly<NotSupportedException>(() => MacOSArm64Backend.EmitC(program));
        Assert.ThrowsExactly<NotSupportedException>(() => NativeRebel6Backend.Emit(program));
        Assert.ThrowsExactly<NotSupportedException>(() => R2RBackend.Emit(program));
    }
}
