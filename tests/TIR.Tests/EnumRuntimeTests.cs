using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class EnumRuntimeTests
{
    private static TirProgram Program(params int[] allowed)
    {
        var ti=TirType.Ti(12);
        return new TirProgram("entry",ti,new Dictionary<string,TirBlock> {
            ["entry"] = new([], [
                new ConstOp("%raw",TirValue.Create(ti,3)),
                new EnumCheckOp("%checked",ti,"%raw",allowed.Select(x=>(BigInteger)x).ToArray())
            ],new Return("%checked"))
        });
    }

    [TestMethod]
    public void CheckerRejectsRawValuesOutsideMemberSet()
    {
        var bad=TirValidator.Validate(Program(-1,0,5));
        Assert.ThrowsExactly<InvalidEnumValueException>(()=>new TirInterpreter().Run(bad));
        var good=TirValidator.Validate(Program(-1,3,5));
        Assert.AreEqual(new BigInteger(3),new TirInterpreter().Run(good).Number);
    }

    [TestMethod]
    public void ValidatorRejectsInvalidSets()
    {
        Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(Program()));
        Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(Program(3,3)));
    }

    [TestMethod]
    public void NativeBackendsEmitMembershipAndFailureCode()
    {
        var validated=TirValidator.Validate(Program(-1,0,5));
        StringAssert.Contains(NativeAotBackend.EmitCSharp(validated),"EnumRuntime.Check");
        StringAssert.Contains(MacOSArm64Backend.EmitC(validated),"return 13");
        StringAssert.Contains(R2RBackend.Emit(validated),"invalid_enum:");
        StringAssert.Contains(NativeRebel6Backend.Emit(validated),"invalid_enum:");
    }
}
