using Triad.TernaryVm;
using Triad.Tir.Text;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmAdaptivePushTargetTests
{
    [TestMethod]
    public void VmCompilationRejectsAdaptivePushWithoutOptIn()
    {
        var p = TirParser.ParseAndValidate("func @f() -> ti<27> { entry: %n: ti<27> = const 1 " +
            "%a: buf<ti<27>> = mem.alloc %n mem.push.adaptive %a,%n ret %n }");
        foreach (bool expanded in new[] { false, true })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(
                () => TernaryVmBackend.Compile(p, expandedV5: expanded)).Message, "mem.push.adaptive");
    }
}
