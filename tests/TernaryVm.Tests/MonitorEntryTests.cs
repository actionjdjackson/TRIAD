using System.Globalization;
using System.Numerics;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;

[TestClass]
public sealed class MonitorEntryTests
{
    private static ValidatedProgram Add() => TirParser.ParseAndValidate("""
        func @f(%a: ti<2>, %b: ti<2>) -> ti<2> {
        entry: print %a %sum: ti<2> = tadd.checked %a, %b ret %sum
        }
        """);

    private static BigInteger Number(Triad.TernaryAlu.TritNumber n)
    {
        BigInteger result=0;
        for(int i=n.Width-1;i>=0;i--)result=result*3+n.GetDigit(i);
        return result;
    }

    [TestMethod]
    public void OneSerializedImageExecutesEveryCheckedAddPair()
    {
        var artifact=TernaryVmBackend.Compile(Add(),monitorEntry:true);
        string encoded=TernaryVmImageCodec.Serialize(artifact.Image);
        var image=TernaryVmImageCodec.Parse(encoded);
        for(int a=-4;a<=4;a++)for(int b=-4;b<=4;b++)
        {
            using var input=new StringReader(FormattableString.Invariant($"2\n{a}\n{b}\n"));
            using var output=new StringWriter(CultureInfo.InvariantCulture);
            var result=new TernaryVmMachine(image,input,output).Run(20_000);
            Assert.AreEqual(a.ToString(CultureInfo.InvariantCulture)+Environment.NewLine,output.ToString());
            if(Math.Abs(a+b)>4)
            {
                Assert.AreEqual(TernaryVmStopReason.Trapped,result.StopReason);
                Assert.AreEqual((TernaryVmTrap?)TernaryVmTrap.ArithmeticOverflow,result.Snapshot.Trap);
            }
            else
            {
                Assert.AreEqual(TernaryVmStopReason.Halted,result.StopReason);
                Assert.AreEqual(new BigInteger(a+b),Number(result.Result));
            }
        }
        Assert.AreEqual(encoded,TernaryVmImageCodec.Serialize(image));
    }

    [TestMethod]
    [DataRow("2\n1\n5\n",14)][DataRow("2\n-5\n1\n",14)]
    [DataRow("1\n1\n",15)][DataRow("3\n1\n1\n1\n",15)]
    [DataRow("2\n1\n",16)][DataRow("2\nabc\n1\n",16)][DataRow("",16)]
    public void InvalidInputExitsBeforeAnyOutput(string payload,int status)
    {
        var image=TernaryVmBackend.Compile(Add(),monitorEntry:true).Image;
        using var input=new StringReader(payload);using var output=new StringWriter();
        var result=new TernaryVmMachine(image,input,output).Run(20_000);
        Assert.AreEqual(TernaryVmStopReason.Exited,result.StopReason);
        Assert.AreEqual((long?)status,result.Snapshot.ExitCode);
        Assert.AreEqual("",output.ToString());
    }

    [TestMethod]
    public void MonitorRejectsInvalidBoolEvenWhenUnused()
    {
        var p=TirParser.ParseAndValidate("func @f(%x: trit, %b: bool) -> trit {entry: print %x ret %x}");
        var image=TernaryVmBackend.Compile(p,monitorEntry:true).Image;
        using var input=new StringReader("2\n1\n-1\n");using var output=new StringWriter();
        var result=new TernaryVmMachine(image,input,output).Run(20_000);
        Assert.AreEqual(TernaryVmStopReason.Exited,result.StopReason);
        Assert.AreEqual((long?)RegisterEntryAbi.ArgumentRangeStatus,result.Snapshot.ExitCode);
        Assert.AreEqual("",output.ToString());
    }

    [TestMethod]
    public void LegacyAndUnsupportedMonitorSignaturesFailClosed()
    {
        Assert.ThrowsExactly<NotSupportedException>(()=>TernaryVmBackend.Compile(Add()));
        foreach(string type in new[]{"ti<13>","tf<21,6>","char","string","buf<trit>"})
        {
            var p=TirParser.ParseAndValidate($"func @f(%x: {type}) -> void {{entry: ret}}");
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(()=>TernaryVmBackend.Compile(p,monitorEntry:true)).Message,"UnsupportedEntryTarget");
        }
    }
}
