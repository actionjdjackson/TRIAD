using Triad.TernaryVm;
using Triad.Tir.Text;

namespace TernaryVm.Tests;

[TestClass]
public sealed class EntryArgumentBackendTests
{
    [TestMethod]
    [DataRow("trit")][DataRow("bool")][DataRow("ti<2>")][DataRow("tf<21,6>")][DataRow("char")][DataRow("string")]
    [DataRow("buf<trit>")][DataRow("buf<tf<18,9>>")][DataRow("buf<string>")]
    public void VmRejectsRuntimeEntryBeforeEmission(string type)
    {
        var program=TirParser.ParseAndValidate(type.StartsWith("buf<", StringComparison.Ordinal)
            ? $"func @f(%x: {type}) -> void {{entry: ret}}"
            : $"func @f(%x: {type}) -> {type} {{entry: ret %x}}");
        var error=Assert.ThrowsExactly<NotSupportedException>(()=>TernaryVmBackend.Compile(program));
        StringAssert.Contains(error.Message,"UnsupportedEntryTarget");
    }
}
