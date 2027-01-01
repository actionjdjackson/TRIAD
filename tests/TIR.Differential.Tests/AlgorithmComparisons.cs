using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;
using stdTernary;
namespace Tir.Tests;
/// <summary>Contains algorithm comparisons behavior and validates the documented test or verification contract.</summary>
[TestClass]
public sealed class AlgorithmComparisons
{
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static BigInteger Run(string text)=>new TirInterpreter().Run(TirParser.ParseAndValidate(text),1_000_000).Number;
    /// <summary>Verifies quicksort matches std ternary and independent sort behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void QuicksortMatchesStdTernaryAndIndependentSort()
    {
        var random=new Random(5042);
        for(int n=1;n<=20;n++)
        {
            long[] input=Enumerable.Range(0,n).Select(_=>(long)random.Next(-5,6)).ToArray();
            long[] external=(long[])input.Clone();
            TernaryAlgorithms.TernaryQuicksort(external);
            CollectionAssert.AreEqual(input.Order().ToArray(),external);
            BigInteger[] numbers=input.Select(x=>new BigInteger(x)).ToArray();
            for(int i=0;i<n;i++) Assert.AreEqual(new BigInteger(external[i]),Run(WorkloadPrograms.Quicksort(numbers,i)));
        }
    }
    /// <summary>Verifies inserted tree matches std ternary behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void InsertedTreeMatchesStdTernary()
    {
        KeyValuePair<string,BigInteger>[] entries=[new("cat",11),new("car",22),new("dog",33),new("ca",44),new("cat",55),new("é",66),new("😀",77)];
        var tree=new TernarySearchTree<BigInteger>();
        foreach(var pair in entries)tree.Put(pair.Key,pair.Value);
        foreach(var key in new[]{"cat","car","dog","ca","c","cart","é","😀","missing",""})
            Assert.AreEqual(tree.TryGetValue(key,out var value)?value:-1,Run(WorkloadPrograms.Tree(entries,key)),key);
    }
    /// <summary>Verifies single trit operations match std ternary truth tables behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void SingleTritOperationsMatchStdTernaryTruthTables()
    {
        foreach(var kind in Enum.GetValues<TritwiseKind>())for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++)
        {
            var x=new Trit(a);var y=new Trit(b);
            Trit result=kind switch {TritwiseKind.Min=>x.MIN(y),TritwiseKind.Max=>x.MAX(y),TritwiseKind.Xor=>x.XOR(y),TritwiseKind.Consensus=>x.CONS(y),TritwiseKind.Sum=>x.SUM(y),TritwiseKind.Implication=>x.IMP(y),_=>x.MULT(y)};
            var p=new TirProgram("entry",TirType.Trit,new Dictionary<string,TirBlock>{["entry"]=new([], [new ConstOp("%a",new(TirType.Trit,a)),new ConstOp("%b",new(TirType.Trit,b)),new TritwiseOp("%r",TirType.Trit,kind,"%a","%b")],new Return("%r"))});
            Assert.AreEqual(new BigInteger((int)result),new TirInterpreter().Run(p).Number);
        }
    }
    /// <summary>Verifies packed int t operations match digitwise tir behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void PackedIntTOperationsMatchDigitwiseTir()
    {
        var random=new CorrectnessSupport.Generator(0x54524954);
        for(int i=0;i<256;i++)
        {
            var a=random.Number(32);var b=random.Number(32);var x=new IntT((long)a);var y=new IntT((long)b);
            foreach(var (kind,expected) in new[]{(TritwiseKind.Min,(x&y).ToInt64()),(TritwiseKind.Max,(x|y).ToInt64()),(TritwiseKind.Xor,(x^y).ToInt64())})
            {
                var type=TirType.Ti(32);
                var p=new TirProgram("entry",type,new Dictionary<string,TirBlock>{["entry"]=new([], [new ConstOp("%a",new(type,a)),new ConstOp("%b",new(type,b)),new TritwiseOp("%r",type,kind,"%a","%b")],new Return("%r"))});
                Assert.AreEqual(new BigInteger(expected),new TirInterpreter().Run(p).Number,$"{kind}: {a}, {b}");
            }
        }
    }
}
