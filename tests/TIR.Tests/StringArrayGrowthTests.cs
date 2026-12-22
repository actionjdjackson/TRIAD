using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class StringArrayGrowthTests
{
    private const string Setup = """
        %z: ti<27> = const 0
        %one: ti<27> = const 1
        %s: string = text.const "A😀"
        %a: buf<string> = mem.alloc.capacity %z,%one
        """;

    private static ValidatedProgram Parse(string result, string body) =>
        TirParser.ParseAndValidate($"func @f() -> {result} {{entry: {body}}}");

    [TestMethod]
    public void TypedEffectsAndTransferredPopOrigin()
    {
        var p = Parse("string", Setup + """
             mem.reserve %a,%one
             mem.push.inplace %a,%s
             mem.push.adaptive %a,%s
             %p: string = mem.pop %a
             ret %p
            """);
        Assert.AreEqual("A😀", new TirInterpreter().Run(p).Text);
        var report = OwnershipAnalysis.Analyze(p);
        Assert.AreEqual(TirType.String, report.Values["%p"].ReferenceType);
        Assert.AreEqual(ReferenceOrigin.TransferredReference, report.Values["%p"].Origin);
        Assert.IsTrue(report.Values["%p"].IsReference);
        Assert.IsFalse(report.AliasInputs.ContainsKey("%p"));
        var pop = p.Program.Blocks.Values.Single().Instructions.OfType<PopOp>().Single();
        CollectionAssert.AreEqual(new[] { "%a" }, OwnershipAnalysis.Uses(pop).ToArray());
        Assert.IsNull(ProtectedArrayLifetimeAnalysis.Analyze(p)["%a"].ReleaseAfterInstruction);
        var scalar = Parse("ti<27>", """
            %one: ti<27> = const 1
            %a: buf<ti<27>> = mem.alloc %one
            %p: ti<27> = mem.pop %a
            ret %p
            """);
        Assert.AreEqual(ReferenceOrigin.Scalar, OwnershipAnalysis.Analyze(scalar).Values["%p"].Origin);
    }

    [TestMethod]
    public void WrongTypesStillReject()
    {
        foreach (string effect in new[] { "mem.reserve %a,%s", "mem.push.inplace %a,%one",
            "mem.push.adaptive %a,%one", "%r: char = mem.pop %a",
            "%r: buf<string> = mem.slice %a,%s,%one",
            "%r: buf<string> = mem.concat %a,%s" })
            Assert.AreEqual("TypeMismatch", Assert.ThrowsExactly<TirValidationException>(
                () => Parse("ti<27>", Setup + " " + effect + " ret %one")).Code);
    }

    [TestMethod]
    public void AdaptiveCellBudgetSelectsFirstFeasibleCandidate()
    {
        var p = Parse("ti<27>", """
            %n: ti<27> = const 5
            %a: buf<string> = mem.alloc %n
            %s: string = text.const "😀"
            mem.push.adaptive %a,%s
            %capacity: ti<27> = mem.capacity %a
            ret %capacity
            """);
        foreach (var (budget, expected) in new[] { (20, 15), (15, 10), (13, 8) })
            Assert.AreEqual((long)expected, (long)new TirInterpreter().Run(p, maxCells: budget, maxAllocations: 1).Number);
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p, maxCells: 12)).Code);
    }

    [TestMethod]
    public void FailedGrowthPreservesHostStorageAndPayload()
    {
        var memory = new MemoryState(12, 2);
        var a = memory.Allocate(TirType.Buffer(TirType.String), 5);
        var buffer = a.Buffer!;
        var before = buffer.Cells;
        before[4] = TirValue.FromText(TirType.String, "😀");
        Assert.AreEqual("MemoryLimitExceeded", Assert.ThrowsExactly<MemoryTrapException>(
            () => TirInterpreter.PushAdaptive(memory, a, TirValue.FromText(TirType.String, "new"))).Code);
        Assert.AreSame(before, buffer.Cells);
        Assert.AreEqual(5, buffer.Length);
        Assert.AreEqual("😀", before[4].Text);
        memory.Allocate(TirType.Buffer(TirType.String), 7);
    }

    [TestMethod]
    public void PopClearsInactiveHostStringCellWithoutChangingCapacity()
    {
        var buffer = new RuntimeBuffer(TirType.String, 0, 2, true);
        buffer.PushInPlace(TirValue.FromText(TirType.String, "😀"));
        Assert.AreEqual("😀", buffer.Pop().Text);
        Assert.AreEqual(0, buffer.Length);
        Assert.HasCount(2, buffer.Cells);
        Assert.AreEqual(string.Empty, buffer.Cells[0].Text);
        Assert.IsTrue(buffer.FixedCapacity);
        buffer.PushInPlace(TirValue.FromText(TirType.String, ""));
        Assert.AreEqual(string.Empty, buffer.Pop().Text);
    }

    [TestMethod]
    public void UnsupportedTargetsRejectNewlyAdmittedMutations()
    {
        foreach (string effect in new[] { "mem.reserve %a,%one", "mem.push.inplace %a,%s",
            "mem.push.adaptive %a,%s", "mem.push.inplace %a,%s %p: string = mem.pop %a" })
        {
            var p = Parse("ti<27>", Setup + " " + effect + " ret %one");
            foreach (var emit in new Func<string>[] { () => NativeAotBackend.EmitCSharp(p),
                () => MacOSArm64Backend.EmitC(p), () => R2RBackend.Emit(p),
                () => Rebel6Rv32CompatBackend.Emit(p), () => NativeRebel6Backend.Emit(p) })
                Assert.ThrowsExactly<NotSupportedException>(() => emit());
        }
    }
}
