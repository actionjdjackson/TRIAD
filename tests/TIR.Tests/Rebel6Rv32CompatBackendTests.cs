using System.Diagnostics;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class Rebel6Rv32CompatBackendTests
{
    private static ValidatedProgram Program(int width,BigInteger a,BigInteger b,string op)=>TirParser.ParseAndValidate($"func @f() -> ti<{width}> {{ entry: %a: ti<{width}> = const {a} %b: ti<{width}> = const {b} %r: ti<{width}> = {op} %a, %b ret %r }}");
    [TestMethod]
    public void SourceExamplesProduceIndependentReferenceResults()
    {
        foreach(var (op,expected) in new[]{("+",12),("-",2)})
        {
            var source=TriadCompiler.Compile($"func main() -> ti<12> {{ let a: ti<12> = 7; let b: ti<12> = 5; return a {op} b; }}");
            var artifact=Rebel6Rv32CompatBackend.Compile(source.Validated);
            Assert.AreEqual(expected,(int)artifact.ExpectedValue!.Value.Number);
            Assert.IsFalse(artifact.ExpectedOverflow);
            StringAssert.Contains(artifact.Assembly,op=="+"?"    add ":"    sub ");
            Assert.IsLessThan(artifact.Assembly.IndexOf("pass:",StringComparison.Ordinal),artifact.Assembly.IndexOf("fail:",StringComparison.Ordinal));
        }
    }
    [TestMethod]
    public void BoundsAndOverflowAgreeWithExactIntegerArithmetic()
    {
        foreach(int width in new[]{1,2,12,19})
        {
            var max=TirType.Ti(width).MaxValue;
            foreach(var a in new[]{-max,BigInteger.Zero,max})foreach(var b in new[]{-max,BigInteger.Zero,max})
            foreach(string op in new[]{"tadd.checked","tsub.checked"})
            {
                var expected=op=="tadd.checked"?a+b:a-b;
                var artifact=Rebel6Rv32CompatBackend.Compile(Program(width,a,b,op));
                bool expectedOverflow=expected < -max || expected > max;
                Assert.AreEqual(expectedOverflow,artifact.ExpectedOverflow);
                if(!artifact.ExpectedOverflow)Assert.AreEqual(expected,artifact.ExpectedValue!.Value.Number);
                StringAssert.Contains(artifact.Assembly,"bge");
            }
        }
    }
    [TestMethod]
    [DataRow("func @f() -> ti<20> { entry: %a: ti<20> = const 0 ret %a }")]
    [DataRow("func @f() -> ti<13> { entry: %a: ti<13> = const 2 %b: ti<13> = tmul.checked %a, %a ret %b }")]
    public void UnsupportedValidIrFailsExplicitly(string text)=>Assert.ThrowsExactly<NotSupportedException>(()=>Rebel6Rv32CompatBackend.Emit(TirParser.ParseAndValidate(text)));
    [TestMethod]
    public void RawIrIsValidatedAndRegisterCapacityIsBounded()
    {
        Assert.ThrowsExactly<TirValidationException>(()=>Rebel6Rv32CompatBackend.Emit(TirParser.Parse("func @f() -> ti<12> { entry: ret %missing }")));
        _=Rebel6Rv32CompatBackend.Emit(Rebel6CompatRegisterTests.Pressure(20));
        StringAssert.Contains(Rebel6Rv32CompatBackend.Emit(Rebel6CompatRegisterTests.Pressure(21)),"sw ");
    }
    [TestMethod]
    [TestCategory("Rebel6Simulator")]
    public void UnmodifiedSimulatorMatchesResultsAndExpectedTraps()
    {
        string? simulator=Environment.GetEnvironmentVariable("TRIAD_R2R_SIMULATOR");
        if(string.IsNullOrWhiteSpace(simulator))Assert.Inconclusive("Set TRIAD_R2R_SIMULATOR to Soppe's RV32IToREBEL executable.");
        string directory=Path.Combine(Path.GetTempPath(),"triad compat "+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try
        {
            int cases=0;
            Check(Rv32SpillTests.StackSmoke(),true);cases++;
            foreach(var (p,budget) in Rv32SpillTests.Cases())
            {
                string assembly=Rebel6Rv32CompatBackend.Emit(p,budget);
                assembly=assembly.Replace("main:\n","main:\n    addi a0, sp, 0\n");
                assembly=assembly.Insert(assembly.LastIndexOf("    li t4, ",StringComparison.Ordinal),"    bne sp, a0, fail\n");
                Check(assembly,true);cases++;
            }
            foreach(int width in new[]{1,2,12,19})
            {
                var max=TirType.Ti(width).MaxValue;
                foreach(var a in new[]{-max,BigInteger.Zero,max})foreach(var b in new[]{-max,BigInteger.Zero,max})
                foreach(string op in new[]{"tadd.checked","tsub.checked"})
                {
                    string assembly=Rebel6Rv32CompatBackend.Emit(Program(width,a,b,op));
                    Check(assembly,true);cases++;
                }
            }
            foreach(var (program,_) in Rebel6CompatControlFlowTests.Cases())
            {Check(Rebel6Rv32CompatBackend.Emit(program),true);cases++;}
            foreach(var (program,budget,_,_) in Rebel6CompatLoopTests.Cases())
            {Check(Rebel6Rv32CompatBackend.Emit(program,budget),true);cases++;}
            foreach(var (program,_) in Rebel6CompatRegisterTests.Cases())
            {Check(Rebel6Rv32CompatBackend.Emit(program),true);cases++;}
            foreach(var program in UnifiedRv32Tests.Cases())
            {Check(Rebel6Rv32CompatBackend.Emit(program),true);cases++;}
            // Corrupt only the oracle, proving the simulator's pass markers are meaningful.
            Check(Rebel6Rv32CompatBackend.Emit(Program(12,7,5,"tadd.checked")).Replace("li t5, 12","li t5, 11"),false);
            Console.WriteLine($"Passed {cases} RV32I/REBEL6 differential cases and rejected a corrupted oracle.");
            void Check(string assembly,bool pass)
            {
                string file=Path.Combine(directory,"case.s");File.WriteAllText(file,assembly);
                var info=new ProcessStartInfo(simulator!){WorkingDirectory=directory,RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false};info.ArgumentList.Add(file);
                using var process=Process.Start(info)!;var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
                if(!process.WaitForExit(15000)){process.Kill(true);Assert.Fail("Simulator timed out.");}
                string output=stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult();
                if(pass)
                {
                    Assert.AreEqual(0,process.ExitCode,output);StringAssert.Contains(output,"RV32I TEST PASSED");StringAssert.Contains(output,"REBEL-6 TEST PASSED");
                }
                else {Assert.AreNotEqual(0,process.ExitCode);StringAssert.Contains(output,"TEST FAILED");}
            }
        }
        finally {Directory.Delete(directory,true);}
    }
}
