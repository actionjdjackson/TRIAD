using System.Text;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Text;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm text binary behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmTextBinaryTests
{
    /// <summary>Verifies source operations match interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void SourceOperationsMatchInterpreter()
    {
        var p = TriadCompiler.Compile("""
            func main() -> ti<12> {
                let first: string = "Hello";
                let second: string = "世界";
                let combined: string = first + ", " + second + "!";
                print(combined); print(combined.count);
                print(first); print(second);
                print(first == "Hello"); print(first != second);
                print("Apple" <=> "Banana"); print("Apple" <=> "Apple"); print("Banana" <=> "Apple");
                print("" <=> "A"); print("A" <=> "AA");
                print("\u{E000}" <=> "\u{10000}");
                print('😀' > '中'); print("é" == "e\u{301}");
                print("" + ""); print("" + "😀"); print("ab" + "😀");
                print("a" + "\0b"); print("abc" + "😀");
                print(combined[7]);
                return 0;
            }
            """).Validated;
        using var expected = new StringWriter(); using var actual = new StringWriter();
        _ = new TirInterpreter().Run(p, output: expected);
        var image = TernaryVmBackend.Compile(p).Image;
        var run = new TernaryVmMachine(image, output: actual).Run(100000);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual(expected.ToString(), actual.ToString());
        Assert.AreEqual(4096, run.Snapshot.StackPointer);
    }
    /// <summary>Verifies packed operations match canonical encoding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PackedOperationsMatchCanonicalEncoding()
    {
        var codec = Utf9TEncoding.Instance;
        string[] samples = ["", "a", "ab", "abc", "😀", "ab😀", "中\0", "e\u0301", "\uE000", "\U00010000"];
        foreach (string a in samples)
        foreach (string b in samples)
        {
            var x = codec.Encode(a); var y = codec.Encode(b);
            var left = x.Words.ToArray().Select(Word).ToArray();
            var right = y.Words.ToArray().Select(Word).ToArray();
            var expected = codec.Encode(a + b).Words.ToArray().Select(Word).ToArray();
            var actual = Utf9TTritTraversal.Concat(left, x.ScalarCount, x.CodeUnitCount, right, y.ScalarCount, y.CodeUnitCount);
            CollectionAssert.AreEqual(expected, actual);
            CollectionAssert.AreEqual(x.Words.ToArray().Select(Word).ToArray(), left);
            CollectionAssert.AreEqual(y.Words.ToArray().Select(Word).ToArray(), right);
            int cmp = Utf9TTritTraversal.Compare(left, x.ScalarCount, x.CodeUnitCount, right, y.ScalarCount, y.CodeUnitCount);
            var aa = new List<int>(); foreach (var rune in a.EnumerateRunes()) aa.Add(rune.Value);
            var bb = new List<int>(); foreach (var rune in b.EnumerateRunes()) bb.Add(rune.Value);
            int reference = aa.Count.CompareTo(bb.Count);
            for (int i = 0; i < Math.Min(aa.Count, bb.Count); i++)
                if (aa[i] != bb[i]) { reference = aa[i].CompareTo(bb[i]); break; }
            Assert.AreEqual(Math.Sign(reference), cmp);
        }
    }
    /// <summary>Verifies word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static Triad.TernaryAlu.TritNumber Word(long value)
    {
        var digits = new char[27];
        for (int i = 26; i >= 0; i--)
        {
            long d = value % 3; value /= 3;
            if (d > 1) { d -= 3; value++; }
            if (d < -1) { d += 3; value--; }
            digits[i] = d == -1 ? '-' : d == 1 ? '+' : '0';
        }
        return Triad.TernaryAlu.TritNumber.Parse(new string(digits));
    }
    /// <summary>Verifies invalid operands and full heap trap without allocating behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidOperandsAndFullHeapTrapWithoutAllocating()
    {
        foreach (int service in new[] { 11, 12 })
        foreach (bool badTag in new[] { true, false })
        {
            if (!badTag && service == 11) continue;
            // Two empty strings, second optionally malformed; no space above r3.
            string asm = $"""
                LI r0, 100
                LI r2, 103
                LI r4, 1
                ST r4, r0, 1
                LI r4, {(badTag ? 99 : 1)}
                ST r4, r2, 1
                LI r3, 4096
                SYS {service}
                HALT
                """;
            var vm = new TernaryVmMachine(new TernaryVmAssembler().Assemble(asm));
            var result = vm.Run(100);
            Assert.AreEqual(badTag ? TernaryVmTrap.InvalidEncoding : TernaryVmTrap.MemoryBounds, result.Snapshot.Trap);
            Assert.AreEqual(Word(100), result.Snapshot.Registers[0]);
            Assert.AreEqual(Word(4096), result.Snapshot.Registers[3]);
        }
    }
    /// <summary>Verifies services require version two behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ServicesRequireVersionTwo()
    {
        foreach (int id in new[] { 11, 12 })
        {
            var asm = new TernaryVmAssembler();
            var image = asm.Assemble($"SYS {id}\nHALT");
            Assert.AreEqual(2, image.Version);
            Assert.AreEqual((long)id, TernaryVmInstructionCodec.Decode(image.Words[0], 2).Immediate);
            Assert.ThrowsExactly<TernaryVmDecodeException>(() => TernaryVmInstructionCodec.Decode(image.Words[0], 1));
            Assert.ThrowsExactly<FormatException>(() => asm.Assemble($"SYS {id}\nHALT", 1));
        }
    }
}
