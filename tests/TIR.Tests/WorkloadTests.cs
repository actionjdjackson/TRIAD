using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains workload behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class WorkloadTests
{
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static BigInteger Run(string text) => new TirInterpreter().Run(TirParser.ParseAndValidate(text), 1_000_000).Number;
    /// <summary>Verifies partition has ordered regions and preserves every element behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void PartitionHasOrderedRegionsAndPreservesEveryElement()
    {
        var random = new Random(5041);
        for (int trial = 0; trial < 25; trial++)
        {
            BigInteger[] input = Enumerable.Range(0, trial).Select(_ => new BigInteger(random.Next(-5, 6))).ToArray();
            BigInteger pivot = trial % 7 - 3;
            var actual = Enumerable.Range(0, input.Length).Select(i => Run(WorkloadPrograms.Partition(input, pivot, i))).ToArray();
            CollectionAssert.AreEqual(input.Order().ToArray(), actual.Order().ToArray());
            var regions = actual.Select(x => x.CompareTo(pivot)).ToArray();
            CollectionAssert.AreEqual(regions.Order().ToArray(), regions);
        }
        Assert.AreEqual(BigInteger.Zero, Run(WorkloadPrograms.Partition([], 0)));
    }
    /// <summary>Verifies quicksort matches independent sort for whole arrays behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void QuicksortMatchesIndependentSortForWholeArrays()
    {
        var random = new Random(5042);
        List<BigInteger[]> cases = [[], [1], [3, 3, 3], [-5, -1, 0, 8], [8, 0, -1, -5],
            [-CorrectnessSupport.Bound(32), 0, CorrectnessSupport.Bound(32)]];
        for (int n = 2; n <= 25; n++) cases.Add(Enumerable.Range(0, n).Select(_ => new BigInteger(random.Next(-8, 9))).ToArray());
        foreach (var input in cases)
        {
            if (input.Length == 0) { Assert.AreEqual(BigInteger.Zero, Run(WorkloadPrograms.Quicksort(input))); continue; }
            var actual = Enumerable.Range(0, input.Length).Select(i => Run(WorkloadPrograms.Quicksort(input, i))).ToArray();
            CollectionAssert.AreEqual(input.Order().ToArray(), actual, string.Join(",", input));
        }
    }
    /// <summary>Verifies tree insertion handles prefixes duplicates unicode and missing keys behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void TreeInsertionHandlesPrefixesDuplicatesUnicodeAndMissingKeys()
    {
        KeyValuePair<string, BigInteger>[] entries = [new("cat",11), new("car",22), new("dog",33), new("ca",44), new("cat",55), new("é",66), new("😀",77)];
        var reference = new Dictionary<string, BigInteger>();
        foreach (var pair in entries) reference[pair.Key] = pair.Value;
        foreach (var key in reference.Keys.Concat(["c", "cart", "", "missing"]))
            Assert.AreEqual(reference.TryGetValue(key, out var value) ? value : -1, Run(WorkloadPrograms.Tree(entries,key)), key);
        Assert.AreEqual(-BigInteger.One, Run(WorkloadPrograms.Tree([],"x")));
    }
    /// <summary>Verifies pool capacity and duplicate updates behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void PoolCapacityAndDuplicateUpdates()
    {
        KeyValuePair<string, BigInteger>[] entries = [new("a",1), new("a",2)];
        Assert.AreEqual(new BigInteger(2), Run(WorkloadPrograms.Tree(entries,"a",2)));
        Assert.AreEqual(new BigInteger(-2), Run(WorkloadPrograms.Tree(entries,"a",1)));
        Assert.ThrowsExactly<ArgumentException>(() => WorkloadPrograms.Tree([new("",1)],""));
        Assert.ThrowsExactly<ArgumentException>(() => WorkloadPrograms.Tree([new("a",-1)],"a"));
    }
}
