using Triad.TernaryVm;
using Triad.Tir.Text;

namespace TernaryVm.Tests;

[TestClass]
public sealed class EntryArgumentBackendTests
{
    [TestMethod]
    [DataRow("trit")][DataRow("bool")][DataRow("ti<2>")][DataRow("tf<21,6>")][DataRow("char")][DataRow("string")]
    public void VmRejectsRuntimeEntryBeforeEmission(string type)
    {
        var program=TirParser.ParseAndValidate($"func @f(%x: {type}) -> {type} {{entry: ret %x}}");
        var error=Assert.ThrowsExactly<NotSupportedException>(()=>TernaryVmBackend.Compile(program));
        StringAssert.Contains(error.Message,"UnsupportedEntryTarget");
    }
}
