using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains enum runtime behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class EnumRuntimeTests
{
    /// <summary>Verifies program behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="allowed">The allowed the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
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
    /// <summary>Verifies checker rejects raw values outside member set behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CheckerRejectsRawValuesOutsideMemberSet()
    {
        var bad=TirValidator.Validate(Program(-1,0,5));
        Assert.ThrowsExactly<InvalidEnumValueException>(()=>new TirInterpreter().Run(bad));
        var good=TirValidator.Validate(Program(-1,3,5));
        Assert.AreEqual(new BigInteger(3),new TirInterpreter().Run(good).Number);
    }
    /// <summary>Verifies validator rejects invalid sets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ValidatorRejectsInvalidSets()
    {
        Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(Program()));
        Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(Program(3,3)));
    }
    /// <summary>Verifies native backends emit membership and failure code behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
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
