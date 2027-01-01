// Array growth research entry point: compare policies, memory pressure and reclamation against reference traces.
// Arguments select the experiment mode, a new output directory and the source revision label.
// Writes manifests, raw observations and summaries; rejects an existing directory to protect evidence.
// Guest step budgets and invariant culture are fixed here; each selected runner owns its measurement protocol.
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Triad.Language;
using Triad.TernaryAlu;
using Triad.TernaryVm;

const long TirInstructionBudget = 10_000_000;
const long VmInstructionBudget = 100_000_000;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length != 3 || (args[0] != "pilot" && args[0] != "standard" && args[0] != "pressure" && args[0] != "interleaved" && args[0] != "logical" && args[0] != "reclamation" && args[0] != "adaptive-pilot" && args[0] != "adaptive-expanded" && args[0] != "adaptive-legacy" && args[0] != "adaptive-timing" && args[0] != "float-adaptive-pilot" && args[0] != "float-adaptive-timing" && args[0] != "string-bulk-pilot" && args[0] != "string-bulk-standard" && args[0] != "string-bulk-timing" && args[0] != "string-bulk-pressure-pilot" && args[0] != "string-bulk-pressure-standard" && args[0] != "string-bulk-pressure-h1"))
    throw new ArgumentException("Usage: pilot|standard|pressure|interleaved|logical|reclamation|adaptive-pilot|adaptive-expanded|adaptive-legacy|adaptive-timing|float-adaptive-pilot|float-adaptive-timing|string-bulk-pilot|string-bulk-standard|string-bulk-timing|string-bulk-pressure-pilot|string-bulk-pressure-standard|string-bulk-pressure-h1 OUTPUT_DIRECTORY GIT_REVISION");
string output = Path.GetFullPath(args[1]);
if (Directory.Exists(output)) throw new IOException("Output directory already exists.");
Directory.CreateDirectory(output);
if (args[0] is "string-bulk-pressure-pilot" or "string-bulk-pressure-standard" or "string-bulk-pressure-h1")
{
    StringBulkResearch.RunPressure(output, args[2], args[0], TirInstructionBudget, VmInstructionBudget);
    return;
}
if (args[0] is "string-bulk-pilot" or "string-bulk-standard" or "string-bulk-timing")
{
    StringBulkResearch.Run(output, args[2], args[0], TirInstructionBudget, VmInstructionBudget);
    return;
}
if (args[0] is "float-adaptive-pilot" or "float-adaptive-timing")
{
    FloatAdaptivePressure.Run(output, args[2], TirInstructionBudget, VmInstructionBudget, args[0] == "float-adaptive-timing");
    return;
}
if (args[0] == "adaptive-pilot" || args[0] == "adaptive-expanded" || args[0] == "adaptive-legacy" || args[0] == "adaptive-timing")
{
    AdaptivePressure.Run(output, args[2], TirInstructionBudget, VmInstructionBudget, args[0] != "adaptive-pilot", args[0] != "adaptive-pilot" && args[0] != "adaptive-expanded", args[0] == "adaptive-timing");
    return;
}
if (args[0] == "reclamation")
{
    ReclamationPressure.Run(output, args[2], TirInstructionBudget, VmInstructionBudget);
    return;
}
if (args[0] is "interleaved" or "logical")
{
    InterleavedPressure.Run(output, args[2], TirInstructionBudget, VmInstructionBudget, args[0] == "logical");
    return;
}
if (args[0] == "pressure")
{
    RunPressure(output, args[2]);
    return;
}
int[] sizes = args[0] == "pilot" ? [243, 729, 730] : [243, 726, 729, 730, 1024, 2187, 2188, 4096, 6561, 10000];
string[] workloads = ["dense", "zero", "sparse", "oscillate", "burst"];
var rows = new List<Result>();
var options = new JsonSerializerOptions { WriteIndented = true };
File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(new
{
    revision = args[2], mode = args[0], sizes, workloads, schemaVersion = 3, trials = 7,
    runtime = RuntimeInformation.FrameworkDescription, os = RuntimeInformation.OSDescription,
    architecture = RuntimeInformation.ProcessArchitecture.ToString(), processors = Environment.ProcessorCount,
    staticReclamation = false, tirInstructionBudget = TirInstructionBudget, instructionBudget = VmInstructionBudget, timing = "Run only; fresh machine per trial; global warmup for each policy and workload; one local warmup; rotating configuration order"
}, options));
using var csv = new StreamWriter(Path.Combine(output, "results.csv"));
csv.WriteLine("workload,target,policy,final_length,model_capacity,measured_capacity,checksum,steps,requests,failures,noops,relocations,live_elements,examined,written,peak_logical_words,peak_frames,final_heap_frames,trial1_ms,trial2_ms,trial3_ms,trial4_ms,trial5_ms,trial6_ms,trial7_ms,median_ms,min_ms,max_ms,median_absolute_deviation_ms");
var policies = Enum.GetValues<ArrayGrowthPolicy>();
// Exercise every workload and policy before recording any timings.
foreach (string workload in workloads)
foreach (var policy in policies)
    RunCase(243, workload, policy, warmupOnly: true);
