using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains string array explicit copy behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class StringArrayExplicitCopyTests
{
    /// <summary>Verifies explicit argument and return each copy once behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ExplicitArgumentAndReturnEachCopyOnce()
    {
        var p = TriadCompiler.Compile("""
            func duplicate(items: [string]) -> [string] { return items.deepCopy(); }
            func main() -> bool {
                let a: [string] = ["A"];
                return duplicate(a.copy())[0] == "A";
            }
            """).Validated;
        var ops = p.Program.Blocks.Values.SelectMany(b => b.Instructions).ToArray();
        Assert.AreEqual(2, ops.OfType<BufferCopyOp>().Count());
        Assert.AreEqual(1, ops.OfType<BufferDeepCopyOp>().Count());
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(p).Number);
    }
    /// <summary>Verifies explicit forms round trip once and produce fresh parents behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitFormsRoundTripOnceAndProduceFreshParents()
    {
        var c = TriadCompiler.Compile("""
            func main() -> bool {
                var a: [string] = ["A", ""];
                var b: [string] := a;
                var d: [string] ::= a;
                b = a.copy();
                d = a.deepCopy();
                b[0] = "B";
                d[0] = "D";
                return a[0] == "A" && b[0] == "B" && d[0] == "D";
            }
            """);
        var p = TirParser.ParseAndValidate(c.TirText);
        var ops = p.Program.Blocks.Values.SelectMany(b => b.Instructions).ToArray();
        Assert.AreEqual(3, ops.OfType<BufferCopyOp>().Count()); // Includes ordinary initialization.
        Assert.AreEqual(2, ops.OfType<BufferDeepCopyOp>().Count());
        var report = OwnershipAnalysis.Analyze(p);
        foreach (var op in ops.OfType<BufferDeepCopyOp>())
            Assert.AreEqual(ReferenceOrigin.FreshAllocation, report.Values[op.Dest!].Origin);
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(p).Number);
        StringAssert.Contains(NativeAotBackend.EmitCSharp(p), "memory.DeepCopy(");
        Assert.ThrowsExactly<NotSupportedException>(() => NativeRebel6Backend.Emit(p));
    }
    /// <summary>Verifies pop receiver runs once and typed empty is supported behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PopReceiverRunsOnceAndTypedEmptyIsSupported()
    {
        var p = TriadCompiler.Compile("""
            func main() -> bool {
                var a: [string] = ["A", "B", "C"];
                var b: [string] = [].deepCopy();
                b ::= a.pop(1);
                return a.count == 2 && b.count == 1 && b[0] == "C";
            }
            """).Validated;
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(p).Number);
    }
    /// <summary>Verifies deep copy preserves policy and repeated edges but separates equal children behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeepCopyPreservesPolicyAndRepeatedEdgesButSeparatesEqualChildren()
    {
        var memory = new MemoryState(18, 3);
        var a = memory.Allocate(TirType.Buffer(TirType.String), 4, 6, true);
        var cells = a.Buffer!.Cells;
        cells[0] = cells[2] = TirValue.FromText(TirType.String, "A😀");
        cells[1] = TextOperations.Copy(cells[0]);
        var shallow = memory.Copy(a).Buffer!;
        var deep = memory.DeepCopy(a).Buffer!;
        Assert.AreNotSame(a.Buffer, shallow);
        Assert.AreSame(cells[0].Text, shallow.Cells[0].Text);
        Assert.IsTrue(deep.FixedCapacity);
        Assert.AreEqual(4, deep.Length);
        Assert.HasCount(6, deep.Cells);
        Assert.AreEqual(cells[0].Text, deep.Cells[0].Text);
        Assert.AreNotSame(cells[0].Text, deep.Cells[0].Text);
        Assert.AreNotSame(deep.Cells[0].Text, deep.Cells[1].Text);
        Assert.AreSame(deep.Cells[0].Text, deep.Cells[2].Text);
        Assert.AreSame(string.Empty, deep.Cells[3].Text);
        Assert.ThrowsExactly<MemoryTrapException>(() => memory.DeepCopy(a));
    }
    /// <summary>Verifies deep operation rejects primitive or mismatched buffers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeepOperationRejectsPrimitiveOrMismatchedBuffers()
    {
        foreach (string result in new[] { "buf<ti<12>>", "buf<string>" })
            Assert.ThrowsExactly<TirValidationException>(() => TirParser.ParseAndValidate(
                "func @f() -> void {entry: %n: ti<12> = const 1 %a: buf<ti<12>> = mem.alloc %n " +
                $"%r: {result} = mem.deepcopy %a ret}}"));
    }
}
