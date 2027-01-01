using System.Text.Json;
using Triad.Language;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

/// <summary>
/// Measures interleaved array growth under constrained frame or logical heap budgets and validates
/// each committed append against a reference model.
/// </summary>
internal static class InterleavedPressure
{
    /// <summary>
    /// Generates matched workloads, sweeps physical frame budgets or probes logical thresholds and
    /// records results.
    /// </summary>
    /// <param name="output">Existing experiment directory.</param>
    /// <param name="revision">Revision label for the manifest.</param>
    /// <param name="tirBudget">Maximum TIR instructions supplied to compilation.</param>
    /// <param name="vmBudget">Maximum guest steps per run.</param>
    /// <param name="logical">Select logical page replay instead of a physical frame sweep.</param>
    public static void Run(string output, string revision, long tirBudget, long vmBudget, bool logical)
    {
        int[] targets = [726, 729, 730, 2187, 2188, 10000];
        string[] workloads = ["equal", "asymmetric", "three", "mixed", "phased"];
        var policies = Enum.GetValues<ArrayGrowthPolicy>();
        const int page = ExpandedVmMemoryProfile.PageWords, frames = ExpandedVmMemoryProfile.FrameCount;
        // Serialize data as indented JSON to name within the experiment directory.
        void Save(string name, object data) =>
            File.WriteAllText(Path.Combine(output, name), JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
        Save("manifest.json", new { revision, mode = logical ? "logical" : "interleaved", schemaVersion = 1, targets, workloads,
            policies = policies.Select(p => p.ToString()), tirBudget, vmBudget, staticReclamation = false,
            pageWords = page, totalFrames = frames, method = logical ? "First-fit replay and adjacent guest heap page budgets" : "Unreachable HALT padding, ascending through first success" });
        var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
        using var log = new StreamWriter(Path.Combine(output, "attempts.jsonl")) { AutoFlush = true };
        using var summary = new StreamWriter(Path.Combine(output, "thresholds.csv")) { AutoFlush = true };
        summary.WriteLine(logical
            ? "Workload,Target,Policy,MinimumWords,MinimumPages,PeakLogicalWords,LiveWords,Failure,Completed,RequestWords,FreeWords,LargestGap"
            : "Workload,Target,Policy,MinimumFrames,PeakLogicalWords,LiveWords,Slack,Relocations,ElementsRelocated,Steps");
        int cases = 0, attempts = 0;
        foreach (int n in targets)
        foreach (string workload in workloads)
        {
            int chunk = (n + 2) / 3;
            string source = Source(workload, n, chunk);
            File.WriteAllText(Path.Combine(output, $"{workload}-{n}.triad"), source);
            var events = new List<(int Slot, int Value)>();
            for (int i = 0; i < n; i++)
            {
                events.Add((0, i + 1));
                if (workload != "asymmetric" || i % 3 == 0)
                    events.Add((workload == "phased" ? 1 + i / chunk : 1, workload == "mixed" ? 0 : 2 * (i + 1)));
                if (workload == "three") events.Add((2, 3 * (i + 1)));
            }
            int slots = events.Max(e => e.Slot) + 1;
            long checksum = events.Sum(e => (long)e.Value);
            foreach (var policy in policies)
            {
                var image = TernaryVmBackend.Compile(TriadCompiler.CompileWithGrowingPush(source, policy).Validated,
                    maxInstructions: tirBudget, expandedV5: true, expandedStaticReclamation: false).Image;
                int upper = Check(image, null);
                if (logical)
                {
                    var boundary = LogicalPressure.Predict(events, slots, workload == "phased", policy);
                    int pages = boundary.Pages;
                    var failure = boundary.Below;
                    var pass = boundary.At;
                    Require(Check(image, pages - 1, failure) < 0, "lower logical budget succeeded");
                    Require(Check(image, pages, pass) == upper, "working peak changed");
                    summary.WriteLine($"{workload},{n},{policy},{boundary.Words},{pages},{pass.PeakWords},{pass.LiveWords}," +
                        $"{failure.Outcome},{failure.Completed},{failure.RequestWords},{failure.FreeWords},{failure.LargestGap}");
                    Console.WriteLine($"{workload}/{n}/{policy}: {pages} pages, {failure.Outcome} one page below");
                    attempts += 2;
                    cases++;
                    continue;
                }
                bool found = false;
                for (int budget = 0; budget <= upper; budget++)
                {
                    int padding = (frames - budget) * page - image.Words.Count;
                    var padded = new TernaryVmImage(image.Words.Concat(Enumerable.Repeat(halt, padding)), image.EntryPoint, 5);
                    attempts++;
                    if (Check(padded, budget) < 0) continue;
                    Require(budget == upper, "threshold differs from control peak");
                    Console.WriteLine($"{workload}/{n}/{policy}: minimum {budget} frames");
                    found = true;
                    cases++;
                    break;
                }
                Require(found, "missing success");

                // Reject the current workload and policy if ok is false, including detail in the
                // failure message.
                void Require(bool ok, string detail)
                {
                    if (!ok) throw new InvalidOperationException($"{workload}/{n}/{policy}: {detail}");
                }

                // Execute program at the optional budget, compare contents, growth and accounting
                // against the append trace and optional replay, then return peak working frames or
                // -1 for an expected trap.
                int Check(TernaryVmImage program, int? budget, LogicalPressure.Replay? replay = null)
                {
                    int heapStart = (program.Words.Count + page - 1) / page * page;
                    int limit = replay == null ? ExpandedVmLayout.DefaultStackLimit :
                        heapStart + (budget.GetValueOrDefault() + 1) * page;
                    var vm = new ExpandedVmMachine(program, stackLimit: limit, profileGrowth: true);
                    int available = vm.Snapshot().FreeFrames;
                    if (replay == null)
                        Require(budget == null || available == budget, "initial budget");
                    else
                        Require(vm.Layout.GuardStart - vm.Layout.HeapStart == budget * page, "logical budget");
                    var stop = vm.Run(vmBudget);
                    var s = vm.Snapshot();
                    var m = vm.GrowthMetrics!;
                    bool success = stop == TernaryVmStopReason.Halted;
                    Require(success || (budget != null && stop == TernaryVmStopReason.Trapped &&
                        vm.Trap == TernaryVmTrap.MemoryLimitExceeded), $"budget {budget}: {stop}/{vm.Trap}");
                    int peak = m.PeakAllocatedFrames - s.ImageFrames;
                    Require(s.FreeFrames + s.StackFrames + s.HeapFrames == available &&
                        peak >= available - s.FreeFrames && peak <= available, "frame accounting");
                    int count = vm.Heap.LiveCount;
                    Require(count <= 2 * slots && (!success || count == 2 * slots), "handle count");
                    int[] lengths = new int[slots], capacities = new int[slots];
                    // Read the signed word at offset in heap handle id, using generation one for
                    // this allocation trace.
                    long Read(int id, int offset) => ToInt64(vm.Heap.Read(new ExpandedVmHandle(id, 1), offset));
                    bool partial = false;
                    for (int id = 0; id < count; id++)
                    {
                        long len = Read(id, 0), cap = Read(id, 1), tag = Read(id, 2);
                        partial = !success && id == count - 1 && tag == 0;
                        Require(tag == 27 || partial, "type tag");
                        Require(len >= 0 && len <= n && cap >= len && cap <= 3 * n, "array bounds");
                        if (id % 2 == 0 || partial) Require(len == 0 && cap == 0, "empty header");
                        if (id % 2 == 0) continue;
                        lengths[id / 2] = (int)len;
                        capacities[id / 2] = (int)cap;
                    }
                    Require(vm.Heap.LiveWords == count * 3 + capacities.Sum(), "logical words");
                    int done = lengths.Sum();
                    Require(done <= events.Count && (!success || done == events.Count), "append count");
                    int[] cursors = new int[slots], model = new int[slots];
                    long moves = 0, copied = 0;
                    // Advance the modeled capacity of slot k and accumulate the predicted
                    // relocation and copied element counts.
                    void Grow(int k)
                    {
                        int c = model[k];
                        copied += c;
                        moves++;
                        model[k] = c == 0 ? 1 : policy switch
                        {
                            ArrayGrowthPolicy.ThreeHalves => (3 * c + 1) / 2,
                            ArrayGrowthPolicy.Double => 2 * c,
                            ArrayGrowthPolicy.Triple => 3 * c,
                            _ => throw new InvalidOperationException()
                        };
                    }
                    for (int j = 0; j < done; j++)
                    {
                        var (k, value) = events[j];
                        Require(cursors[k] < lengths[k] && Read(2 * k + 1, 3 + cursors[k]) == value, $"append {j}");
                        if (model[k] == cursors[k]) Grow(k);
                        cursors[k]++;
                    }
                    string stage = success ? "halt" : "stack";
                    if (!success && s.AccessFault == null)
                    {
                        long selector = ToInt64(s.Registers[5]);
                        int id = ExpandedVmHandle.Unpack(s.Registers[0]).Identifier;
                        long offset = ToInt64(s.Registers[2]);
                        Require(id < count && (selector == 3649 || selector == 3651), "unexpected service");
                        if (selector == 3649 && offset < 3)
                        {
                            Require(id == count - 1 && partial, "initialization");
                            stage = "header";
                        }
                        else
                        {
                            Require(done < events.Count && id == 2 * events[done].Slot + 1, "fault target");
                            int k = id / 2;
                            if (selector == 3651)
                            {
                                Require(lengths[k] == model[k], "reserve with spare capacity");
                                stage = "reserve";
                            }
                            else
                            {
                                Require(offset == 3 + lengths[k], "payload offset");
                                if (lengths[k] == model[k]) Grow(k);
                                stage = "payload";
                            }
                        }
                    }
                    Require(model.SequenceEqual(capacities) && moves == m.Relocations &&
                        copied == m.LiveElementsRelocated && m.NoOps == 0 &&
                        m.Failures == (stage == "reserve" ? 1 : 0) && m.Requests == moves + m.Failures, "growth accounting");
                    long? result = success ? ToInt64(s.Registers[0]) : null;
                    Require(!success || result == checksum, "guest checksum");
                    if (replay != null)
                    {
                        Require(success == (replay.RequestWords == 0) && replay.Completed == done &&
                            replay.LiveWords == vm.Heap.LiveWords && replay.PeakWords == m.PeakLogicalHeapWords,
                            "logical replay mismatch");
                        Require(available - peak > budget.GetValueOrDefault(), "insufficient physical headroom");
                        if (!success)
                        {
                            Require(stage == "reserve" && ExpandedVmHandle.Unpack(s.Registers[0]) ==
                                new ExpandedVmHandle(2 * replay.Slot + 1, 1) &&
                                ToInt64(s.Registers[2]) + ExpandedVmMemoryProfile.ArrayHeaderWords == replay.RequestWords &&
                                replay.FreeWords == budget * page - vm.Heap.LiveWords, "logical fault mismatch");
                        }
                    }
                    var row = new { Workload = workload, Target = n, Policy = policy.ToString(),
                        Control = budget == null, AvailableFrames = available, Success = success, Trap = vm.Trap?.ToString(),
                        Stage = stage, AccessFault = s.AccessFault?.ToString(), s.MachineSteps, s.ImageFrames, s.StackFrames,
                        s.HeapFrames, s.FreeFrames, PeakWorkingFrames = peak, vm.Heap.LiveCount, vm.Heap.LiveWords,
                        vm.Heap.MappedPages, Lengths = lengths, Capacities = capacities, Completed = done,
                        Expected = checksum, Result = result, Metrics = m };
                    if (logical)
                        log.WriteLine(JsonSerializer.Serialize(new { Guest = row, HeapBudgetPages = budget, Replay = replay }));
                    else
                        log.WriteLine(JsonSerializer.Serialize(row));
                    if (!logical && success && budget != null)
                        summary.WriteLine($"{workload},{n},{policy},{budget},{m.PeakLogicalHeapWords},{vm.Heap.LiveWords},{capacities.Sum() - done},{moves},{copied},{s.MachineSteps}");
                    return success ? peak : -1;
                }
            }
        }
        Save("complete.json", new { cases, attempts });
    }

    /// <summary>
    /// Builds a TRIAD program for the selected interleaved append pattern with an integer checksum.
    /// </summary>
    /// <param name="workload">Equal, asymmetric, three, mixed or phased workload label.</param>
    /// <param name="n">Number of append rounds.</param>
    /// <param name="chunk">Rounds per phase for the phased workload.</param>
    /// <returns>Source text containing the complete entry function.</returns>
    internal static string Source(string workload, int n, int chunk)
    {
        const string a = "a.push(i + 1); sum = sum + a[i];";
        const string b = "b.push(2 * (i + 1)); sum = sum + b[j]; j = j + 1;";
        string second = workload switch
        {
            "asymmetric" => $"if (i % 3 == 0) {{ {b} }}",
            "mixed" => "b.push(0); sum = sum + b[i];",
            "three" => b + " c.push(3 * (i + 1)); sum = sum + c[i];",
            _ => b
        };
        string extra = workload == "three" ? "var c: [ti<27>] = [];" : "";
        string body = workload == "phased"
            ? $"while (i < {n}) {{ var b: [ti<27>] = []; var j: ti<27> = 0; while (j < {chunk}) {{ if (i < {n}) {{ {a} {b} i = i + 1; }} else {{ j = j + 1; }} }} }}"
            : $"var b: [ti<27>] = []; {extra} var j: ti<27> = 0; while (i < {n}) {{ {a} {second} i = i + 1; }}";
        return $"func main() -> ti<27> {{ var a: [ti<27>] = []; var i: ti<27> = 0; var sum: ti<27> = 0; {body} return sum; }}";
    }
}