int group = 0;
foreach (int n in sizes)
foreach (string workload in workloads)
{
    for (int j = 0; j < policies.Length; j++)
        RunCase(n, workload, policies[(group + j) % policies.Length], warmupOnly: false);
    group++;
}
// Generate and run one workload of n elements under policy; compare the guest checksum, heap and
// counters with an independent list model. warmupOnly runs untimed checks instead of collecting a
// row.
void RunCase(int n, string workload, ArrayGrowthPolicy policy, bool warmupOnly)
{
    string value = workload switch { "zero" => "0", "sparse" => "(i % 729 == 0) ? 1 : 0", _ => "i + 1" };
    // Avoid conditional-expression syntax: sparse writes use a statement branch.
    string push = workload == "sparse" ? "if (i % 729 == 0) { a.push(1); } else { a.push(0); }" : $"a.push({value});";
    var reference = new List<long>();
    int capacity = 0, growth = 0;
    long moved = 0, written = 0, popped = 0;
    // Append v to the reference list, modeling growth capacity, relocation counts and nonzero
    // copied words before the append.
    void Push(long v)
    {
        if (reference.Count == capacity)
        {
            growth++; moved += reference.Count; written += reference.Count(x => x != 0);
            capacity = capacity == 0 ? 1 : policy switch
            {
                ArrayGrowthPolicy.ThreeHalves => (3 * capacity + 1) / 2,
                ArrayGrowthPolicy.Double => 2 * capacity,
                _ => 3 * capacity
            };
        }
        reference.Add(v);
    }
    // Remove the last modeled element and add its value to the accumulated pop checksum without
    // shrinking capacity.
    void Pop() { popped += reference[^1]; reference.RemoveAt(reference.Count - 1); }
    for (int i = 0; i < n; i++) Push(workload switch { "zero" => 0, "sparse" => i % 729 == 0 ? 1 : 0, _ => i + 1 });
    string extra = "";
    if (workload == "oscillate")
    {
        extra = $"i = 0; while (i < {n}) {{ sum = sum + a.pop; a.push(i + 1); i = i + 1; }}";
        for (int i = 0; i < n; i++) { Pop(); Push(i + 1); }
    }
    if (workload == "burst")
    {
        extra = $"while (i > {n / 2}) {{ sum = sum + a.pop; i = i - 1; }} while (i < {n}) {{ a.push(i + 2); i = i + 1; }}";
        while (reference.Count > n / 2) Pop();
        while (reference.Count < n) Push(reference.Count + 2);
    }
    long expected = popped;
    for (int i = 0; i < reference.Count; i++) expected += (i + 1L) * reference[i];
    string source = $"func main() -> ti<27> {{ var a: [ti<27>] = []; var i: ti<27> = 0; var sum: ti<27> = 0; while (i < {n}) {{ {push} i = i + 1; }} {extra} i = 0; while (i < {n}) {{ sum = sum + (i + 1) * a[i]; i = i + 1; }} return sum; }}";
    var image = TernaryVmBackend.Compile(TriadCompiler.CompileWithGrowingPush(source, policy).Validated,
        maxInstructions: TirInstructionBudget, expandedV5: true, expandedStaticReclamation: false).Image;
    if (warmupOnly)
    {
        for (int i = 0; i < 3; i++) Check(new ExpandedVmMachine(image));
        return;
    }
    var vm = new ExpandedVmMachine(image, profileGrowth: true);
    // Run the supplied fresh machine within the step budget and reject an unexpected stop or
    // checksum.
    void Check(ExpandedVmMachine machine)
    {
        var stop = machine.Run(VmInstructionBudget);
        if (stop != TernaryVmStopReason.Halted || DecodeWord(machine.Snapshot().Registers[0]) != expected)
            throw new InvalidOperationException($"Guest mismatch: {workload}/{n}/{policy}: stop={stop}, trap={machine.Trap}, steps={machine.MachineSteps}");
    }
    Check(vm);
    // Inspect both live handles and all retained elements in machine, rejecting any discrepancy
    // from the reference; return the observed capacity.
    long VerifyHeap(ExpandedVmMachine machine)
    {
        var literal = new ExpandedVmHandle(0, 1);
        var array = new ExpandedVmHandle(1, 1);
        // Read and decode word offset from handle h in the machine under inspection.
        long Read(ExpandedVmHandle h, int offset) => DecodeWord(machine.Heap.Read(h, offset));
        long actualCapacity = Read(array, 1);
        if (machine.Heap.LiveCount != 2 || machine.Heap.LiveWords != capacity + 6 ||
            Read(literal, 0) != 0 || Read(literal, 1) != 0 || Read(literal, 2) != 27 ||
            Read(array, 0) != reference.Count || actualCapacity != capacity || Read(array, 2) != 27)
            throw new InvalidOperationException($"Heap metadata mismatch: {workload}/{n}/{policy}");
        for (int i = 0; i < reference.Count; i++)
            if (Read(array, i + 3) != reference[i])
                throw new InvalidOperationException($"Heap payload mismatch: {workload}/{n}/{policy}/{i}");
        return actualCapacity;
    }
    long measuredCapacity = VerifyHeap(vm);
    var m = vm.GrowthMetrics!;
    if (m.Requests != growth || m.Relocations != growth || m.Failures != 0 || m.NoOps != 0 || m.LiveElementsRelocated != moved || m.NonzeroPayloadWordsWritten != written)
        throw new InvalidOperationException($"Counter mismatch: {workload}/{n}/{policy}");
    var warm = new ExpandedVmMachine(image);
    Check(warm);
    VerifyHeap(warm);
    double[] times = new double[7];
    for (int t = 0; t < times.Length; t++)
    {
        var timed = new ExpandedVmMachine(image);
        var watch = Stopwatch.StartNew();
        var stop = timed.Run(VmInstructionBudget);
        watch.Stop();
        if (stop != TernaryVmStopReason.Halted || timed.MachineSteps != vm.MachineSteps || DecodeWord(timed.Snapshot().Registers[0]) != expected)
            throw new InvalidOperationException($"Timing run diverged: {workload}/{n}/{policy}/trial {t + 1}: stop={stop}, trap={timed.Trap}, steps={timed.MachineSteps}");
        times[t] = watch.Elapsed.TotalMilliseconds;
        VerifyHeap(timed);
    }
    double median = times.Order().ElementAt(3);
    double mad = times.Select(t => Math.Abs(t - median)).Order().ElementAt(3);
    var row = new Result(workload, n, policy.ToString(), reference.Count, capacity, measuredCapacity, expected, vm.MachineSteps, m, vm.Snapshot().HeapFrames, times, median, times.Min(), times.Max(), mad);
    rows.Add(row);
    csv.WriteLine(string.Join(",", new object[] { workload,n,policy,reference.Count,capacity,measuredCapacity,expected,vm.MachineSteps,m.Requests,m.Failures,m.NoOps,m.Relocations,m.LiveElementsRelocated,m.PayloadWordsExamined,m.NonzeroPayloadWordsWritten,m.PeakLogicalHeapWords,m.PeakAllocatedFrames,row.FinalHeapFrames,times[0],times[1],times[2],times[3],times[4],times[5],times[6],row.MedianMs,row.MinMs,row.MaxMs,row.MedianAbsoluteDeviationMs }));
    csv.Flush();
    File.WriteAllText(Path.Combine(output, "results.json"), JsonSerializer.Serialize(rows, options));
    Console.WriteLine($"{workload}/{n}/{policy}: verified ({rows.Count})");
}
// Separate deterministic experiment; no host timing comparisons with padded images.
static void RunPressure(string output, string revision)
{
    const long tirBudget = 10_000_000, vmBudget = 100_000_000;
    int[] targets = [726, 729, 730, 2187, 2188, 10000];
    string[] distributions = ["dense", "sparse", "zero"];
    var options = new JsonSerializerOptions { WriteIndented = true };
    File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(new
    {
        revision, mode = "pressure", schemaVersion = 1, targets, distributions,
        tirBudget, vmBudget, staticReclamation = false,
        pageWords = ExpandedVmMemoryProfile.PageWords, totalFrames = ExpandedVmMemoryProfile.FrameCount,
        method = "Unreachable HALT padding; ascending exhaustive budgets through first success; available frames include stack and heap"
    }, options));
    var rows = new List<PressureResult>();
    var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
    foreach (int n in targets)
    foreach (string workload in distributions)
    foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
    {
        // Return the deterministic workload value for zero-based index i (zero, sparse stride hit
        // or increasing dense value).
        long Value(int i) => workload == "zero" ? 0 : workload == "sparse" ? (i % 729 == 0 ? 1 : 0) : i + 1;
        string push = workload == "sparse" ? "if (i % 729 == 0) { a.push(1); } else { a.push(0); }" : workload == "zero" ? "a.push(0);" : "a.push(i + 1);";
        string source = $"func main() -> ti<27> {{ var a: [ti<27>] = []; var i: ti<27> = 0; var sum: ti<27> = 0; while (i < {n}) {{ {push} i = i + 1; }} i = 0; while (i < {n}) {{ sum = sum + (i + 1) * a[i]; i = i + 1; }} return sum; }}";
        var image = TernaryVmBackend.Compile(TriadCompiler.CompileWithGrowingPush(source, policy).Validated,
            maxInstructions: tirBudget, expandedV5: true, expandedStaticReclamation: false).Image;
        long expected = Enumerable.Range(0, n).Sum(i => (i + 1L) * Value(i));
        // Return the next capacity from c using the selected policy, starting at one for an empty
        // array.
        int Next(int c) => c == 0 ? 1 : policy switch
        {
            ArrayGrowthPolicy.ThreeHalves => (3 * c + 1) / 2,
            ArrayGrowthPolicy.Double => 2 * c,
            _ => 3 * c
        };
        int finalCapacity = 0;
        while (finalCapacity < n) finalCapacity = Next(finalCapacity);
        var control = new ExpandedVmMachine(image, profileGrowth: true);
        if (control.Run(vmBudget) != TernaryVmStopReason.Halted || DecodeWord(control.Snapshot().Registers[0]) != expected)
            throw new InvalidOperationException("Unconstrained control failed.");
        int upper = control.GrowthMetrics!.PeakAllocatedFrames - control.Snapshot().ImageFrames;
        bool success = false;
        for (int budget = 0; budget <= upper + 2; budget++)
        {
            int words = (ExpandedVmMemoryProfile.FrameCount - budget) * ExpandedVmMemoryProfile.PageWords;
            var padded = new TernaryVmImage(image.Words.Concat(Enumerable.Repeat(halt, words - image.Words.Count)), image.EntryPoint, 5);
            var vm = new ExpandedVmMachine(padded, profileGrowth: true);
            if (vm.Snapshot().FreeFrames != budget) throw new InvalidOperationException("Frame budget mismatch.");
            var stop = vm.Run(vmBudget);
            var snapshot = vm.Snapshot();
            var metrics = vm.GrowthMetrics!;
            success = stop == TernaryVmStopReason.Halted;
            if (!success && (stop != TernaryVmStopReason.Trapped || vm.Trap != TernaryVmTrap.MemoryLimitExceeded))
                throw new InvalidOperationException($"Unexpected stop: {workload}/{n}/{policy}/{budget}: {stop}/{vm.Trap}");
            long? length = null, capacity = null;
            string check = "not-applicable";
            long selector = DecodeWord(snapshot.Registers[5]);
            var handle = new ExpandedVmHandle(1, 1);
            // Only inspect fully initialized arrays on successful execution or faults in their mutation services.
            bool mutationFault = !success && (selector == 3651 || selector == 3649) &&
                vm.Heap.TryGetLiveHandle(snapshot.Registers[0], out var faultHandle, out _) && faultHandle == handle;
            if (success || mutationFault)
            {
                long tag = DecodeWord(vm.Heap.Read(handle, 2));
                if (success || tag == 27)
                {
                    long len = DecodeWord(vm.Heap.Read(handle, 0));
                    long cap = DecodeWord(vm.Heap.Read(handle, 1));
                    int model = 0;
                    for (long k = 0; k < metrics.Relocations; k++) model = Next(model);
                    if (len < 0 || len > n || cap != model || len > cap || tag != 27 || vm.Heap.LiveCount != 2 || vm.Heap.LiveWords != cap + 6)
                        throw new InvalidOperationException("Pressure heap metadata mismatch.");
                    for (int i = 0; i < len; i++)
                        if (DecodeWord(vm.Heap.Read(handle, i + 3)) != Value(i)) throw new InvalidOperationException("Pressure payload mismatch.");
                    length = len; capacity = cap; check = "prefix-and-capacity-verified";
                    if (success && (len != n || cap != finalCapacity || DecodeWord(snapshot.Registers[0]) != expected))
                        throw new InvalidOperationException("Pressure result mismatch.");
                }
            }
            rows.Add(new(workload, n, policy.ToString(), budget, success, vm.Trap?.ToString(), selector,
                snapshot.AccessFault?.ToString(), snapshot.MachineSteps, snapshot.FreeFrames, snapshot.HeapFrames,
                length, capacity, check, metrics));
            File.WriteAllText(Path.Combine(output, "pressure.json"), JsonSerializer.Serialize(rows, options));
            if (success) { Console.WriteLine($"{workload}/{n}/{policy}: minimum {budget} frames"); break; }
        }
        if (!success) throw new InvalidOperationException($"No successful budget: {workload}/{n}/{policy}");
    }
}

