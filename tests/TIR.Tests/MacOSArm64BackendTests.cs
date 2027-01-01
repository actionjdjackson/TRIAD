using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains mac os arm64 backend behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed partial class MacOSArm64BackendTests
{
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="result">The result the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirProgram Parse(string body,string result="ti<12>")=>TirParser.Parse($"func @f() -> {result} {{ {body} }}");
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="executable">The executable the scenario value supplied by this test or contract helper.</param>
    /// <param name="args">The args the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (int Code,string Out,string Error) Run(string executable,params string[] args)
    {
        var info=new ProcessStartInfo(executable){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var a in args)info.ArgumentList.Add(a);
        using var process=Process.Start(info)!;
        var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
        if(!process.WaitForExit(60_000)){process.Kill(true);Assert.Fail("Native test process timed out.");}
        return(process.ExitCode,output.GetAwaiter().GetResult(),error.GetAwaiter().GetResult());
    }
    /// <summary>Verifies native host behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        private static void NativeHost()
    {
        if(!OperatingSystem.IsMacOS()||RuntimeInformation.ProcessArchitecture!=global::System.Runtime.InteropServices.Architecture.Arm64)
            Assert.Inconclusive("Native execution requires an ARM64 macOS host.");
        if(Run("/usr/bin/xcrun","--find","clang").Code!=0)Assert.Inconclusive("Apple Clang is unavailable.");
    }
    /// <summary>Verifies expected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="limit">The limit the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (int Status,long Value) Expected(TirProgram p,int limit)
    {
        try{return(0,(long)new TirInterpreter().Run(p,limit).Number);}
        catch(OverflowException){return(1,0);}
        catch(ExecutionLimitExceededException){return(2,0);}
        catch(InvalidToleranceException){return(3,0);}
        catch(InvalidRangeException){return(4,0);}
        catch(DigitTrapException e){return(e.Code=="InvalidDigitCount"?5:6,0);}
        catch(DivideByZeroException){return(7,0);}
    }
    /// <summary>Verifies target validation is portable and rejects unsupported ir behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void TargetValidationIsPortableAndRejectsUnsupportedIr()
    {
        var c=TriadCompiler.Compile("@target(MacOS_ARM64); func main() -> trit { return BandedComparison(103,100,2); }");
        Assert.AreEqual(TriadTarget.MacOS_ARM64,c.Target);
        TriadTargets.Validate(c);
        Assert.ThrowsExactly<ArgumentException>(()=>TriadTargets.Resolve(c,TriadTarget.RV32I));
        Assert.ThrowsExactly<NotSupportedException>(()=>MacOSArm64Backend.EmitC(Parse("entry: %a: ti<13> = const 1 ret %a","ti<13>")));
        Assert.ThrowsExactly<NotSupportedException>(()=>MacOSArm64Backend.EmitC(Parse("entry: %n: ti<12> = const 1 %b: buf<ti<13>> = mem.alloc %n ret %n")));
        Assert.ThrowsExactly<TirValidationException>(()=>MacOSArm64Backend.EmitC(Parse("entry: ret %missing")));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>MacOSArm64Backend.EmitC(c.Validated,0));
        Assert.AreEqual(MacOSArm64Backend.EmitC(c.Program),MacOSArm64Backend.EmitC(c.Validated));
    }
    /// <summary>Verifies native executable llvm and assembly work with spaces in output path behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NativeExecutableLlvmAndAssemblyWorkWithSpacesInOutputPath()
    {
        NativeHost();string directory=Path.Combine(Path.GetTempPath(),"triad native test "+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try
        {
            var c=TriadCompiler.Compile("@target(MacOS_ARM64); func main() -> trit { return BandedComparison(103,100,2); }");
            string binary=Path.Combine(directory,"reaction direction");MacOSArm64Backend.Build(c.Validated,binary);
            var result=Run(binary);Assert.AreEqual(0,result.Code,result.Error);Assert.AreEqual("1 : trit",result.Out.Trim());
            StringAssert.Contains(Run("/usr/bin/file","-b",binary).Out,"arm64");
            string llvm=MacOSArm64Backend.EmitLlvm(c.Validated),assembly=MacOSArm64Backend.EmitAssembly(c.Validated);
            StringAssert.Contains(llvm,"arm64-apple-macosx11");StringAssert.Contains(assembly,"_triad_run:");
            foreach(var (extension,contents) in new[]{("ll",llvm),("s",assembly)})
            {
                string input=Path.Combine(directory,"roundtrip."+extension);File.WriteAllText(input,contents);
                var linked=Run("/usr/bin/xcrun","clang","-target","arm64-apple-macos11",input,"-o",binary);
                Assert.AreEqual(0,linked.Code,linked.Error);Assert.AreEqual("1 : trit",Run(binary).Out.Trim());
            }
            var bad=TriadCompiler.Compile("func main() -> ti<13> { return 1; }");
            byte[] before=File.ReadAllBytes(binary);
            Assert.ThrowsExactly<NotSupportedException>(()=>MacOSArm64Backend.Build(bad.Validated,binary));
            CollectionAssert.AreEqual(before,File.ReadAllBytes(binary));
            var trap=TriadCompiler.Compile("func main() -> ti<12> { return 1/0; }");
            MacOSArm64Backend.Build(trap.Validated,binary);result=Run(binary);
            Assert.AreEqual(7,result.Code);StringAssert.Contains(result.Error,"division by zero");Assert.AreEqual("",result.Out);
            var boolean=TriadCompiler.Compile("func main() -> bool { return true; }");
            MacOSArm64Backend.Build(boolean.Validated,binary);Assert.AreEqual("true : bool",Run(binary).Out.Trim());
        }
        finally{Directory.Delete(directory,true);}
    }
    /// <summary>Verifies cases behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static IEnumerable<(TirProgram Program,int Budget)> Cases()
    {
        foreach(string op in new[]{"tadd.checked","tsub.checked","tmul.checked","tdiv.checked","trem"})
        foreach(int width in new[]{1,2,12})
        {
            int max=(int)TirType.Ti(width).MaxValue;
            foreach(int a in new[]{-max,-1,0,1,max}.Distinct())foreach(int b in new[]{-max,-1,0,1,max}.Distinct())
                yield return(Parse($"entry: %a: ti<{width}> = const {a} %b: ti<{width}> = const {b} %r: ti<{width}> = {op} %a, %b ret %r",$"ti<{width}>"),100);
        }
        foreach(string op in new[]{"trit.min","trit.max","trit.xor","trit.cons","trit.sum","trit.mul","trit.imp"})
        foreach(int a in new[]{-265720,0,265720})foreach(int b in new[]{-265720,0,265720})
            yield return(Parse($"entry: %a: ti<12> = const {a} %b: ti<12> = const {b} %r: ti<12> = {op} %a, %b ret %r"),100);
        foreach(int a in new[]{-265720,0,265720})foreach(int n in new[]{-1,0,1,11,12,265720})
        {
            string operands=$"entry: %a: ti<12> = const {a} %n: ti<12> = const {n} ";
            foreach(string op in new[]{"tshl.checked","tshr","trol","tror"})
                yield return(Parse(operands+$"%r: ti<12> = {op} %a, %n ret %r"),100);
            yield return(Parse(operands+"%r: trit = trit.extract %a, %n ret %r","trit"),100);
            yield return(Parse(operands+"%d: trit = const -1 %r: ti<12> = trit.insert %a, %n, %d ret %r"),100);
        }
        foreach(int a in new[]{-265720,-2,0,2,265720})
        {
            foreach(int tolerance in new[]{-1,0,2,265720})
                yield return(Parse($"entry: %a: ti<12> = const {a} %b: ti<12> = const {-a} %e: ti<12> = const {tolerance} %r: trit = tcmp.band %a, %b, %e ret %r","trit"),100);
            foreach(string op in new[]{"tabs","trit.neg","tneg.checked"})
                yield return(Parse($"entry: %a: ti<12> = const {a} %r: ti<12> = {op} %a ret %r"),100);
            foreach(string op in new[]{"tmin","tmax","tcmp3"})
            {
                string rt=op=="tcmp3"?"trit":"ti<12>";
                yield return(Parse($"entry: %a: ti<12> = const {a} %b: ti<12> = const 0 %r: {rt} = {op} %a, %b ret %r",rt),100);
            }
            yield return(Parse($"entry: %a: ti<12> = const {a} %r: trit = tconvert.checked %a ret %r","trit"),100);
            foreach(int lo in new[]{-2,2})
                yield return(Parse($"entry: %a: ti<12> = const {a} %lo: ti<12> = const {lo} %hi: ti<12> = const 0 %r: trit = tcmp.range %a, %lo, %hi ret %r","trit"),100);
        }
        foreach(int condition in new[]{-1,0,1})
        {
            // All three edges reach the same block with different arguments.
            yield return(Parse($"entry: %c: trit = const {condition} %a: ti<12> = const -4 %b: ti<12> = const 0 %d: ti<12> = const 4 switch3 %c, join(%a), join(%b), join(%d) join(%r: ti<12>): ret %r"),100);
            yield return(Parse($"entry: %c: trit = const {condition} %a: ti<12> = const -4 %b: ti<12> = const 0 %d: ti<12> = const 4 %r: ti<12> = tselect3 %c, %a, %b, %d ret %r"),100);
        }
        yield return(Parse("""
            entry: %a: ti<12> = const 1 %b: ti<12> = const 2 %z: ti<12> = const 0
            br loop(%a, %b, %z)
            loop(%x: ti<12>, %y: ti<12>, %i: ti<12>):
            %n: ti<12> = tadd.checked %i, %a %c: trit = tcmp3 %n, %b
            switch3 %c, again, done, done
            again: br loop(%y, %x, %n)
            done: %r: ti<12> = tsub.checked %x, %y ret %r
            """),100);
        for(int limit=1;limit<=5;limit++)
        {
            yield return(Parse("entry: %a: ti<12> = const 1 %b: ti<12> = const 0 %r: ti<12> = tdiv.checked %a, %b ret %r"),limit);
            yield return(Parse("entry: %a: ti<1> = const 1 %r: ti<1> = tadd.checked %a, %a ret %r","ti<1>"),limit);
        }
        yield return(Parse("entry: br loop loop: br loop"),31);
        yield return(TriadCompiler.Compile("func main() -> ti<12> { return (-1) : 5 : (1/0) : (265720*265720); }").Program,100);
        // LLVM, rather than the research backends' fixed pool, allocates these values.
        yield return(Parse("entry: "+string.Join(" ",Enumerable.Range(0,100).Select(i=>$"%a{i}: ti<12> = const {i}"))+" ret %a99"),101);
    }
    /// <summary>Verifies native scalar corpus matches interpreter at o0 and o2 behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NativeScalarCorpusMatchesInterpreterAtO0AndO2()
    {
        NativeHost();string directory=Path.Combine(Path.GetTempPath(),"triad-native-corpus-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try
        {
            var source=new StringBuilder("#define TRIAD_NO_MAIN\n");var checks=new StringBuilder();int count=0;
            foreach(var (p,budget) in Cases())
            {
                string prefix="case"+count;string[] names=["Buffer","Heap","allocate","release","triad_body","triad_run","errors","min64","max64","pow3","band","digit","extract","tritwise","shift"];
                foreach(string name in names)source.AppendLine($"#define {name} {prefix}_{name}");
                source.AppendLine(MacOSArm64Backend.EmitC(p,budget));
                foreach(string name in names)source.AppendLine($"#undef {name}");
                var expected=Expected(p,budget);
                checks.AppendLine($"status={prefix}_triad_run(&value); if(status!={expected.Status} || value!={expected.Value}LL) {{ fprintf(stderr,\"case {count}: status=%d value=%lld\\n\",status,(long long)value); return 1; }}");count++;
            }
            source.AppendLine("int main(void) { int64_t value; int status;");source.Append(checks);source.AppendLine($"printf(\"{count} native cases passed\\n\");return 0;}}");
            string input=Path.Combine(directory,"corpus.c"),binary=Path.Combine(directory,"corpus");File.WriteAllText(input,source.ToString());
            foreach(string optimization in new[]{"-O0","-O2"})
            {
                var compilation=Run("/usr/bin/xcrun","clang","-std=c11",optimization,"-target","arm64-apple-macos11",input,"-o",binary);
                Assert.AreEqual(0,compilation.Code,compilation.Error);
                var result=Run(binary);Assert.AreEqual(0,result.Code,result.Error);
                Assert.AreEqual($"{count} native cases passed",result.Out.Trim());
            }
        }
        finally{Directory.Delete(directory,true);}
    }
}
