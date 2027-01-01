using System.Text;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Text;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm extended text behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmExtendedTextTests
{
    /// <summary>Verifies slice and interpolation match interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void SliceAndInterpolationMatchInterpreter()
    {
        var p = TriadCompiler.Compile("""
            func main() -> ti<12> {
                let name: string = "Jacob";
                let text: string = "Aπא中😀";
                let n: ti<12> = -42;
                let f: tf<21,6> = 0.1;
                print("Hello, {name}!");
                print("n={n}, flag={true}, char={'😀'}");
                print("count={text.count}");
                print("float={f}"); print(f.toString(.exact));
                print(text.slice(1, 3)); print(text.slice(4, 1));
                print(text.slice(5, 0)); print(text.slice(0, 5)); print(text);
                return 0;
            }
            """).Validated;
        using var expected = new StringWriter(); using var actual = new StringWriter();
        _ = new TirInterpreter().Run(p, output: expected);
        var run = new TernaryVmMachine(TernaryVmBackend.Compile(p).Image, output: actual).Run(100000);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual(expected.ToString(), actual.ToString());
    }
    /// <summary>Verifies every slice matches canonical packing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EverySliceMatchesCanonicalPacking()
    {
        const string text = "ab😀中\0e\u0301";
        var codec = Utf9TEncoding.Instance;
        var input = codec.Encode(text);
        var words = input.Words.ToArray().Select(Word).ToArray();
        var scalars = new List<string>(); foreach (var rune in text.EnumerateRunes()) scalars.Add(rune.ToString());
        for (int start = 0; start <= scalars.Count; start++)
        for (int count = 0; count <= scalars.Count - start; count++)
        {
            var actual = Utf9TTritTraversal.Slice(words, input.ScalarCount, input.CodeUnitCount, start, count, out int units);
            var expected = codec.Encode(string.Concat(scalars.Skip(start).Take(count)));
            Assert.AreEqual(expected.CodeUnitCount, units);
            CollectionAssert.AreEqual(expected.Words.ToArray().Select(Word).ToArray(), actual);
        }
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Utf9TTritTraversal.Slice(words,input.ScalarCount,input.CodeUnitCount,-1,1,out _));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Utf9TTritTraversal.Slice(words,input.ScalarCount,input.CodeUnitCount,0,long.MaxValue,out _));
        Assert.ThrowsExactly<FormatException>(() => Utf9TTritTraversal.Slice([Word(-9841)],1,1,0,0,out _));
    }
    /// <summary>Verifies dispatcher version and unknown selector behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DispatcherVersionAndUnknownSelector()
    {
        var assembler = new TernaryVmAssembler();
        var image = assembler.Assemble("SYS 13\nHALT");
        Assert.AreEqual(2, image.Version);
        Assert.AreEqual(13L, TernaryVmInstructionCodec.Decode(image.Words[0],2).Immediate);
        Assert.ThrowsExactly<TernaryVmDecodeException>(() => TernaryVmInstructionCodec.Decode(image.Words[0],1));
        Assert.ThrowsExactly<FormatException>(() => assembler.Assemble("SYS 13\nHALT",1));
        var run = new TernaryVmMachine(image).Run(100);
        Assert.AreEqual(TernaryVmTrap.InvalidSystemCall, run.Snapshot.Trap);
    }
    /// <summary>Verifies slice bounds and allocation failure behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SliceBoundsAndAllocationFailure()
    {
        foreach (var (start, count, end, trap) in new[] {(-1,0,103,TernaryVmTrap.IndexOutOfBounds),(0,1,103,TernaryVmTrap.IndexOutOfBounds),(0,0,4096,TernaryVmTrap.MemoryBounds)})
        {
            var image = new TernaryVmAssembler().Assemble($"LI r0, 100\nLI r4, 1\nST r4, r0, 1\nLI r2, {start}\nLI r4, {count}\nLI r3, {end}\nLI r5, 730\nSYS 13\nHALT");
            var run = new TernaryVmMachine(image).Run(100);
            Assert.AreEqual(trap, run.Snapshot.Trap);
            Assert.AreEqual(Word(100), run.Snapshot.Registers[0]);
            Assert.AreEqual(Word(end), run.Snapshot.Registers[3]);
        }
    }
    /// <summary>Verifies word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static Triad.TernaryAlu.TritNumber Word(long value)
    {
        var digits = new char[27];
        for (int i=26;i>=0;i--)
        {
            long d=value%3;value/=3;
            if(d>1){d-=3;value++;} if(d< -1){d+=3;value--;}
            digits[i]=d==-1?'-':d==1?'+':'0';
        }
        return Triad.TernaryAlu.TritNumber.Parse(new string(digits));
    }
}
