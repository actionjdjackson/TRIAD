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
    public void MemoryOracleUsesTargetBudgetsAndMapsMemoryTraps()
    {
        static ValidatedProgram P(string body,string type="ti<12>")=>
            TirParser.ParseAndValidate($"func @f() -> {type} {{ entry: {body} }}");
        var value=Rebel6Rv32CompatBackend.Compile(P("""
            %n: ti<12> = const 1 %i: ti<12> = const 0
            %v: ti<12> = const 42 %b: buf<ti<12>> = mem.alloc %n
            mem.store %b, %i, %v %r: ti<12> = mem.load %b, %i ret %r
            """));
        Assert.AreEqual(0,value.ExpectedStatus);
        Assert.AreEqual(new BigInteger(42),value.ExpectedValue!.Value.Number);
        var limited=Rebel6Rv32CompatBackend.Compile(P(
            "%n: ti<12> = const 1 %b: buf<trit> = mem.alloc %n %r: ti<12> = const 0 ret %r"),maxCells:0);
        Assert.AreEqual(9,limited.ExpectedStatus);
        var negative=Rebel6Rv32CompatBackend.Compile(P(
            "%n: ti<12> = const -1 %b: buf<trit> = mem.alloc %n %r: ti<12> = const 0 ret %r"));
        Assert.AreEqual(8,negative.ExpectedStatus);
        var bounds=Rebel6Rv32CompatBackend.Compile(P(
            "%n: ti<12> = const 0 %i: ti<12> = const 0 %b: buf<trit> = mem.alloc %n %r: trit = mem.load %b, %i ret %r","trit"));
        Assert.AreEqual(10,bounds.ExpectedStatus);
        var negativeIndex=Rebel6Rv32CompatBackend.Compile(P(
            "%n: ti<12> = const 1 %i: ti<12> = const -1 %b: buf<trit> = mem.alloc %n %r: trit = mem.load %b, %i ret %r","trit"));
        Assert.AreEqual(10,negativeIndex.ExpectedStatus);
        var overflow=Rebel6Rv32CompatBackend.Compile(P(
            "%n: ti<12> = const 3 %b: buf<trit> = mem.alloc %n %r: ti<1> = mem.len %b ret %r","ti<1>"));
        Assert.AreEqual(1,overflow.ExpectedStatus);
    }

    [TestMethod]
    public void MemoryInstructionsRetainOneStepTrapPrecedence()
    {
        var p=TirParser.ParseAndValidate("""
            func @f() -> ti<12> {
              entry:
                %n: ti<12> = const -1
                %b: buf<trit> = mem.alloc %n
                %r: ti<12> = const 0
                ret %r
            }
            """);
        var artifact=Rebel6Rv32CompatBackend.Compile(p,maxInstructions:1);
        Assert.AreEqual(2,artifact.ExpectedStatus);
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
            foreach(var (program,cells,allocations) in MemoryCases())
            {
                string assembly=Rebel6Rv32CompatBackend.Emit(program,maxCells:cells,maxAllocations:allocations);
                CheckMemory(assembly,true);cases++;
            }
            CheckMemory(Rebel6Rv32CompatBackend.Emit(TirValidator.Validate(R2RBackendTests.BufferPressureProgram())),true);cases++;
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
            void CheckMemory(string assembly,bool pass)
            {
                assembly=assembly.Replace("main:\n","main:\n    addi a0, sp, 0\n");
                int check=assembly.LastIndexOf("    li t4, ",StringComparison.Ordinal);
                Assert.IsGreaterThanOrEqualTo(0,check,"Memory oracle marker is missing.");
                assembly=assembly.Insert(check,"    bne sp, a0, fail\n");
                Check(assembly,pass);
            }
        }
        finally {Directory.Delete(directory,true);}
    }

    private static IEnumerable<(ValidatedProgram Program,long Cells,long Allocations)> MemoryCases()
    {
        static ValidatedProgram P(string body,string type="ti<12>")=>
            TirParser.ParseAndValidate($"func @f() -> {type} {{ entry: {body} }}");
        yield return (P("%n: ti<12> = const 1 %i: ti<12> = const 0 %v: ti<12> = const 42 %c: trit = const 0 %b: buf<ti<12>> = mem.alloc %n mem.store %b, %i, %v %alias: buf<ti<12>> = tselect3 %c, %b, %b, %b %r: ti<12> = mem.load %alias, %i ret %r"),6_384,10_000);
        yield return (P("%n: ti<12> = const 0 %b: buf<trit> = mem.alloc %n %r: ti<12> = mem.len %b ret %r"),6_384,10_000);
        yield return (P("%n: ti<12> = const 1 %b: buf<trit> = mem.alloc %n %r: trit = mem.load %b, %n ret %r","trit"),6_384,10_000);
        yield return (P("%n: ti<12> = const -1 %b: buf<trit> = mem.alloc %n %r: trit = const 0 ret %r","trit"),0,0);
        yield return (P("%n: ti<12> = const 1 %b: buf<trit> = mem.alloc %n %r: ti<12> = const 0 ret %r"),0,10_000);
        yield return (P("%n: ti<12> = const 0 %b: buf<trit> = mem.alloc %n %r: ti<12> = const 0 ret %r"),0,0);
        yield return (P("%n: ti<12> = const 3 %b: buf<trit> = mem.alloc %n %r: ti<1> = mem.len %b ret %r","ti<1>"),6_384,10_000);
        yield return (P("%n: ti<12> = const 1 %i: ti<12> = const 0 %v: ti<12> = const 17 %b: buf<ti<12>> = mem.alloc %n mem.store %b, %i, %v %other: buf<ti<12>> = mem.alloc %n %r: ti<12> = mem.load %b, %i ret %r"),6_384,10_000);
        yield return (P("%n: ti<12> = const 1 %i: ti<12> = const -1 %b: buf<trit> = mem.alloc %n %r: trit = mem.load %b, %i ret %r","trit"),6_384,10_000);
        yield return (TirParser.ParseAndValidate("""
            func @f() -> ti<12> {
              entry:
                %zero: ti<12> = const 0
                %one: ti<12> = const 1
                %two: ti<12> = const 2
                %initial: buf<trit> = mem.alloc %one
                br loop(%zero, %initial)
              loop(%i: ti<12>, %previous: buf<trit>):
                %fresh: buf<trit> = mem.alloc %one
                %before: trit = mem.load %previous, %zero
                %next: ti<12> = tadd.checked %i, %one
                %condition: trit = tcmp3 %next, %two
                switch3 %condition, loop(%next, %fresh), exit, exit
              exit:
                %result: ti<12> = const 0
                ret %result
            }
            """),3,3);
        yield return (TirParser.ParseAndValidate("""
            func @f() -> ti<12> {
              entry:
                %n: ti<12> = const 1
                %i: ti<12> = const 0
                %v: ti<12> = const 42
                %b: buf<ti<12>> = mem.alloc %n
                br update(%b)
              update(%parameter: buf<ti<12>>):
                mem.store %parameter, %i, %v
                %result: ti<12> = mem.load %b, %i
                ret %result
            }
            """),6_384,10_000);
    }
}
