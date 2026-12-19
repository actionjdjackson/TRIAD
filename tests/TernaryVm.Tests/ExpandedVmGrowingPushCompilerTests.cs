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
}
