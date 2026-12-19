using System.Numerics;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmGrowingPushCompilerTests
{
    [TestMethod]
    public void ExplicitCompilerPoliciesAgree()
    {
        const string source = "func main() -> ti<12> { var a: [ti<12>] = []; a.push(4); a.push(7); a.push(9);  return a[0] + a[1] + a[2]; }";
        foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
        {
            var compilation = TriadCompiler.CompileWithGrowingPush(source, policy);
            StringAssert.Contains(compilation.TirText, "mem.reserve");
            StringAssert.Contains(compilation.TirText, "mem.push.inplace");
            Assert.AreEqual(new BigInteger(20), new TirInterpreter().Run(compilation.Validated).Number);
            foreach (bool reclaim in new[] { false, true })
            {
                var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(compilation.Validated,
                    expandedV5: true, expandedStaticReclamation: reclaim).Image);
                Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
                Assert.AreEqual(20L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            }
        }
    }

    [TestMethod]
    public void OrdinaryCompilationRetainsLegacyLowering()
    {
        var compilation = TriadCompiler.Compile("func main() -> ti<12> { var a: [ti<12>] = [1]; a.push(2); return a[1]; }");
        StringAssert.Contains(compilation.TirText, "mem.concat");
        Assert.IsFalse(compilation.TirText.Contains("mem.reserve", StringComparison.Ordinal));
    }
    [TestMethod]
    public void AssignmentCopiesRemainIndependent()
    {
        CheckSemantics("var a: [ti<12>] = [1,2]; var b: [ti<12>] = a; a.push(3); b.push(9); return a[2] + b[2] * 10;", 93);
    }

    [TestMethod]
    public void AssignedPushResultRemainsIndependent()
    {
        CheckSemantics("var a: [ti<12>] = [1,2]; var b: [ti<12>] = a.push(3); a.push(4); b.push(9); return a[3] + b[3] * 10;", 94);
    }

    [TestMethod]
    public void RepeatedGrowthPreservesIndependentSnapshots()
    {
        CheckSemantics("var a: [ti<12>] = []; a.push(1); a.push(2); var b: [ti<12>] = a; a.push(3); a.push(4); a.push(5); b.push(8); return a[4] + b[2] * 10 + b[0];", 86);
    }

    [TestMethod]
    public void PushArgumentReadsReceiverBeforeMutation()
    {
        CheckSemantics("var a: [ti<12>] = [2,3]; a.push(a[0] + a[1]); a.push(a[2] + a[0]); return a[2] * 10 + a[3];", 57);
    }

    [TestMethod]
    public void PushInsideLoopPreservesControlFlow()
    {
        CheckSemantics("var a: [ti<12>] = []; var i: ti<12> = 0; while (i < 5) { a.push(i + 1); i = i + 1; } return a[0] + a[4] * 10;", 51);
    }

    [TestMethod]
    public void PushInsideConditionalPreservesSelectedBranch()
    {
        CheckSemantics("var a: [ti<12>] = [1]; var n: ti<12> = 2; if (n > 1) { a.push(7); } else { a.push(9); } a.push(4); return a[1] * 10 + a[2];", 74);
    }

    private static void CheckSemantics(string body, long expected)
    {
        string source = $"func main() -> ti<12> {{ {body} }}";
        var ordinary = TriadCompiler.Compile(source);
        Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(ordinary.Validated).Number);
        foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
        {
            var compilation = TriadCompiler.CompileWithGrowingPush(source, policy);
            Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(compilation.Validated).Number);
            foreach (bool reclaim in new[] { false, true })
            {
                var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(compilation.Validated,
                    expandedV5: true, expandedStaticReclamation: reclaim).Image);
                Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100000));
                Assert.AreEqual(expected, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            }
        }
    }
}
