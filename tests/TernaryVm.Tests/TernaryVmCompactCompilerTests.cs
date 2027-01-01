using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm compact compiler behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmCompactCompilerTests
{
    /// <summary>Verifies compare behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="expectedSavedWords">The expected saved words the scenario value supplied by this test or contract helper.</param>
    /// <param name="expectedStagingSavedWords">The expected staging saved words the scenario value supplied by this test or contract helper.</param>
        private static void Compare(ValidatedProgram program, int? expectedSavedWords = null, int? expectedStagingSavedWords = null)
    {
        using var expected = new StringWriter();
        var value = new TirInterpreter().Run(program, output: expected);
        var baseline = TernaryVmBackend.Compile(program, reuseReferenceSlots: true);
        var compact = TernaryVmBackend.Compile(program, compactReferences: true);
        var staged = TernaryVmBackend.Compile(program, compactStaging: true);
        var directText = TernaryVmBackend.Compile(program, compactText: true);
        var directBuffer = TernaryVmBackend.Compile(program, compactBuffer: true);
        Assert.AreEqual(staged.StackWords, directText.StackWords);
        Assert.AreEqual(directText.StackWords, directBuffer.StackWords);
        Assert.IsLessThan(baseline.StackWords, compact.StackWords);
        Assert.AreEqual(Math.Min(staged.StackWords, compact.StackWords), staged.StackWords);
        if (expectedStagingSavedWords is int stagingSaved)
            Assert.AreEqual(stagingSaved, compact.StackWords - staged.StackWords);
        Assert.HasCount(compact.Image.Words.Count, staged.Image.Words);
        if (expectedSavedWords is int saved)
            Assert.AreEqual(saved, baseline.StackWords - compact.StackWords);
        StringAssert.Contains(compact.Assembly, "LI r5, 2202");
        StringAssert.Contains(compact.Assembly, "LI r5, 2199");
        long? allocations = null, reclaimed = null;
        long? compactSteps = null;
        int? compactFree = null;
        foreach (var artifact in new[] { baseline, compact, staged, directText, directBuffer })
        {
            using var output = new StringWriter();
            var vm = new TernaryVmMachine(TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)), output: output);
            var run = vm.Run(500_000);
            Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
            Assert.AreEqual(expected.ToString(), output.ToString());
            long result = 0;
            for (int i = run.Result.Width - 1; i >= 0; i--) result = checked(result * 3 + run.Result.GetDigit(i));
            if (value.Type != TirType.Void) Assert.AreEqual((long)value.Number, result);
            Assert.AreEqual(4096, run.Snapshot.StackPointer);
            var heap = vm.ManagedHeapDiagnostics!.Value;
            Assert.AreEqual(heap.PinnedWords, heap.LiveWords);
            if (allocations is long a) Assert.AreEqual(a, heap.Allocations);
            if (reclaimed is long r) Assert.AreEqual(r, heap.Reclamations);
            if (ReferenceEquals(artifact, compact))
            {
                compactSteps = run.Snapshot.MachineSteps;
                compactFree = heap.LargestFreeBlock;
            }
            if (ReferenceEquals(artifact, staged))
            {
                Assert.AreEqual(compactSteps!.Value, run.Snapshot.MachineSteps);
                Assert.AreEqual(compactFree!.Value + compact.StackWords - staged.StackWords, heap.LargestFreeBlock);
            }
            allocations = heap.Allocations;
            reclaimed = heap.Reclamations;
        }
        Assert.AreEqual(baseline.Assembly, TernaryVmBackend.Compile(program, reuseReferenceSlots: true).Assembly);
    }
    /// <summary>Verifies text services and literal caches preserve output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TextServicesAndLiteralCachesPreserveOutput()
    {
        Compare(TriadCompiler.Compile("""
            func main() -> ti<12> {
                let first: string = "Aπ中😀";
                let second: string = "世界";
                let combined: string = first + second;
                print(combined); print(combined.count);
                print(first <=> second); print(second <=> first);
                print(combined[3]); print(combined.slice(1, 3));
                let n: ti<12> = -42;
                print("{first}: {n}");
                return 7;
            }
            """).Validated);
    }
    /// <summary>Verifies local reference homes shrink from pairs to words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LocalReferenceHomesShrinkFromPairsToWords()
    {
        Compare(TirParser.ParseAndValidate("""
            func @f() -> ti<12> {
            entry:
                %literal: string = text.const "abc"
                %a: string = text.concat %literal, %literal
                print %a
                %b: string = text.concat %literal, %literal
                print %b
                %r: ti<12> = const 0
                ret %r
            }
            """), expectedSavedWords: 2, expectedStagingSavedWords: 0);
    }
    /// <summary>Verifies compact staging uses one word per mixed parameter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompactStagingUsesOneWordPerMixedParameter()
    {
        Compare(TirParser.ParseAndValidate("""
            func @main() -> ti<12> {
            entry:
                %a: string = text.const "A"
                %b: string = text.const "B"
                %c: string = text.const "C"
                %aa: string = text.concat %a, %a
                %bb: string = text.concat %b, %b
                %cc: string = text.concat %c, %c
                %zero: ti<12> = const 0
                %one: ti<12> = const 1
                %limit: ti<12> = const 1000
                br loop(%aa, %bb, %cc, %zero)
            loop(%x: string, %y: string, %z: string, %n: ti<12>):
                print %x
                print %y
                print %z
                %next: ti<12> = tadd.checked %n, %one
                %sign: trit = tcmp3 %next, %limit
                switch3 %sign, loop(%y, %x, %z, %next), done, done
            done:
                ret %next
            }
            """), expectedStagingSavedWords: 4);
    }
    /// <summary>Verifies compact buffer selection and parallel copies preserve identity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompactBufferSelectionAndParallelCopiesPreserveIdentity()
    {
        foreach (string edge in new[]
        {
            "loop(%y, %x, %next)",
            "loop(%x, %x, %next)"
        })
        {
            Compare(TirParser.ParseAndValidate($$"""
                func @f() -> ti<12> {
                entry: %n: ti<12> = const 1 %zero: ti<12> = const 0
                %v: ti<12> = const 42 %a: buf<ti<12>> = mem.alloc %n %b: buf<ti<12>> = mem.alloc %n
                %c: trit = const 0 %alias: buf<ti<12>> = tselect3 %c, %b, %a, %b
                mem.store %alias, %zero, %v
                br loop(%alias, %b, %zero)
                loop(%x: buf<ti<12>>, %y: buf<ti<12>>, %i: ti<12>):
                %next: ti<12> = tadd.checked %i, %n %cmp: trit = tcmp3 %i, %n
                switch3 %cmp, again, done, done
                again: br {{edge}}
                done: %r: ti<12> = mem.load %y, %zero ret %r
                }
                """));
        }
    }
}
