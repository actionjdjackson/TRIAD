using System.Globalization;
using Triad.TernaryVm.M1;
using static TernaryVm.Tests.M1FloatExecutionTests;
using static Triad.TernaryVm.TernaryVmOpcode;

namespace TernaryVm.Tests;
/// <summary>Contains m1 runner behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1RunnerTests
{
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="args">The args the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (int Exit,string Text) Run(params string[] args)
    {
        using var diagnostics=new StringWriter(CultureInfo.InvariantCulture);
        int exit=M1Cli.MainEntry(args,diagnostics);
        return (exit,diagnostics.ToString().Trim());
    }
    /// <summary>Verifies with image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <param name="action">The action the scenario value supplied by this test or contract helper.</param>
    
    private static void WithImage(string text,Action<string> action)
    {
        string dir=Path.Combine(Path.GetTempPath(),"triad m1 "+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string file=Path.Combine(dir,"test image.tvm");
            File.WriteAllText(file,text);
            action(file);
        }
        finally {Directory.Delete(dir,true);}
    }
    /// <summary>Verifies runner uses exact entry and budget and returns raw and float results behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RunnerUsesExactEntryAndBudgetAndReturnsRawAndFloatResults()
    {
        WithImage(Image([Encode(Trap,imm:1),Encode(LoadImmediate,0,imm:42),Encode(Halt)],entry:1),file=>
        {
            Assert.AreEqual((0,"HALT result=42 steps=2"),Run("run",file,"--memory-words","729","--max-steps","2"));
            Assert.AreEqual((1,"TRAP VmInstructionLimit at pc=2 steps=1"),Run("run",file,"--max-steps","1"));
        });
        foreach(var (format,id) in new[]{("tf<21,6>",0),("tf<18,9>",1)})
            WithImage(Image([Encode(LoadImmediate,1,imm:3),FloatWord(8,id,0,0,1),Encode(Halt)],format),file=>
                Assert.AreEqual((0,"HALT result=3 steps=3"),Run("run",file)));
        WithImage(Image([Encode(Halt)],"tf<21,6>"),file=>
            Assert.AreEqual((1,"RESULT InvalidFloatEncoding at pc=0 steps=1"),Run("run",file)));
        WithImage(Image([Encode(Trap,imm:1),Encode(Halt)]),file=>
            Assert.AreEqual((1,"TRAP ExplicitTrap at pc=0 steps=1"),Run("run",file)));
    }
    /// <summary>Verifies runner validates memory before load and stops precisely on stack exhaustion behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RunnerValidatesMemoryBeforeLoadAndStopsPreciselyOnStackExhaustion()
    {
        string absent=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        foreach(var invalid in new[]{"0","-729","730","387420490","9223372036854775808","+729"," 729"})
        {
            var r=Run("run",absent,"--memory-words",invalid);
            Assert.AreEqual(2,r.Exit);
            StringAssert.StartsWith(r.Text,"Usage:");
        }
        foreach(var args in new[]{
            new[]{"run",absent,"--memory-words","729","--memory-words","1458"},
            new[]{"run",absent,"--max-steps","1","--max-steps","2"},
            new[]{"run",absent,"--max-steps","0"},
            new[]{"run",absent,"--packed-allocator"},
            new[]{"run",absent,"--expanded-v6"},
            new[]{"run",absent,"--"} })
        {
            var r=Run(args);
            Assert.AreEqual(2,r.Exit);
            StringAssert.StartsWith(r.Text,"Usage:");
        }
        WithImage(Image([Encode(AdjustStack,imm:-1),Encode(AdjustStack,imm:1),Encode(Halt)]),file=>
        {
            Assert.AreEqual((1,"TRAP MemoryLimitExceeded at pc=0 steps=1"),Run("run",file,"--memory-words","729"));
            Assert.AreEqual((0,"HALT result=0 steps=3"),Run("run",file,"--memory-words","1458"));
        });
    }
    /// <summary>Verifies runner rejects legacy or expanded headers and has no legacy references behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RunnerRejectsLegacyOrExpandedHeadersAndHasNoLegacyReferences()
    {
        string valid=Image([Encode(Halt)]);
        foreach(var bad in new[]{valid.Replace("TRIADVM 5","TRIADVM 4"),
            valid.Replace("TRIADVM 5","TRIADVM 6"), valid.Replace("profile M1\n",""),
            valid.Replace("profile M1","profile expanded"),valid.Replace("words 1","result complex\nwords 1")})
            WithImage(bad,file=>Assert.AreEqual((2,"LOAD InvalidImage"),Run("run",file)));
        var names=typeof(M1Cli).Assembly.GetReferencedAssemblies().Select(a=>a.Name).ToArray();
        CollectionAssert.DoesNotContain(names,"TernaryVm");
        CollectionAssert.DoesNotContain(names,"TernaryVm.Core");
        CollectionAssert.DoesNotContain(names,"TernaryAlu");
        CollectionAssert.DoesNotContain(names,"TRIAD.Compiler");
        CollectionAssert.DoesNotContain(names,"TIR.Core");
    }
    /// <summary>Verifies modeled runner preserves output and makes profiling explicit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ModeledRunnerPreservesOutputAndMakesProfilingExplicit()
    {
        WithImage(Image([Encode(LoadImmediate,0,imm:42),Encode(Halt)]),file=>
        {
            var expected = Run("run",file);
            Assert.AreEqual(expected,Run("run",file,"--metadata","host"));
            Assert.AreEqual(expected,Run("run",file,"--metadata","modeled"));
            var measured = Run("run",file,"--metadata","modeled","--profile-metadata");
            Assert.AreEqual(0,measured.Exit);
            StringAssert.StartsWith(measured.Text,expected.Text+Environment.NewLine+"METADATA mode=modeled walks=");
            StringAssert.Contains(measured.Text,"mapPeak=3 backingPeak=2");
            StringAssert.Contains(measured.Text,"handleChecks=0 handleReads=0 handleWrites=0 handlePeak=0 handleReserved=2326117254");
            Assert.AreEqual(2,Run("run",file,"--metadata","invalid").Exit);
            Assert.AreEqual(2,Run("run",file,"--metadata","host","--profile-metadata").Exit);
            Assert.AreEqual(2,Run("run",file,"--metadata","modeled","--metadata","host").Exit);
        });
    }
}
