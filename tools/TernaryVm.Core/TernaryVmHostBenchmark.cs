using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Triad.TernaryVm;

/// <summary>
/// Selects which profiled or unprofiled legacy VM trial configurations to measure.
/// </summary>
public enum TernaryVmBenchmarkMode { Plain, Profiled, Compare }

/// <summary>
/// Records one host timing, allocation and garbage collection sample with its round and
/// profiling mode.
/// </summary>
public sealed record TernaryVmHostTrial(int Round, bool Profiled, long ElapsedTicks,
    long AllocatedBytes, int Gen0, int Gen1, int Gen2)
{
    public double Milliseconds => ElapsedTicks * 1000.0 / Stopwatch.Frequency;
}

/// <summary>
/// Summarizes timing and allocation samples and optional guest steps-per-second throughput.
/// </summary>
public sealed record TernaryVmHostStatistics(double MedianMilliseconds, double P95Milliseconds,
    double MedianAllocatedBytes, double? StepsPerSecond)
{
    /// <summary>
    /// Calculate aggregate host statistics for the supplied measured trials and guest step
    /// count.
    /// </summary>
    public static TernaryVmHostStatistics Calculate(IEnumerable<TernaryVmHostTrial> trials, long steps)
    {
        var samples = trials.ToArray();
        if (samples.Length == 0) throw new ArgumentException("At least one trial is required.", nameof(trials));
        // Sort the sample and return its median, averaging the middle pair for even counts.
        static double Median(double[] values)
        {
            Array.Sort(values);
            return (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2;
        }
        double[] times = samples.Select(t => t.Milliseconds).Order().ToArray();
        double median = Median(times);
        return new(median, times[(int)Math.Ceiling(0.95 * times.Length) - 1],
            Median(samples.Select(t => (double)t.AllocatedBytes).ToArray()),
            median > 0 ? steps * 1000.0 / median : null);
    }
}

/// <summary>
/// Collects the reference execution, heap diagnostics, output fingerprint and measured host
/// trials.
/// </summary>
public sealed record TernaryVmHostBenchmarkResult(TernaryVmRunResult Execution,
    HeapDiagnostics? Heap, string OutputSha256, int OutputCharacters,
    IReadOnlyList<TernaryVmHostTrial> Trials)
{
    public bool UsePackedAllocator { get; init; }
}

/// <summary>
/// Runs repeatable legacy VM workloads and measures host execution overhead separately from
/// guest instruction counts.
/// </summary>
public static class TernaryVmHostBenchmark
{
    /// <summary>
    /// Warm up and measure independent executions, checking consistent results and output
    /// between configurations.
    /// </summary>
    public static TernaryVmHostBenchmarkResult Measure(TernaryVmImage image,
        long maxSteps = 100_000, int warmups = 2, int trials = 5,
        TernaryVmBenchmarkMode mode = TernaryVmBenchmarkMode.Plain, string input = "", bool usePackedAllocator = false)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(input);
        if (maxSteps < 1) throw new ArgumentOutOfRangeException(nameof(maxSteps));
        if (warmups is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(warmups));
        if (trials is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(trials));
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var samples = new List<TernaryVmHostTrial>();
        TernaryVmRunResult? baseline = null;
        HeapDiagnostics? baselineHeap = null;
        string? baselineOutput = null;
        IReadOnlyList<TritNumber>? baselineMemory = null;

        // Execute one fresh machine, recording host measurements only for a timed trial.
        void Execute(int round, bool profiled, bool measured)
        {
            using var reader = new StringReader(input);
            using var writer = new StringWriter(CultureInfo.InvariantCulture);
            var machine = new TernaryVmMachine(image, reader, writer, enableProfiling: profiled, usePackedAllocator: usePackedAllocator);
            // Setup, image parsing and output materialization are outside the timed region.
            // Guest formatting and writes to the in-memory sink remain inside Run.
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            var result = machine.Run(maxSteps);
            long elapsed = Stopwatch.GetTimestamp() - start;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            int d0 = GC.CollectionCount(0) - g0, d1 = GC.CollectionCount(1) - g1, d2 = GC.CollectionCount(2) - g2;
            if (result.StopReason != TernaryVmStopReason.Halted &&
                !(result.StopReason == TernaryVmStopReason.Exited && result.Snapshot.ExitCode == 0))
                throw new ArgumentException($"Benchmark did not complete successfully: {result.StopReason}, pc={result.Snapshot.ProgramCounter}, trap={result.Snapshot.Trap}.");
            var heap = machine.ManagedHeapDiagnostics;
            string output = writer.ToString();
            var memory = machine.Snapshot(true).Memory;
            if (baseline is null)
            {
                baseline = result; baselineHeap = heap; baselineOutput = output; baselineMemory = memory;
            }
            else if (baseline.StopReason != result.StopReason || baseline.StepsExecuted != result.StepsExecuted ||
                baseline.Snapshot.ProgramCounter != result.Snapshot.ProgramCounter ||
                baseline.Snapshot.StackPointer != result.Snapshot.StackPointer ||
                baseline.Snapshot.ExitCode != result.Snapshot.ExitCode ||
                !baseline.Snapshot.Registers.SequenceEqual(result.Snapshot.Registers) ||
                baseline.AluMetrics != result.AluMetrics || baseline.FloatMetrics != result.FloatMetrics ||
                baselineHeap != heap || !string.Equals(baselineOutput, output, StringComparison.Ordinal) ||
                !baselineMemory!.SequenceEqual(memory))
                throw new ArgumentException("Benchmark trials disagree on guest state, output or diagnostics.");
            if (profiled && machine.Profile!.MachineSteps != result.Snapshot.MachineSteps)
                throw new ArgumentException("Profiler step count differs from VM step count.");
            if (measured) samples.Add(new(round, profiled, elapsed, bytes, d0, d1, d2));
        }

        // Alternate order in comparison mode to reduce systematic ordering bias.
        for (int round = 0; round < warmups + trials; round++)
        {
            bool measured = round >= warmups;
            int number = measured ? round - warmups + 1 : round + 1;
            if (mode == TernaryVmBenchmarkMode.Compare)
            {
                bool first = round % 2 != 0;
                Execute(number, first, measured);
                Execute(number, !first, measured);
            }
            else Execute(number, mode == TernaryVmBenchmarkMode.Profiled, measured);
        }
        return new(baseline!, baselineHeap,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(baselineOutput!))),
            baselineOutput!.Length, samples.AsReadOnly()) { UsePackedAllocator = usePackedAllocator };
    }
}
