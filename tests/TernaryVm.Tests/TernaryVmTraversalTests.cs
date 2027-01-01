using System.Globalization;
using System.Text;
using Triad.Language;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Text;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm traversal behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmTraversalTests
{
    /// <summary>Verifies word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TritNumber Word(long value)
    {
        var digits = new char[27];
        for (int i = 26; i >= 0; i--)
        {
            long d = value % 3;
            value /= 3;
            if (d > 1) { d -= 3; value++; }
            if (d < -1) { d += 3; value--; }
            digits[i] = d == -1 ? '-' : d == 1 ? '+' : '0';
        }
        Assert.AreEqual(0L, value);
        return TritNumber.Parse(new string(digits));
    }
    /// <summary>Verifies source count and index match interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceCountAndIndexMatchInterpreter()
    {
        var p = TriadCompiler.Compile("""
            func main() -> ti<12> {
                let text: string = "Aπא中😀";
                print(text); print(text.count);
                var i: ti<12> = 0;
                while i < 5 {
                    let c: char = text[i]; print(c); i = i + 1;
                }
                print('😀'); print('\0'); print('\u{10FFFF}');
                let empty: string = ""; print(empty.count);
                let cross: string = "ab😀"; print(cross[2]);
                let combining: string = "e\u{301}"; print(combining.count); print(combining[1]);
                return 0;
            }
            """).Validated;
        using var expected = new StringWriter(CultureInfo.InvariantCulture);
        using var actual = new StringWriter(CultureInfo.InvariantCulture);
        _ = new TirInterpreter().Run(p, output: expected);
        var image = TernaryVmBackend.Compile(p).Image;
        Assert.AreEqual(2, image.Version);
        var machine = new TernaryVmMachine(image, output: actual);
        var result = machine.Run(100000);
        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(expected.ToString(), actual.ToString());
        Assert.AreEqual(4096, result.Snapshot.StackPointer);
    }
    /// <summary>Verifies digit traversal matches reference across random unicode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DigitTraversalMatchesReferenceAcrossRandomUnicode()
    {
        var random = new Random(917);
        for (int n = 0; n < 200; n++)
        {
            var builder = new StringBuilder("ab😀\0\u0301");
            for (int i = 0; i < n % 31; i++)
            {
                int scalar;
                do { scalar = random.Next(0x110000); } while (!UnicodeScalar.IsValid(scalar));
                builder.Append(char.ConvertFromUtf32(scalar));
            }
            var packed = Utf9TEncoding.Instance.Encode(builder.ToString());
            var words = packed.Words.ToArray().Select(Word).ToArray();
            Assert.AreEqual(packed.ScalarCount, Utf9TTritTraversal.ValidateAndCount(words, packed.ScalarCount, packed.CodeUnitCount));
            for (int i = 0; i < words.Length; i++)
                Assert.AreEqual(new Utf9TWord(packed.Words[i]).ScalarStartMask(Math.Min(3, packed.CodeUnitCount - i * 3)),
                    Utf9TTritTraversal.ScalarStartMask(words[i], Math.Min(3, packed.CodeUnitCount - i * 3)));
            for (int i = 0; i < packed.ScalarCount; i++)
                Assert.AreEqual(Utf9TEncoding.Instance.GetScalar(packed, i), Utf9TTritTraversal.GetScalar(words, packed.ScalarCount, packed.CodeUnitCount, i));
        }
    }
    /// <summary>Verifies validation rejects malformed sequences and bounds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ValidationRejectsMalformedSequencesAndBounds()
    {
        Assert.AreEqual(0, Utf9TTritTraversal.ValidateAndCount([], 0, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Utf9TTritTraversal.GetScalar([], 0, 0, 0));
        var packed = Utf9TEncoding.Instance.Encode("ab😀");
        var words = packed.Words.ToArray().Select(Word).ToArray();
        Assert.ThrowsExactly<FormatException>(() => Utf9TTritTraversal.ValidateAndCount(words, 2, 4));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Utf9TTritTraversal.GetScalar(words, 3, 4, -1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Utf9TTritTraversal.GetScalar(words, 3, 4, 3));
        Assert.ThrowsExactly<FormatException>(() => Utf9TTritTraversal.ValidateAndCount([Word(-9841)], 1, 1));
        Assert.ThrowsExactly<FormatException>(() => Utf9TTritTraversal.ValidateAndCount([Word(19683)], 1, 1));
        // A leading unit followed by zero padding is not a complete scalar.
        Assert.ThrowsExactly<FormatException>(() => Utf9TTritTraversal.ValidateAndCount([Word(6561)], 1, 1));
    }
    /// <summary>Verifies monitor index and character errors trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MonitorIndexAndCharacterErrorsTrap()
    {
        foreach (var (source, trap) in new[] {
            ("func main() -> ti<12> { let s: string = \"ab😀\"; print(s[3]); return 0; }", TernaryVmTrap.IndexOutOfBounds),
            ("func main() -> ti<12> { let s: string = \"\"; print(s[0]); return 0; }", TernaryVmTrap.IndexOutOfBounds)
        })
        {
            using var output = new StringWriter();
            var image = TernaryVmBackend.Compile(TriadCompiler.Compile(source).Validated).Image;
            var run = new TernaryVmMachine(image, output: output).Run(100000);
            Assert.AreEqual(trap, run.Snapshot.Trap);
            Assert.AreEqual("", output.ToString());
        }
        foreach (int scalar in new[] { -1, 0xD800, 0x110000 })
        {
            using var output = new StringWriter();
            var image = new TernaryVmAssembler().Assemble($"LI r0, {scalar}\nSYS 10\nHALT");
            var run = new TernaryVmMachine(image, output: output).Run(100);
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding, run.Snapshot.Trap);
            Assert.AreEqual("", output.ToString());
        }
    }
    /// <summary>Verifies new services require version two behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NewServicesRequireVersionTwo()
    {
        foreach (int id in new[] { 8, 9, 10 })
        {
            var assembler = new TernaryVmAssembler();
            var image = assembler.Assemble($"SYS {id}\nHALT");
            Assert.AreEqual(2, image.Version);
            Assert.AreEqual((long)id, TernaryVmInstructionCodec.Decode(image.Words[0], 2).Immediate);
            Assert.ThrowsExactly<TernaryVmDecodeException>(() => TernaryVmInstructionCodec.Decode(image.Words[0], 1));
            Assert.ThrowsExactly<FormatException>(() => assembler.Assemble($"SYS {id}\nHALT", 1));
        }
    }
}
