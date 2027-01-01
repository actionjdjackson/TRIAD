using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains string array snapshot behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class StringArraySnapshotTests
{
    /// <summary>Verifies snapshot tir is fresh and eager oracle keeps its value behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void SnapshotTirIsFreshAndEagerOracleKeepsItsValue()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> ti<12> {
            entry:
                %one: ti<12> = const 1
                %zero: ti<12> = const 0
                %a: buf<string> = mem.alloc %one
                %s: string = text.const "ABC"
                mem.store %a,%zero,%s
                %b: buf<string> = mem.snapshot %a
                %empty: string = text.const ""
                mem.store %a,%zero,%empty
                %x: string = mem.load %b,%zero
                %n: ti<12> = text.count %x
                ret %n
            }
            """);
        var op = p.Program.Blocks.Values.SelectMany(b => b.Instructions).OfType<BufferSnapshotOp>().Single();
        var report = OwnershipAnalysis.Analyze(p);
        Assert.AreEqual(ReferenceOrigin.FreshAllocation, report.Values[op.Dest!].Origin);
        Assert.AreEqual(new BigInteger(3), new TirInterpreter().Run(p).Number);
        StringAssert.Contains(NativeAotBackend.EmitCSharp(p), "memory.Copy(");
        Assert.ThrowsExactly<NotSupportedException>(() => NativeRebel6Backend.Emit(p));
    }
    /// <summary>Verifies snapshot accepts supported primitive and string arrays and rejects mismatches behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SnapshotAcceptsSupportedPrimitiveAndStringArraysAndRejectsMismatches()
    {
        foreach (string type in new[] {
            "buf<ti<1>>", "buf<ti<27>>", "buf<trit>", "buf<bool>", "buf<char>",
            "buf<tf<18,9>>", "buf<tf<21,6>>", "buf<string>"
        })
        {
            string tir = $"func @f() -> void {{entry: %n: ti<12> = const 1 %a: {type} = mem.alloc %n %b: {type} = mem.snapshot %a ret}}";
            var program = TirParser.ParseAndValidate(tir);
            Assert.AreEqual(1, program.Program.Blocks.Values.SelectMany(b => b.Instructions).OfType<BufferSnapshotOp>().Count());
            Assert.AreEqual(new TirInterpreter().Run(program), TirValue.Void);
            StringAssert.Contains(NativeAotBackend.EmitCSharp(program), "memory.Copy(");
        }
        string mismatch = "func @f() -> void {entry: %n: ti<12> = const 1 %a: buf<ti<12>> = mem.alloc %n %b: buf<ti<13>> = mem.snapshot %a ret}";
        Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(
            () => TirParser.ParseAndValidate(mismatch)).Code);
    }
    /// <summary>Verifies iteration still captures an independent value behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IterationStillCapturesAnIndependentValue()
    {
        var p = TriadCompiler.CompileWithStringArrayIdentities("""
            func main() -> bool {
                var a: [string] = ["A", "B"];
                var b: [string] = a;
                var seen: bool = true;
                for item in a {
                    b[1] = "D";
                    seen = seen && item != "D";
                }
                return seen && a[1] == "D";
            }
            """).Validated;
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(p).Number);
    }
    /// <summary>Verifies source profile is opt in for primitive and string snapshots behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceProfileIsOptInForPrimitiveAndStringSnapshots()
    {
        Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile("""
            var a: [string] = ["A"];
            var b: [string] ~= a;
            return b[0] == "A";
            """));
        var primitiveSnapshot = TriadCompiler.CompileWithArrayIdentities(
            "var a: [ti<12>] = [1]; var b: [ti<12>] ~= a; return b[0] == 1;");
        Assert.IsTrue(primitiveSnapshot.TirText.Contains("mem.snapshot", StringComparison.Ordinal));
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(primitiveSnapshot.Validated).Number);
        foreach (string program in new[] {
            "var a: [string] = [\"A\"]; let b: [string] = a; b ~= a; return true;",
            "var a: [string] = [\"A\"]; a[0] ~= \"B\"; return true;",
        })
            Assert.ThrowsExactly<TriadException>(() => TriadCompiler.CompileWithStringArrayIdentities(program));
        var plain = TriadCompiler.Compile("""
            var a: [string] = ["A"];
            var b: [string] = a;
            b[0] = "B";
            return a[0] == "A";
            """);
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(plain.Validated).Number);
        Assert.IsFalse(plain.TirText.Contains("mem.snapshot", StringComparison.Ordinal));
    }
    /// <summary>Verifies nested store uses current identity only in opt in source profile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NestedStoreUsesCurrentIdentityOnlyInOptInSourceProfile()
    {
        const string source = """
            func main() -> bool {
                var a: [string] = ["A", "B"];
                a[0] = a.pop();
                return a[0] == "B";
            }
            """;
        var interpreter = new TirInterpreter();
        Assert.AreEqual(BigInteger.Zero, interpreter.Run(TriadCompiler.Compile(source).Validated).Number);
        Assert.AreEqual(BigInteger.Zero, interpreter.Run(TriadCompiler.CompileWithAdaptivePush(source).Validated).Number);
        Assert.AreEqual(BigInteger.One, interpreter.Run(TriadCompiler.CompileWithStringArrayIdentities(source).Validated).Number);
    }
}
