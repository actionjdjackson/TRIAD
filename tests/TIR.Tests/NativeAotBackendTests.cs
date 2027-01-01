using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains native aot backend behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class NativeAotBackendTests
{
    /// <summary>Verifies c behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static Compilation C(string body,string type="tf<2,2>")=>TriadCompiler.Compile($"func main() -> {type} {{ {body} }}");
    /// <summary>Verifies p behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram P(string body,string type="tf<2,2>")=>TirParser.ParseAndValidate($"func @f() -> {type} {{ {body} }}");
    /// <summary>Gets or sets the host value used by the surrounding test scenario.</summary>
        private static string Host=>Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(),"..","..","..","dotnet"));
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="executable">The executable the scenario value supplied by this test or contract helper.</param>
    /// <param name="directory">The directory the scenario value supplied by this test or contract helper.</param>
    /// <param name="args">The args the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (int Code,string Output) Run(string executable,string directory,params string[] args)
    {
        var info=new ProcessStartInfo(executable){WorkingDirectory=directory,RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false};
        foreach(string arg in args)info.ArgumentList.Add(arg);
        using var process=Process.Start(info)!;
        var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
        if(!process.WaitForExit(300_000)){process.Kill(true);Assert.Fail("NativeAOT test timed out.");}
        return(process.ExitCode,stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult());
    }
    /// <summary>Verifies float target uses direct lowering while research backends still reject it behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void FloatTargetUsesDirectLoweringWhileResearchBackendsStillRejectIt()
    {
        var c=TriadCompiler.Compile("@target(MacOS_ARM64); func main() -> tf<18,9> { return 1.0 / 3.0; }");
        Assert.IsTrue(NativeAotBackend.UsesFloats(c.Validated));
        TriadTargets.Validate(c);
        string text=NativeAotBackend.EmitCSharp(c.Validated);
        StringAssert.Contains(text,"goto block0");
        StringAssert.Contains(text,"FloatExecution.Binary");
        Assert.DoesNotContain("TirInterpreter",text);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>NativeAotBackend.EmitCSharp(c.Validated,0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>NativeAotBackend.EmitCSharp(c.Validated,maxCells:-1));
        Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(c.Validated));
        Assert.ThrowsExactly<NotSupportedException>(()=>NativeRebel6Backend.Emit(c.Validated));
        Assert.ThrowsExactly<NotSupportedException>(()=>MacOSArm64Backend.EmitC(c.Validated));
    }
    /// <summary>Verifies native fixed scalar emission and fallback behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NativeFixedScalarEmissionAndFallback()
    {
        var p=P("entry: %a: ti<27> = const 7 %b: ti<27> = const 3 %r: ti<27> = tmul.checked %a, %b ret %r","ti<27>");
        string text=NativeAotBackend.EmitCSharp(p);
        StringAssert.Contains(text,"long v0 = default;");
        StringAssert.Contains(text,"NativeWide((Int128)v0 * v1");
        StringAssert.Contains(text,"return TirValue.Create(TirType.Ti(27), v2);");
        var wide=P("entry: %a: ti<28> = const 7 ret %a","ti<28>");
        Assert.DoesNotContain("long v0 = default;",NativeAotBackend.EmitCSharp(wide));
    }
    /// <summary>Verifies emitted project includes runtime and is independent of source tree behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void EmittedProjectIncludesRuntimeAndIsIndependentOfSourceTree()
    {
        string dir=Path.Combine(Path.GetTempPath(),"triad-export-"+Guid.NewGuid().ToString("N"));
        try
        {
            NativeAotBackend.WriteProject(C("return 1.0;").Validated,dir);
            foreach(string name in new[]{"Program.cs","Native.csproj","Ir.cs","Memory.cs","Tritwise.cs","FloatExecution.cs","RuntimeTraps.cs","ExpandedMemoryGeometry.cs","AdaptiveArrayGrowth.cs","FloatingPointTypes.cs","FloatRounder.cs","FloatArithmetic.cs"})
                Assert.IsTrue(File.Exists(Path.Combine(dir,name)),name);
            string project=File.ReadAllText(Path.Combine(dir,"Native.csproj"));
            Assert.DoesNotContain("ProjectReference",project);
            StringAssert.Contains(project,"<PublishAot>true</PublishAot>");
            StringAssert.Contains(project,"<ImportDirectoryBuildProps>false</ImportDirectoryBuildProps>");
        }
        finally {if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }
    /// <summary>Verifies native corpus matches interpreter including specials loops memory and traps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    [TestCategory("NativeAOT")]
    public void NativeCorpusMatchesInterpreterIncludingSpecialsLoopsMemoryAndTraps()
    {
        if(!OperatingSystem.IsMacOS()||RuntimeInformation.ProcessArchitecture!=global::System.Runtime.InteropServices.Architecture.Arm64)
            Assert.Inconclusive("NativeAOT integration requires an ARM64 macOS .NET 10 SDK.");
        var cases=new List<(ValidatedProgram Program,int Steps,long Cells,long Allocations)>();
        // Executes a local helper step used by the surrounding test scenario.
                void Add(ValidatedProgram p,int steps=1000,long cells=1000,long allocations=100)=>cases.Add((p,steps,cells,allocations));
        string[] operands=["-1, 1, evenrank","0, 1, evenrank","1, 1, evenrank","nan","pinf","ninf"];
        foreach(string op in new[]{"fadd","fsub","fmul","fdiv"})foreach(string mode in new[]{"evenrank","towardzero"})
        foreach(string a in operands)foreach(string b in operands)
            Add(P($"entry: %a: tf<2,2> = fconst {a} %b: tf<2,2> = fconst {b} %r: tf<2,2> = {op} %a, %b, {mode} ret %r"));
        foreach(string op in new[]{"eq","ne","lt","le","gt","ge","ord","uno"})foreach(string a in operands)
            Add(P($"entry: %a: tf<2,2> = fconst {a} %b: tf<2,2> = fconst nan %r: bool = fcmp.{op} %a, %b ret %r","bool"));
        foreach(string op in new[]{"nan","inf","finite","zero","normal","subnormal"})foreach(string a in operands.Append("1, 243, evenrank"))
            Add(P($"entry: %a: tf<2,2> = fconst {a} %r: bool = fis.{op} %a ret %r","bool"));
        foreach(string mode in new[]{"evenRank","nearestTiesTowardZero"})foreach(string body in new[]{
            "return 5.0;", "return 4.0 + 1.0;", "let n: ti<12> = 5; return tf<2,2>(n);", "return tf<2,2>(tf<18,9>(5.0));",
            "return -tf<2,2>.infinity;", "let t: trit = -1; return t : 3.0 : 2.0 : 1.0;"})
            Add(TriadCompiler.Compile($"@rounding({mode}); func main() -> tf<2,2> {{ {body} }}").Validated);
        foreach(string body in new[]{"return TruncateToInt<ti<1>>(tf<18,9>(2));","return TruncateToInt<ti<1>>(tf<2,2>.nan);","return TruncateToInt<ti<1>>(tf<2,2>.infinity);","return TruncateToInt<ti<1>>(-tf<18,9>(1.75));"})
            Add(C(body,"ti<1>").Validated);
        Add(C("return 9007199254740993.0;","tf<100,9>").Validated);
        Add(C("return 1e-10000;","tf<18,9>").Validated);
        Add(C("return 1e10000;","tf<18,9>").Validated);
        Add(C("var n: ti<12> = 0; var sum: tf<18,9> = 0; while n < 3 { sum += 1.0 / 3.0; n++; } if sum == 1.0 { return sum; } else { return 0; }","tf<18,9>").Validated);
        // Parallel block argument binding, including repeated self-loop visits.
        Add(P("""
            entry: %a: tf<2,2> = fconst 1, 1, evenrank %b: tf<2,2> = fconst 2, 1, evenrank
            %n: ti<12> = const 3 %one: ti<12> = const 1 %zero: ti<12> = const 0 br loop(%a, %b, %n)
            loop(%x: tf<2,2>, %y: tf<2,2>, %i: ti<12>):
            %j: ti<12> = tsub.checked %i, %one %c: trit = tcmp3 %j, %zero switch3 %c, done, done, loop(%y, %x, %j)
            done: ret %x
            """));
        var infinite=C("var x: tf<2,2> = 1; while true { x += 1.0; } return x;").Validated;
        Add(infinite,12);
        var memory=P("""
            entry: %n: ti<12> = const 1 %z: ti<12> = const 0
            %b: buf<ti<12>> = mem.alloc %n %a: buf<ti<12>> = tselect3 %ztrit, %b, %b, %b
            ret %n
            """.Replace("%b: buf", "%ztrit: trit = const 0 %b: buf"),"ti<12>");
        Add(memory);Add(memory,cells:0);Add(memory,allocations:0);
        Add(P("entry: %n: ti<12> = const -1 %b: buf<ti<12>> = mem.alloc %n ret %n","ti<12>"));
        Add(P("entry: %n: ti<12> = const 1 %b: buf<ti<12>> = mem.alloc %n %v: ti<12> = mem.load %b, %n ret %v","ti<12>"));
        Add(P("entry: %n: ti<12> = const 1 %z: ti<12> = const 0 %b: buf<ti<12>> = mem.alloc %n mem.store %b, %z, %n %v: ti<12> = mem.load %b, %z %f: tf<2,2> = itof %v, evenrank ret %f"));
        foreach(int width in new[]{1,12,27})
        {
            long max=(long)((System.Numerics.BigInteger.Pow(3,width)-1)/2);
            foreach(string op in new[]{"tadd.checked","tsub.checked","tmul.checked","tdiv.checked","trem"})
            foreach(var (a,b) in new (long,long)[]{(max,1),(max,max),(-max,max),(-max,-1),(max,0),(0,0)})
                Add(P($"entry: %a: ti<{width}> = const {a} %b: ti<{width}> = const {b} %r: ti<{width}> = {op} %a, %b ret %r",$"ti<{width}>"));
        }
        // All remaining scalar instructions are exercised by the checked-in TIR corpus.
        foreach(string path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"examples"),"*.tir"))
        {
            try {Add(TirParser.ParseAndValidate(File.ReadAllText(path)));}
            catch(TirParseException) { }
            catch(TirValidationException) { }
        }
        cases.AddRange(FloatMemoryTests.NativeCases());
        foreach(int raw in new[]{-1,0,5,3})Add(VoidEnumIntegrationTests.CompileImported(raw).Validated);
        foreach(string source in LoopControlTests.NativePrograms())Add(TriadCompiler.Compile(source).Validated);
        foreach(var (source,_) in RangeLoopTests.Cases())Add(TriadCompiler.Compile(RangeLoopTests.Wrap(source)).Validated);
        foreach(string source in VoidFunctionTests.NativePrograms)Add(TriadCompiler.Compile(source).Validated);
        foreach(string source in TriadSyntaxModuleTests.NativePrograms)Add(TriadCompiler.Compile(source).Validated);
        Add(TriadSyntaxModuleTests.ModuleProgram().Validated);
        Add(TriadCompiler.Compile("func main() -> ti<12> { for (;;) {} return 0; }").Validated,steps:20);
        Add(TriadCompiler.Compile("func main() -> ti<12> { for (var i: ti<1> = 0; true; i++) {} return 0; }").Validated);
        foreach(string source in TriadStructMemberTests.NativePrograms())Add(TriadCompiler.Compile(source).Validated);
        foreach(string source in TriadMethodTests.NativePrograms())Add(TriadCompiler.Compile(source).Validated);
        foreach(string source in TriadStructTests.NativePrograms())Add(TriadCompiler.Compile(source).Validated);
        foreach(string source in StringOperationTests.NativePrograms)Add(TriadCompiler.Compile(source).Validated);
        foreach(string source in TextTests.NativePrograms())Add(TriadCompiler.Compile(source).Validated);
        var identityTypes=Enumerable.Range(1,27)
            .Select(width=>(Type:$"ti<{width}>",Before:width==1?"-1":"1",After:width==1?"1":"2"))
            .Concat([
                (Type:"trit",Before:"-1",After:"1"),
                (Type:"bool",Before:"true",After:"false"),
                (Type:"tf<18,9>",Before:"1.0",After:"2.0"),
                (Type:"tf<21,6>",Before:"1.0",After:"2.0"),
                (Type:"char",Before:"'A'",After:"'B'")
            ]);
        foreach(var (type,before,after) in identityTypes)
            Add(TriadCompiler.CompileWithArrayIdentities($$"""
                func main() -> bool {
                    var a: [{{type}}] = [{{before}}];
                    var alias: [{{type}}] = a;
                    let saved: [{{type}}] = a;
                    alias[0] = {{after}};
                    return a[0] == {{after}} && saved[0] == {{before}};
                }
                """).Validated);
        foreach(string type in new[]{"char","string"})Add(P($"entry: %n: ti<1> = const 1 %z: ti<1> = const 0 %b: buf<{type}> = mem.alloc %n %v: {type} = mem.load %b, %z ret %v",type));
        Add(TriadCompiler.Compile("func copy(a: [ti<12>]) -> [ti<12>] { var b: [ti<12>] = a; b[0] = 9; return b; } "+TriadArrayTests.Source("let a: [ti<12>] = [1,2]; print(copy(a)); print(a);")).Validated);
        foreach(string body in TriadArrayTests.NativeBodies())Add(TriadCompiler.Compile(TriadArrayTests.Source(body)).Validated);
        Add(TriadCompiler.Compile(TriadArrayTests.Source("var a: [ti<12>] = [1,2]; a.push(3); print(a);")).Validated,cells:4);
        Add(TriadCompiler.Compile(TriadArrayTests.Source("var a: [ti<12>] = [1,2]; a.push(3); print(a);")).Validated,steps:1);
        string dir=Path.Combine(Path.GetTempPath(),"triad-native checks-"+Guid.NewGuid().ToString("N"));
        try
        {
            NativeAotBackend.WriteProject(cases[0].Program,dir);
            var source=new StringBuilder();var calls=new StringBuilder();
            for(int i=0;i<cases.Count;i++)
            {
                var c=cases[i];string expected;
                using var printed=new StringWriter();
                try {expected=new TirInterpreter().Run(c.Program,c.Steps,c.Cells,c.Allocations,printed).ToString();}
                catch(Exception e) {expected="trap:"+TrapCode(e);}
                expected=printed.ToString()+"=>"+expected;
                source.AppendLine($"namespace Case{i} {{ {NativeAotBackend.EmitCSharp(c.Program,c.Steps,c.Cells,c.Allocations)} }}");
                calls.AppendLine($"Check({i}, Case{i}.NativeProgram.Run, {JsonSerializer.Serialize(expected)});");
            }
            File.WriteAllText(Path.Combine(dir,"Program.cs"),source.ToString());
            File.WriteAllText(Path.Combine(dir,"Checks.cs"),"""
                using System; using Triad.Tir;
                internal static class Checks {
                    static string Trap(Exception e)=>e switch {
                        OverflowException=>"1",ExecutionLimitExceededException=>"2",InvalidToleranceException=>"3",InvalidRangeException=>"4",
                        DigitTrapException d=>d.Code=="InvalidDigitCount"?"5":"6",DivideByZeroException=>"7",
                        MemoryTrapException m=>m.Code=="InvalidAllocationSize"?"8":m.Code=="MemoryLimitExceeded"?"9":"10",
                        InvalidFloatConversionException=>"12",InvalidEnumValueException=>"13",_=>throw new Exception("Unexpected trap",e)
                    };
                    static void Check(int n,Func<TirValue> run,string expected) {
                        for(int repeat=0;repeat<2;repeat++) {
                            using var printed=new System.IO.StringWriter();var original=Console.Out;Console.SetOut(printed);
                            string actual;
                            try {try {actual=run().ToString();}catch(Exception e){actual="trap:"+Trap(e);}}
                            finally {Console.SetOut(original);}
                            actual=printed.ToString()+"=>"+actual;
                            if(actual!=expected)throw new Exception($"Case {n}: expected {expected}, got {actual}");
                        }
                    }
                    public static int Main() {
                """+calls+$"Console.WriteLine(\"Passed {cases.Count} native cases twice\"); return 0; }} }}");
            string projectPath=Path.Combine(dir,"Native.csproj");var project=XDocument.Load(projectPath);
            project.Root!.Elements("PropertyGroup").Last().Add(new XElement("StartupObject","Checks"));project.Save(projectPath);
            var build=Run(Host,dir,"publish","Native.csproj","-c","Release","-m:1","--disable-build-servers","-o","publish");
            Assert.AreEqual(0,build.Code,build.Output);
            var result=Run(Path.Combine(dir,"publish","triad-native"),dir);
            Assert.AreEqual(0,result.Code,result.Output);
            StringAssert.Contains(result.Output,$"Passed {cases.Count} native cases twice");
            Console.WriteLine(result.Output);
        }
        finally {if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }
    /// <summary>Verifies native aot typed entry builds and accepts runtime float arguments behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    [TestCategory("NativeAOT")]
    public void NativeAotTypedEntryBuildsAndAcceptsRuntimeFloatArguments()
    {
        if(!OperatingSystem.IsMacOS()||RuntimeInformation.ProcessArchitecture!=global::System.Runtime.InteropServices.Architecture.Arm64)
            Assert.Inconclusive("NativeAOT integration requires an ARM64 macOS .NET 10 SDK.");
        var p=TriadCompiler.Compile("func main(a: float, b: float) -> float { return a + b; }").Validated;
        string dir=Path.Combine(Path.GetTempPath(),"triad-native-entry-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string executable=Path.Combine(dir,"typed-entry");
            NativeAotBackend.Build(p,executable,withEntry:true);
            foreach(var (a,b,expected) in new[]{("1.0","2.0","3"),("-2","2","0")})
            {
                var result=Run(executable,dir,a,b);
                Assert.AreEqual(0,result.Code,result.Output);
                Assert.AreEqual(expected+" : tf<18,9>"+Environment.NewLine,result.Output);
            }
            var rejected=Run(executable,dir,"bad","1");
            Assert.AreEqual(16,rejected.Code,rejected.Output);
            StringAssert.Contains(rejected.Output,"ArgumentParse:");
        }
        finally {if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }
    /// <summary>Verifies trap code behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="e">The e the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static int TrapCode(Exception e)=>e switch
    {
        OverflowException=>1,ExecutionLimitExceededException=>2,InvalidToleranceException=>3,InvalidRangeException=>4,
        DigitTrapException d=>d.Code=="InvalidDigitCount"?5:6,DivideByZeroException=>7,
        MemoryTrapException m=>m.Code=="InvalidAllocationSize"?8:m.Code=="MemoryLimitExceeded"?9:10,
        InvalidFloatConversionException=>12,InvalidEnumValueException=>13,_=>throw new InvalidOperationException("Unexpected interpreter error",e)
    };
}