// Decode the public balanced-trit representation without relying on VM internals.
static long DecodeWord(TritNumber word)
{
    long result = 0;
    for (int position = word.Width - 1; position >= 0; position--)
        result = checked(result * 3 + word.GetDigit(position));
    return result;
}

/// <summary>
/// Stores a verified workload result, modeled and measured capacity, checksum, growth counters,
/// heap frames and the raw and summarized host timing samples.
/// </summary>
/// <param name="Workload">Workload pattern label.</param>
/// <param name="Target">Initial append count.</param>
/// <param name="Policy">Selected fixed growth policy.</param>
/// <param name="FinalLength">Expected final count from the list model.</param>
/// <param name="ModelCapacity">Expected capacity in elements.</param>
/// <param name="MeasuredCapacity">Observed guest capacity in elements.</param>
/// <param name="Checksum">Verified weighted guest checksum.</param>
/// <param name="Steps">Guest execution step count.</param>
/// <param name="Metrics">Profiled growth counters.</param>
/// <param name="FinalHeapFrames">Resident heap frames at halt.</param>
/// <param name="TrialsMs">Raw unprofiled run durations in milliseconds.</param>
/// <param name="MedianMs">Median trial duration in milliseconds.</param>
/// <param name="MinMs">Minimum trial duration in milliseconds.</param>
/// <param name="MaxMs">Maximum trial duration in milliseconds.</param>
/// <param name="MedianAbsoluteDeviationMs">Median absolute deviation from the timing median, in milliseconds.</param>
record Result(string Workload, int Target, string Policy, int FinalLength, int ModelCapacity, long MeasuredCapacity, long Checksum, long Steps, ExpandedVmGrowthMetrics Metrics, int FinalHeapFrames, double[] TrialsMs, double MedianMs, double MinMs, double MaxMs, double MedianAbsoluteDeviationMs);

