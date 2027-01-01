using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm image version behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmImageVersionTests
{
    /// <summary>Verifies legacy defaults and version two round trip with entry and snapshots behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void LegacyDefaultsAndVersionTwoRoundTripWithEntryAndSnapshots()
    {
        var words = new TernaryVmAssembler().Assemble("LI r0, 7\nHALT").Words;
        Assert.AreEqual(1,new TernaryVmImage(words).Version);
        foreach (int version in new[] {1,2,3,4})
        {
            var image = new TernaryVmImage(words,entryPoint:1,version:version);
            string text = TernaryVmImageCodec.Serialize(image);
            StringAssert.StartsWith(text,$"TRIADVM {version}");
            var loaded = TernaryVmImageCodec.Parse(text);
            Assert.AreEqual(version,loaded.Version);
            Assert.AreEqual(1,loaded.EntryPoint);
            CollectionAssert.AreEqual(words.ToArray(),loaded.Words.ToArray());
            Assert.AreEqual(text,TernaryVmImageCodec.Serialize(loaded));
            var machine = new TernaryVmMachine(loaded);
            Assert.AreEqual(version,machine.ImageVersion);
            Assert.AreEqual(version,machine.Snapshot(true).ImageVersion);
            var run = machine.Run(1);
            Assert.AreEqual(TernaryVmStopReason.Halted,run.StopReason);
            Assert.AreEqual(version,run.Snapshot.ImageVersion);
        }
    }
    /// <summary>Verifies unknown or malformed versions are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnknownOrMalformedVersionsAreRejected()
    {
        var words = new TernaryVmAssembler().Assemble("HALT").Words;
        foreach (int version in new[] {-1,0,7,int.MaxValue})
        {
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>new TernaryVmImage(words,version:version));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>new TernaryVmAssembler().Assemble("HALT",version));
        }
        string text = TernaryVmImageCodec.Serialize(new TernaryVmImage(words));
        foreach (string header in new[] {"TRIADVM 0","TRIADVM 7","TRIADVM 02","TRIADVM +2","TRIADVM 2 ","TRIADVM","triadvm 2"})
            Assert.ThrowsExactly<FormatException>(()=>TernaryVmImageCodec.Parse(text.Replace("TRIADVM 1",header)));
    }
    /// <summary>Verifies both profiles reject reserved float function behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BothProfilesRejectReservedFloatFunction()
    {
        var word = TritNumber.Parse("+++"+new string('0',24));
        foreach (int version in new[] {1,2,3,4})
        {
            var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(new TernaryVmImage([word],version:version)));
            var result = new TernaryVmMachine(image).Run(1);
            Assert.AreEqual(TernaryVmTrap.InvalidOpcode,result.Snapshot.Trap);
            Assert.AreEqual(0,result.Snapshot.ProgramCounter);
            Assert.AreEqual(version,result.Snapshot.ImageVersion);
        }
    }
    /// <summary>Verifies version two retains container and branch validation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void VersionTwoRetainsContainerAndBranchValidation()
    {
        string valid = TernaryVmImageCodec.Serialize(new TernaryVmAssembler().Assemble("HALT",2));
        foreach (string invalid in new[] {
            valid.Replace("entry 0","entry 1"), valid.Replace("words 1","words 0"),
            valid.Replace("words 1","words 4097"), valid+"extra\n",
            valid.Replace("words 1","words 2")
        }) Assert.ThrowsExactly<FormatException>(()=>TernaryVmImageCodec.Parse(invalid));
        var branch = TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.Branch,Immediate:0));
        Assert.ThrowsExactly<FormatException>(()=>TernaryVmImageCodec.Parse(
            TernaryVmImageCodec.Serialize(new TernaryVmImage([branch],version:2))));
    }
    /// <summary>Verifies assembly cli version selection is explicit and validated behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AssemblyCliVersionSelectionIsExplicitAndValidated()
    {
        string dir = Path.Combine(Path.GetTempPath(),"vm-version-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string input = Path.Combine(dir,"test.asm"), output = Path.Combine(dir,"test.tvm");
            File.WriteAllText(input,"HALT");
            Assert.AreEqual(0,TernaryVmCli.MainEntry(["assemble",input,"-o",output]));
            Assert.AreEqual(1,TernaryVmImageCodec.Parse(File.ReadAllText(output)).Version);
            Assert.AreEqual(0,TernaryVmCli.MainEntry(["assemble",input,"-o",output,"--image-version","2"]));
            string original = File.ReadAllText(output);
            Assert.AreEqual(2,TernaryVmImageCodec.Parse(original).Version);
            Assert.AreEqual(0,TernaryVmCli.MainEntry(["assemble",input,"-o",output,"--image-version","5"]));
            original = File.ReadAllText(output);
            Assert.AreEqual(5,TernaryVmImageCodec.Parse(original).Version);
            Assert.AreEqual(0,TernaryVmCli.MainEntry(["assemble",input,"-o",output,"--image-version","6"]));
            original = File.ReadAllText(output);
            Assert.AreEqual(6,TernaryVmImageCodec.Parse(original).Version);
            foreach (var args in new string[][] {
                ["assemble",input,"-o",output,"--image-version"],
                ["assemble",input,"-o",output,"--image-version","7"],
                ["assemble",input,"-o",output,"--version","2"]
            })
            {
                Assert.AreEqual(2,TernaryVmCli.MainEntry(args));
                Assert.AreEqual(original,File.ReadAllText(output));
            }
        }
        finally { Directory.Delete(dir,true); }
    }
}
