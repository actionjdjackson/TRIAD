using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm image behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmImageTests
{
    /// <summary>Verifies expanded image round trips but cannot execute behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ExpandedImageRoundTripsButCannotExecute()
    {
        var halt = new TernaryVmAssembler().Assemble("HALT").Words[0];
        var words = Enumerable.Repeat(halt, 4097).ToArray();
        var image = new TernaryVmImage(words, entryPoint: 4096, version: 5,
            resultFormat: TernaryVmResultFormat.F27Range);
        string text = TernaryVmImageCodec.Serialize(image);
        var loaded = TernaryVmImageCodec.Parse(text);
        Assert.AreEqual(5, loaded.Version);
        Assert.AreEqual(4096, loaded.EntryPoint);
        Assert.HasCount(4097, loaded.Words);
        Assert.AreEqual(TernaryVmResultFormat.F27Range, loaded.ResultFormat);
        Assert.AreEqual(text, TernaryVmImageCodec.Serialize(loaded));
        Assert.ThrowsExactly<NotSupportedException>(() => new TernaryVmMachine(loaded));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new TernaryVmImage(words, version: 4));
        Assert.ThrowsExactly<FormatException>(() => TernaryVmImageCodec.Parse(text.Replace("TRIADVM 5", "TRIADVM 4")));
    }
    /// <summary>Verifies expanded image rejects invalid counts and entry behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExpandedImageRejectsInvalidCountsAndEntry()
    {
        var words = new TernaryVmAssembler().Assemble("HALT").Words;
        string text = TernaryVmImageCodec.Serialize(new TernaryVmImage(words, version: 5));
        foreach (string invalid in new[] { text.Replace("words 1", "words 531442"),
            text.Replace("words 1", "words 0"), text.Replace("entry 0", "entry 1"), text + "extra\n" })
            Assert.ThrowsExactly<FormatException>(() => TernaryVmImageCodec.Parse(invalid));
        var expanded = new TernaryVmAssembler().Assemble("HALT", 5);
        Assert.AreEqual(5, expanded.Version);
        CollectionAssert.AreEqual(words.ToArray(), expanded.Words.ToArray());
        var v6 = new TernaryVmAssembler().Assemble("HALT", 6);
        Assert.AreEqual(6, v6.Version);
        CollectionAssert.AreEqual(words.ToArray(), v6.Words.ToArray());
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new TernaryVmAssembler().Assemble("HALT", 7));
    }
    /// <summary>Verifies expanded image retains branch validation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExpandedImageRetainsBranchValidation()
    {
        var branch = TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.Branch, Immediate: 0));
        var image = new TernaryVmImage([branch], version: 5);
        Assert.ThrowsExactly<FormatException>(() => TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(image)));
    }
}
