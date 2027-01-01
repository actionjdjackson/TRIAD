using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm cli behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmCliTests
{
    /// <summary>Verifies compile and run source and reject incomplete options without overwriting output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void CompileAndRunSourceAndRejectIncompleteOptionsWithoutOverwritingOutput()
    {
        string dir = Path.Combine(Path.GetTempPath(),"triad-vm-cli-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string source = Path.Combine(dir,"main.triad"), image = Path.Combine(dir,"main.tvm");
            File.WriteAllText(source,"func main() -> ti<12> { var n: ti<12> = 3; var s: ti<12> = 0; while n > 0 { s += n; n--; } return s; }");
            Assert.AreEqual(0,TernaryVmCli.MainEntry(["compile",source,"-o",image,"--tir-max-steps","1000"]));
            var result = new TernaryVmMachine(TernaryVmImageCodec.Parse(File.ReadAllText(image))).Run(10000);
            Assert.AreEqual(TernaryVmStopReason.Halted,result.StopReason);
            Assert.AreEqual(0,TernaryVmCli.MainEntry(["run",image,"--max-steps","10000"]));
            foreach (var arguments in new string[][] {
                ["run",image,"--max-steps"], ["run",image,"--unknown"],
                ["run",image,"--max-steps","0"], ["run",image,"--max-steps","x"],
                ["run",image,"--unknown","2"], ["compile",source,"-o",image,"--tir-max-steps"],
                ["compile",source,"-o",image,"--tir-max-steps","0"],
                ["compile",source,"-o",source]
            }) Assert.AreEqual(2,TernaryVmCli.MainEntry(arguments));

            string original = File.ReadAllText(image);
            File.WriteAllText(source,"func main() -> ti<28> { return 0; }");
            Assert.AreEqual(2,TernaryVmCli.MainEntry(["compile",source,"-o",image]));
            Assert.AreEqual(original,File.ReadAllText(image));
            string tir = Path.Combine(dir,"main.tir");
            File.WriteAllText(tir,"func @f() -> ti<2> { entry: %r: ti<2> = const 3 ret %r }");
            Assert.AreEqual(0,TernaryVmCli.MainEntry(["compile",tir,"-o",image]));
            Assert.AreEqual(1,TernaryVmCli.MainEntry(["run",image,"--max-steps","1"]));
            File.WriteAllText(tir,"not TIR");
            Assert.AreEqual(2,TernaryVmCli.MainEntry(["compile",tir,"-o",image]));
        }
        finally { Directory.Delete(dir,true); }
    }
}
