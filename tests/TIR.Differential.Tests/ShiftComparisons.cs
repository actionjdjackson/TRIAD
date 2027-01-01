using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using stdTernary;
using Triad.Tir;
namespace Tir.Tests;
/// <summary>Contains shift comparisons behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ShiftComparisons
{
    /// <summary>Verifies nonnegative shifts match std ternary including overflow behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NonnegativeShiftsMatchStdTernaryIncludingOverflow()
    {
        var random=new CorrectnessSupport.Generator(0x53484946);
        List<BigInteger> samples=[0,1,-1,2,-2,CorrectnessSupport.Bound(32),-CorrectnessSupport.Bound(32)];
        for(int i=0;i<128;i++)samples.Add(random.Number(32));
        foreach(var value in samples)
        foreach(int count in new[]{0,1,2,15,31,32,33,int.MaxValue})
        foreach(var kind in new[]{TritShiftKind.LeftChecked,TritShiftKind.Right})
        {
            var type=TirType.Ti(32);
            var p=new TirProgram("entry",type,new Dictionary<string,TirBlock>
            {
                ["entry"]=new([], [new ConstOp("%v",new(type,value)),new ConstOp("%c",new(type,count)),
                    new TritShiftOp("%r",type,kind,"%v","%c")],new Return("%r"))
            });
            var tir=CorrectnessSupport.Capture(()=>new TirInterpreter().Run(p).Number);
            var external=CorrectnessSupport.Capture(()=>kind==TritShiftKind.LeftChecked?
                (new IntT((long)value)<<count).ToInt64():(new IntT((long)value)>>count).ToInt64());
            Assert.AreEqual(external,tir,$"{kind}, value={value}, count={count}");
        }
    }
}
