using System.Numerics;
using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm float instruction behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmFloatInstructionTests
{
    /// <summary>Verifies binary behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="f">The f the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static bool Binary(TernaryVmFloatFunction f)=>f is TernaryVmFloatFunction.Add or
        TernaryVmFloatFunction.Subtract or TernaryVmFloatFunction.Multiply or
        TernaryVmFloatFunction.Divide or TernaryVmFloatFunction.Compare;
    /// <summary>Verifies all functions modes and register selectors round trip behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllFunctionsModesAndRegisterSelectorsRoundTrip()
    {
        foreach(var f in Enum.GetValues<TernaryVmFloatFunction>().Where(f => (int)f <= 10))
        {
            int maximum=f switch {
                TernaryVmFloatFunction.Compare=>7,TernaryVmFloatFunction.Classify=>5,
                TernaryVmFloatFunction.Add or TernaryVmFloatFunction.Subtract or TernaryVmFloatFunction.Multiply or
                TernaryVmFloatFunction.Divide or TernaryVmFloatFunction.FromInteger=>1,_=>0};
            for(int mode=0;mode<=maximum;mode++)
            for(int r=0;r<9;r++)
            {
                var i=new TernaryVmInstruction(TernaryVmOpcode.Float,
                    f==TernaryVmFloatFunction.Check?0:r,r,Binary(f)?8-r:0,FloatFunction:f,Mode:mode);
                var word=TernaryVmInstructionCodec.Encode(i);
                Assert.AreEqual(i,TernaryVmInstructionCodec.Decode(word,2));
                Assert.AreEqual("+++",word.ToString()[..3]);
                var old=Assert.ThrowsExactly<TernaryVmDecodeException>(()=>TernaryVmInstructionCodec.Decode(word,1));
                Assert.AreEqual(TernaryVmTrap.InvalidOpcode,old.Trap);
            }
        }
    }
    /// <summary>Verifies reserved function mode and unused fields are rejected before operands behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ReservedFunctionModeAndUnusedFieldsAreRejectedBeforeOperands()
    {
        var check=TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.Float,SourceA:0,FloatFunction:TernaryVmFloatFunction.Check));
        foreach(int position in Enumerable.Range(14,13).Concat(new[]{6,7,10,11}))
        {
            var chars=check.ToString().ToCharArray();chars[position]='+';
            var invalid=TritNumber.Parse(new(chars));
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding,
                Assert.ThrowsExactly<TernaryVmDecodeException>(()=>TernaryVmInstructionCodec.Decode(invalid,2)).Trap);
            var result=new TernaryVmMachine(new TernaryVmImage([invalid],version:2)).Run(1);
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding,result.Snapshot.Trap);
            Assert.AreEqual(0,result.Snapshot.ProgramCounter);
        }
        foreach(string function in new[]{"---","000","+++","0++"}) // IDs 0, 13, 26, 17
        {
            string bad=check.ToString()[..3]+function+check.ToString()[6..];
            Assert.AreEqual(TernaryVmTrap.InvalidOpcode,
                Assert.ThrowsExactly<TernaryVmDecodeException>(()=>TernaryVmInstructionCodec.Decode(TritNumber.Parse(bad),2)).Trap);
        }
        string badMode=check.ToString()[..12]+"++"+check.ToString()[14..]; // mode ID 8
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding,
            Assert.ThrowsExactly<TernaryVmDecodeException>(()=>TernaryVmInstructionCodec.Decode(TritNumber.Parse(badMode),2)).Trap);
        Assert.ThrowsExactly<ArgumentException>(()=>TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.Halt,Mode:1)));
    }
    /// <summary>Verifies writable code retains original image feature profile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void WritableCodeRetainsOriginalImageFeatureProfile()
    {
        var check=TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.Float,SourceA:2,FloatFunction:TernaryVmFloatFunction.Check));
        BigInteger raw=0;
        for(int i=26;i>=0;i--)raw=raw*3+check.GetDigit(i);
        string prefix=$"LI r0, {raw}";
        int length=new TernaryVmAssembler().Assemble(prefix).Words.Count;
        string assembly=$"""
            {prefix}
            LI r1, {length+3}
            ST r0, r1, 0
            BR 0
            HALT
            """;
        foreach(int version in new[]{1,2})
        {
            var machine=new TernaryVmMachine(new TernaryVmAssembler().Assemble(assembly,version));
            var result=machine.Run(200);
            Assert.AreEqual(version==1?TernaryVmTrap.InvalidOpcode:TernaryVmTrap.InvalidFloatEncoding,result.Snapshot.Trap);
            Assert.AreEqual(length+3,result.Snapshot.ProgramCounter);
            Assert.AreEqual(version,result.Snapshot.ImageVersion);
        }
    }
}
