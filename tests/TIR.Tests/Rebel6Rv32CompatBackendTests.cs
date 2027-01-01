using System.Diagnostics;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains rebel6 rv32 compat backend behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class Rebel6Rv32CompatBackendTests
{
    /// <summary>Verifies program behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Program(int width,BigInteger a,BigInteger b,string op)=>TirParser.ParseAndValidate($"func @f() -> ti<{width}> {{ entry: %a: ti<{width}> = const {a} %b: ti<{width}> = const {b} %r: ti<{width}> = {op} %a, %b ret %r }}");
    /// <summary>Verifies source examples produce independent reference results behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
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
    /// <summary>Verifies bounds and overflow agree with exact integer arithmetic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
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
    /// <summary>Verifies unsupported valid ir fails explicitly behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("func @f() -> ti<20> { entry: %a: ti<20> = const 0 ret %a }")]
    [DataRow("func @f() -> ti<13> { entry: %a: ti<13> = const 2 %b: ti<13> = tmul.checked %a, %a ret %b }")]
    public void UnsupportedValidIrFailsExplicitly(string text)=>Assert.ThrowsExactly<NotSupportedException>(()=>Rebel6Rv32CompatBackend.Emit(TirParser.ParseAndValidate(text)));
    /// <summary>Verifies raw ir is validated and register capacity is bounded behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void RawIrIsValidatedAndRegisterCapacityIsBounded()
    {
        Assert.ThrowsExactly<TirValidationException>(()=>Rebel6Rv32CompatBackend.Emit(TirParser.Parse("func @f() -> ti<12> { entry: ret %missing }")));
        _=Rebel6Rv32CompatBackend.Emit(Rebel6CompatRegisterTests.Pressure(20));
        StringAssert.Contains(Rebel6Rv32CompatBackend.Emit(Rebel6CompatRegisterTests.Pressure(21)),"sw ");
    }
    /// <summary>Verifies memory oracle uses target budgets and maps memory traps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MemoryOracleUsesTargetBudgetsAndMapsMemoryTraps()
    {
        // Executes a local helper step used by the surrounding test scenario.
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
    /// <summary>Verifies memory instructions retain one step trap precedence behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
    /// <summary>Verifies source array lowering preserves copies wide indices and traps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void SourceArrayLoweringPreservesCopiesWideIndicesAndTraps()
    {
        foreach(var testCase in SourceArrayCases())
        {
            var artifact=Rebel6Rv32CompatBackend.Compile(testCase.Program,maxCells:testCase.Cells,maxAllocations:testCase.Allocations);
            int actualStatus=artifact.ExpectedStatus;
            BigInteger? actualValue=artifact.ExpectedValue?.Number;
            Assert.AreEqual(testCase.Status,actualStatus);
            Assert.AreEqual(testCase.Value,actualValue);
        }
        var floatArrays=TriadCompiler.Compile("""
            func main() -> ti<12> {
                let values: [tf<18,9>] = [1.0];
                return 0;
            }
            """).Validated;
        Assert.ThrowsExactly<NotSupportedException>(()=>Rebel6Rv32CompatBackend.Emit(floatArrays));
        var widerIndex=TriadCompiler.Compile("""
            func main() -> ti<12> {
                let values: [ti<12>] = [1];
                let index: ti<41> = 0;
                return values[index];
            }
            """).Validated;
        Assert.ThrowsExactly<NotSupportedException>(()=>Rebel6Rv32CompatBackend.Emit(widerIndex));
    }
    /// <summary>Verifies unmodified simulator matches results and expected traps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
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
            foreach(var testCase in SourceArrayCases())
            {
                string assembly=Rebel6Rv32CompatBackend.Emit(testCase.Program,maxCells:testCase.Cells,maxAllocations:testCase.Allocations);
                CheckMemory(assembly,true);cases++;
            }
            CheckMemory(Rebel6Rv32CompatBackend.Emit(TirValidator.Validate(R2RBackendTests.BufferPressureProgram())),true);cases++;
            // Corrupt only the oracle, proving the simulator's pass markers are meaningful.
            Check(Rebel6Rv32CompatBackend.Emit(Program(12,7,5,"tadd.checked")).Replace("li t5, 12","li t5, 11"),false);
            Console.WriteLine($"Passed {cases} RV32I/REBEL6 differential cases and rejected a corrupted oracle.");
            // Executes a local helper step used by the surrounding test scenario.
                        void Check(string assembly,bool pass)
            {
                string file=Path.Combine(directory,"case.s");File.WriteAllText(file,assembly);
                var info=new ProcessStartInfo(simulator!){WorkingDirectory=directory,RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false};info.ArgumentList.Add(file);
                using var process=Process.Start(info)!;var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
                if(!process.WaitForExit(15000)){process.Kill(true);Assert.Fail("Simulator timed out.");}
                string output=stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult();
                if(pass)
                {
                    Assert.AreEqual(0,process.ExitCode,$"Differential case {cases}:\n{output}");StringAssert.Contains(output,"RV32I TEST PASSED");StringAssert.Contains(output,"REBEL-6 TEST PASSED");
                }
                else {Assert.AreNotEqual(0,process.ExitCode);StringAssert.Contains(output,"TEST FAILED");}
            }
            // Executes a local helper step used by the surrounding test scenario.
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
    /// <summary>Verifies memory cases behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static IEnumerable<(ValidatedProgram Program,long Cells,long Allocations)> MemoryCases()
    {
        // Executes a local helper step used by the surrounding test scenario.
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
    /// <summary>Contains source array case behavior and validates the documented test or verification contract.</summary>
    /// <param name="Program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="Value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="Status">The status the scenario value supplied by this test or contract helper.</param>
    /// <param name="Cells">The cells the scenario value supplied by this test or contract helper.</param>
    /// <param name="Allocations">The allocations the scenario value supplied by this test or contract helper.</param>
        private sealed record SourceArrayCase(ValidatedProgram Program,BigInteger? Value,int Status,long Cells=6_384,long Allocations=10_000);
    /// <summary>Verifies source array cases behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static IEnumerable<SourceArrayCase> SourceArrayCases()
    {
        // Executes a local helper step used by the surrounding test scenario.
                static ValidatedProgram P(string body)=>TriadCompiler.Compile($"func main() -> ti<12> {{ {body} }}").Validated;
        yield return new(P("""
            var original: [ti<12>] = [2,3,5];
            var copied: [ti<12>] = original;
            copied[1] = 7;
            var extended: [ti<12>] = copied.push(11);
            let removed: [ti<12>] = extended.pop(2);
            return original[1] * 100 + copied[1] * 10 + removed[0] - removed[1];
            """),364,0);
        yield return new(P("""
            var values: [ti<12>] = [1,2,3];
            values.push(values);
            var total: ti<12> = 0;
            for item in values {
                if item == 2 { values.pop; continue; }
                total += item;
                if item == 3 { break; }
            }
            return total;
            """),4,0);
        yield return new(P("""
            var values: [ti<12>] = [4,5,6];
            let index: ti<40> = 1;
            values[index] = 9;
            if values.count == 3 { return values[index]; }
            return 0;
            """),9,0);
        yield return new(P("""
            var values: [ti<12>] = [3,4,5];
            var index: ti<40> = 0;
            index += 2;
            return values[index];
            """),5,0);
        yield return new(P("""
            var values: [ti<12>] = [1,2,3,4];
            let amount: ti<40> = 2;
            let removed: [ti<12>] = values.pop(amount);
            return removed[0] + removed[1];
            """),7,0);
        yield return new(P("""
            let flags: [bool] = [true,false];
            let values: [trit] = [-1,0,1];
            if flags[0] && !flags[1] && values[0] == -1 && values[2] == 1 { return 1; }
            return 0;
            """),1,0);
        yield return new(P("""
            var values: [ti<12>] = [8];
            let removed: [ti<12>] = values.pop(0);
            if removed.count == 0 { return values[0]; }
            return 0;
            """),8,0);
        yield return new(P("""
            var values: [ti<12>] = [1];
            let index: ti<40> = -1;
            return values[index];
            """),null,10);
        yield return new(P("""
            var values: [ti<12>] = [1];
            let index: ti<40> = 1;
            return values[index];
            """),null,10);
        yield return new(P("""
            var values: [ti<12>] = [1];
            values.pop(-1);
            return 0;
            """),null,10);
        yield return new(P("""
            var values: [ti<12>] = [1];
            values.pop(2);
            return 0;
            """),null,10);
        yield return new(P("""
            var values: [ti<12>] = [];
            return values.pop;
            """),null,10);
        yield return new(P("""
            var values: [ti<12>] = [1];
            return 0;
            """),null,9,0,10);
        yield return new(P("""
            var original: [ti<12>] = [1,2];
            let copy: [ti<12>] = original;
            return 0;
            """),null,9,3,10);
        string wideMaximum=TirType.Ti(40).MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
        yield return new(P($"""
            var index: ti<40> = {wideMaximum};
            index += 1;
            return 0;
            """),null,1);
    }
}