/// <summary>
/// Stores one constrained-frame attempt including stop/fault details, heap observations,
/// verification and growth counters.
/// </summary>
/// <param name="Workload">Payload distribution label.</param>
/// <param name="Target">Append count.</param>
/// <param name="Policy">Fixed growth policy name.</param>
/// <param name="AvailableFrames">Physical frame budget available after image placement.</param>
/// <param name="Success">Whether the guest halted successfully.</param>
/// <param name="Trap">Guest trap name when trapped.</param>
/// <param name="Selector">System call selector read at the terminal state.</param>
/// <param name="AccessFault">Access failure classification if present.</param>
/// <param name="Steps">Guest steps at stop.</param>
/// <param name="FreeFrames">Unallocated physical frames at stop.</param>
/// <param name="HeapFrames">Resident heap frames at stop.</param>
/// <param name="Length">Observed array length if readable.</param>
/// <param name="Capacity">Observed capacity in elements if readable.</param>
/// <param name="Verification">Classification of the verification performed.</param>
/// <param name="Metrics">Profiled growth counters.</param>
record PressureResult(string Workload, int Target, string Policy, int AvailableFrames, bool Success, string? Trap, long Selector, string? AccessFault, long Steps, int FreeFrames, int HeapFrames, long? Length, long? Capacity, string Verification, ExpandedVmGrowthMetrics Metrics);
