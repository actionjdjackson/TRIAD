using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains mac os arm64 backend behavior and validates the documented test or verification contract.</summary>

public sealed partial class MacOSArm64BackendTests
{
    /// <summary>Verifies memory cases behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static IEnumerable<(TirProgram Program,int Steps,long Cells,long Allocations)> MemoryCases()
    {
        foreach(string t in new[]{"bool","trit","ti<1>","ti<12>"})
        {
            string setup=$"entry: %n: ti<12> = const 2 %i: ti<12> = const 1 %b: buf<{t}> = mem.alloc %n ";
            yield return(Parse(setup+$"%r: {t} = mem.load %b, %i ret %r",t),100,2,1);
            string value=t=="bool"?"1":t=="ti<12>"?"-265720":"-1";
            yield return(Parse(setup+$"%v: {t} = const {value} mem.store %b, %i, %v %r: {t} = mem.load %b, %i ret %r",t),100,2,1);
        }
        foreach(int count in new[]{-1,0,2,3})
        foreach(long cells in new[]{0L,2L})
            yield return(Parse($"entry: %n: ti<12> = const {count} %b: buf<trit> = mem.alloc %n %r: ti<12> = mem.len %b ret %r"),100,cells,1);
        foreach(int index in new[]{-1,0,2})foreach(bool store in new[]{false,true})
        {
            string setup=$"entry: %n: ti<12> = const 2 %i: ti<12> = const {index} %v: trit = const 1 %b: buf<trit> = mem.alloc %n ";
            string operation=store?"mem.store %b, %i, %v ret %v":"%r: trit = mem.load %b, %i ret %r";
            yield return(Parse(setup+operation,"trit"),100,2,1);
        }
        yield return(Parse("entry: %n: ti<12> = const 3 %b: buf<trit> = mem.alloc %n %r: ti<1> = mem.len %b ret %r","ti<1>"),100,3,1);
        var empty=Parse("entry: %n: ti<12> = const 0 br loop loop: %b: buf<trit> = mem.alloc %n br loop");
        yield return(empty,100,0,2);yield return(empty,4,0,2);yield return(empty,100,0,0);
        var cumulative=Parse("entry: %n: ti<12> = const 2 br loop loop: %b: buf<trit> = mem.alloc %n br loop");
        yield return(cumulative,100,5,100);
        string alias="""
            entry: %n: ti<12> = const 1 %zero: ti<12> = const 0 %one: ti<12> = const 1
            %v: ti<12> = const 42 %a: buf<ti<12>> = mem.alloc %n %b: buf<ti<12>> = mem.alloc %n
            %c: trit = const 0 %alias: buf<ti<12>> = tselect3 %c, %b, %a, %b
            mem.store %alias, %zero, %v
            br loop(%alias, %b, %zero)
            loop(%x: buf<ti<12>>, %y: buf<ti<12>>, %i: ti<12>):
            %next: ti<12> = tadd.checked %i, %one %cmp: trit = tcmp3 %i, %one
            switch3 %cmp, again, done, done
            again: br loop(%y, %x, %next)
            done: %r: ti<12> = mem.load %y, %zero ret %r
            """;
        yield return(Parse(alias),100,2,2);
        var fresh=Parse("""
            entry: %n: ti<12> = const 1 %zero: ti<12> = const 0 %two: ti<12> = const 2 %v: ti<12> = const 42
            %initial: buf<ti<12>> = mem.alloc %n br loop(%initial, %zero)
            loop(%old: buf<ti<12>>, %i: ti<12>):
            %fresh: buf<ti<12>> = mem.alloc %n %a: ti<12> = mem.load %old, %zero %b: ti<12> = mem.load %fresh, %zero
            %r: ti<12> = tsub.checked %a, %b mem.store %fresh, %zero, %v
            %next: ti<12> = tadd.checked %i, %n %c: trit = tcmp3 %next, %two
            switch3 %c, loop(%fresh, %next), done, done
            done: ret %r
            """);
        yield return(fresh,100,3,3);yield return(fresh,100,2,3);
        for(int budget=1;budget<=8;budget++)
            yield return(Parse("entry: %n: ti<12> = const 1 %i: ti<12> = const 0 %b: buf<ti<12>> = mem.alloc %n mem.store %b, %i, %n %r: ti<12> = mem.load %b, %i ret %r"),budget,1,1);
        yield return(Parse("entry: %c: trit = const -1 %n: ti<12> = const -1 switch3 %c, good, bad, bad good: ret %n bad: %b: buf<trit> = mem.alloc %n ret %n"),100,0,0);
        yield return(TirParser.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"examples","tree-lookup.tir"))),10000,1000000,10000);
    }
    /// <summary>Verifies native memory matches interpreter and releases every run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NativeMemoryMatchesInterpreterAndReleasesEveryRun()
    {
        NativeHost();string directory=Path.Combine(Path.GetTempPath(),"triad-memory-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try
        {
            foreach(var (p,steps,cells,allocations) in MemoryCases())
            {
                int status=0;long value=0;
                try{value=(long)new TirInterpreter().Run(p,steps,cells,allocations).Number;}
                catch(OverflowException){status=1;}
                catch(ExecutionLimitExceededException){status=2;}
                catch(MemoryTrapException e){status=e.Code switch{"InvalidAllocationSize"=>8,"MemoryLimitExceeded"=>9,"IndexOutOfBounds"=>10,_=>throw new AssertFailedException(e.Code)};}
                string code=MacOSArm64Backend.EmitC(p,steps,cells,allocations);
                code+=$"\nint main(void) {{ for(int i=0;i<3;++i) {{ int64_t value; int status=triad_run(&value); if(status!={status} || value!={value}LL) {{fprintf(stderr,\"status=%d value=%lld\\n\",status,(long long)value);return 1;}} }} return 0; }}\n";
                string input=Path.Combine(directory,"memory.c"),binary=Path.Combine(directory,"memory");File.WriteAllText(input,code);
                var build=Run("/usr/bin/xcrun","clang","-std=c11","-O2","-DTRIAD_NO_MAIN","-fsanitize=address,undefined","-target","arm64-apple-macos11",input,"-o",binary);
                Assert.AreEqual(0,build.Code,build.Error);
                var result=Run(binary);Assert.AreEqual(0,result.Code,result.Error);Assert.AreEqual("",result.Error);
            }
        }
        finally{Directory.Delete(directory,true);}
    }
    /// <summary>Verifies native memory limits and types are checked before emission behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NativeMemoryLimitsAndTypesAreCheckedBeforeEmission()
    {
        var p=Parse("entry: %n: ti<12> = const 0 %b: buf<trit> = mem.alloc %n ret %n");
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>MacOSArm64Backend.EmitC(p,maxCells:-1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>MacOSArm64Backend.EmitC(p,maxAllocations:-1));
        Assert.ThrowsExactly<TirValidationException>(()=>MacOSArm64Backend.EmitC(Parse("entry: %n: ti<12> = const 0 %b: buf<trit> = mem.alloc %n mem.store %b, %n, %n ret %n")));
    }
}
