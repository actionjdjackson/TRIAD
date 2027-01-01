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
/// <param name="Round">One-based round number within the measured trial sequence.</param>
/// <param name="Profiled">Whether guest profiling was enabled.</param>
/// <param name="ElapsedTicks">Host Stopwatch ticks elapsed during Run.</param>
/// <param name="AllocatedBytes">Managed bytes allocated on the executing host thread during Run.</param>
/// <param name="Gen0">Generation-zero GC collection count delta.</param>
/// <param name="Gen1">Generation-one GC collection count delta.</param>
/// <param name="Gen2">Generation-two GC collection count delta.</param>
public sealed record TernaryVmHostTrial(int Round, bool Profiled, long ElapsedTicks,
    long AllocatedBytes, int Gen0, int Gen1, int Gen2)
{
    /// <summary>
    /// Elapsed host time in milliseconds derived from Stopwatch frequency.
    /// </summary>
    public double Milliseconds => ElapsedTicks * 1000.0 / Stopwatch.Frequency;
}

/// <summary>
/// Summarizes timing and allocation samples and optional guest steps-per-second throughput.
/// </summary>
/// <param name="MedianMilliseconds">Median measured host duration in milliseconds.</param>
/// <param name="P95Milliseconds">Nearest-rank 95th percentile host duration in milliseconds.</param>
/// <param name="MedianAllocatedBytes">Median host-thread allocated bytes.</param>
/// <param name="StepsPerSecond">Guest steps per second based on median duration, or null for zero duration.</param>
public sealed record TernaryVmHostStatistics(double MedianMilliseconds, double P95Milliseconds,
    double MedianAllocatedBytes, double? StepsPerSecond)
{
    /// <summary>
    /// Calculate aggregate host statistics for the supplied measured trials and guest step
    /// count.
    /// </summary>
    /// <param name="trials">Nonempty measured trial sequence for the desired configuration.</param>
    /// <param name="steps">Guest machine-step count per trial.</param>
    /// <returns>Median time, p95 time, median allocation and throughput.</returns>
    /// <exception cref="ArgumentException">No trial is supplied.</exception>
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
/// <param name="Execution">Reference VM run result used for equivalence checking.</param>
/// <param name="Heap">Final managed-heap diagnostics, or null when absent.</param>
/// <param name="OutputSha256">Uppercase SHA-256 digest of UTF-8 monitor output.</param>
/// <param name="OutputCharacters">UTF-16 code-unit length of monitor output.</param>
/// <param name="Trials">Read-only measured sample list, with warmups excluded.</param>
public sealed record TernaryVmHostBenchmarkResult(TernaryVmRunResult Execution,
    HeapDiagnostics? Heap, string OutputSha256, int OutputCharacters,
    IReadOnlyList<TernaryVmHostTrial> Trials)
{
    /// <summary>
    /// Whether trials selected the packed allocator implementation.
    /// </summary>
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
    /// <param name="image">Legacy image reused for independent fresh-machine executions.</param>
    /// <param name="maxSteps">Positive instruction-attempt budget for each run.</param>
    /// <param name="warmups">Number of warmup rounds from zero to 1000, excluded from samples.</param>
    /// <param name="trials">Number of measured rounds from one to 1000.</param>
    /// <param name="mode">Plain, profiled or alternating comparison configuration.</param>
    /// <param name="input">Monitor input supplied independently to each trial.</param>
    /// <param name="usePackedAllocator">Whether to use the experimental packed allocator.</param>
    /// <returns>Reference guest result, final heap diagnostics, output fingerprint and measured host samples.</returns>
    /// <exception cref="ArgumentException">Trials fail to terminate successfully or differ in guest state, output or diagnostics.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Trial configuration is outside the supported limits.</exception>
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
