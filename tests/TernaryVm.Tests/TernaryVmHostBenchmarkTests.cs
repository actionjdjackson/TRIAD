using Triad.TernaryVm;
using System.Diagnostics;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm host benchmark behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmHostBenchmarkTests
{
    /// <summary>Verifies comparison uses fresh machines and alternates measured order behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ComparisonUsesFreshMachinesAndAlternatesMeasuredOrder()
    {
        var image = new TernaryVmAssembler().Assemble("LI r0, 7\nSYS 2\nLI r0, 7\nHALT");
        var result = TernaryVmHostBenchmark.Measure(image, 20, 1, 2, TernaryVmBenchmarkMode.Compare);
        Assert.HasCount(4, result.Trials);
        CollectionAssert.AreEqual(new[] { true, false, false, true }, result.Trials.Select(t => t.Profiled).ToArray());
        CollectionAssert.AreEqual(new[] { 1, 1, 2, 2 }, result.Trials.Select(t => t.Round).ToArray());
        Assert.AreEqual(4L, result.Execution.StepsExecuted);
        Assert.AreEqual(TernaryVmStopReason.Halted, result.Execution.StopReason);
        Assert.IsGreaterThan(0, result.OutputCharacters);
        Assert.AreEqual(64, result.OutputSha256.Length);
        foreach (var t in result.Trials)
            Assert.IsTrue(t.ElapsedTicks >= 0 && t.AllocatedBytes >= 0 && t.Gen0 >= 0 && t.Gen1 >= 0 && t.Gen2 >= 0);
    }
    /// <summary>Verifies statistics use median and nearest rank p95 behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StatisticsUseMedianAndNearestRankP95()
    {
        var samples = new[] { 4, 1, 3, 2 }.Select((n, i) =>
            new TernaryVmHostTrial(i + 1, false, Stopwatch.Frequency * n, n * 100, 0, 0, 0));
        var stats = TernaryVmHostStatistics.Calculate(samples, 5000);
        Assert.AreEqual(2500.0, stats.MedianMilliseconds);
        Assert.AreEqual(4000.0, stats.P95Milliseconds);
        Assert.AreEqual(250.0, stats.MedianAllocatedBytes);
        Assert.AreEqual(2000.0, stats.StepsPerSecond!.Value);
        Assert.IsNull(TernaryVmHostStatistics.Calculate([new(1, false, 0, 0, 0, 0, 0)], 1).StepsPerSecond);
    }
    /// <summary>Verifies failed and incomplete runs do not produce timing results behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedAndIncompleteRunsDoNotProduceTimingResults()
    {
        var image = new TernaryVmAssembler().Assemble("LI r0, 1\nHALT");
        Assert.ThrowsExactly<ArgumentException>(() => TernaryVmHostBenchmark.Measure(image, 1, 0, 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TernaryVmHostBenchmark.Measure(image, 10, 0, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TernaryVmHostBenchmark.Measure(image, 10, -1, 1));
        var result = TernaryVmHostBenchmark.Measure(image, 10, 0, 1);
        Assert.HasCount(1, result.Trials);
        Assert.IsFalse(result.Trials[0].Profiled);
    }
    /// <summary>Verifies cli validates benchmark options behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CliValidatesBenchmarkOptions()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, TernaryVmImageCodec.Serialize(new TernaryVmAssembler().Assemble("HALT")));
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["benchmark", path, "--warmup", "0", "--trials", "1", "--compare-profile"]));
            Assert.AreEqual(0, TernaryVmCli.MainEntry(["benchmark", path, "--warmup", "0", "--trials", "1", "--profile"]));
            Assert.AreEqual(2, TernaryVmCli.MainEntry(["benchmark", path, "--profile", "--compare-profile"]));
            Assert.AreEqual(2, TernaryVmCli.MainEntry(["benchmark", path, "--trials", "0"]));
            Assert.AreEqual(2, TernaryVmCli.MainEntry(["benchmark", path, "--warmup"]));
            Assert.AreEqual(2, TernaryVmCli.MainEntry(["benchmark", path, "--trials", "1", "--trials", "2"]));
        }
        finally { File.Delete(path); }
    }
}
