using System.Globalization;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

// The process entry point dispatches the legacy/expanded VM tool commands.
return TernaryVmCli.MainEntry(args);

/// <summary>
/// Provides command-line entry points for assembling, compiling, running and benchmarking
/// legacy and expanded VM images.
/// </summary>
public static class TernaryVmCli
{
    /// <summary>
    /// Route command-line arguments to the requested VM tool operation and return its process
    /// exit code.
    /// </summary>
    /// <param name="arguments">Command name followed by operation-specific file paths and flags; no executable name.</param>
    /// <returns>Zero success, one guest failure or limit, two command or input error.</returns>
    public static int MainEntry(string[] arguments)
    {
        if (arguments.Length == 0 || arguments[0] is "--help" or "-h")
        {
            PrintUsage();
            return arguments.Length == 0 ? 2 : 0;
        }

        try
        {
            return arguments[0] switch
            {
                "assemble" => Assemble(arguments),
                "compile" => Compile(arguments),
                "run" => Run(arguments),
                "benchmark" => Benchmark(arguments),
                _ => InvalidCommand()
            };
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or FormatException or ArgumentException
                or NotSupportedException or TriadException or TirValidationException or TirParseException)
        {
            Console.Error.WriteLine(exception.Message);
            return 2;
        }
    }

    /// <summary>
    /// Parse an assembly source file and write the encoded VM image.
    /// </summary>
    /// <param name="arguments">Assemble command, source path, -o destination and optional --image-version from one through six.</param>
    /// <returns>Zero after writing image, two for invalid command syntax.</returns>
    static int Assemble(string[] arguments)
    {
        if (arguments.Length is not (4 or 6) || arguments[2] != "-o")
            return InvalidCommand();

        int? version = null;
        int selectedVersion = 0;
        if (arguments.Length == 6 && (arguments[4] != "--image-version" ||
            !int.TryParse(arguments[5], NumberStyles.None, CultureInfo.InvariantCulture, out selectedVersion) ||
            selectedVersion is not (1 or 2 or 3 or 4 or 5 or 6)))
            return InvalidCommand();
        if (arguments.Length == 6) version = selectedVersion;
        string source = File.ReadAllText(arguments[1]);
        var image = new TernaryVmAssembler().Assemble(source, version);
        File.WriteAllText(arguments[3], TernaryVmImageCodec.Serialize(image));
        Console.Error.WriteLine($"Assembled {image.Words.Count} words to {arguments[3]}.");
        return 0;
    }

    /// <summary>
    /// Compile the supplied program through the selected VM backend and write the result.
    /// </summary>
    /// <param name="arguments">Compile command, input and -o destination, optional TIR budget and compatible VM profile/optimization flags listed by PrintUsage. M1 accepts only the TIR budget and last-use reclamation options.</param>
    /// <returns>Zero after writing image, two on invalid syntax; compilation errors propagate to MainEntry.</returns>
    static int Compile(string[] arguments)
    {
        if (arguments.Length < 4 || arguments[2] != "-o")
            return InvalidCommand();
        bool identities = false, m1 = false;
        long budget = 100_000;
        bool managed = false, owned = false, early = false, optimized = false, moving = false, edges = false, reuse = false, reuseReferences = false, compact = false, compactStaging = false, compactText = false, compactBuffer = false, budgetSet = false, monitorEntry = false, typedEntry = false, expandedV5 = false, expandedV6 = false, expandedStaticReclamation = false;
        for (int i = 4; i < arguments.Length; i++)
        {
            if (arguments[i] == "--m1" && !m1) m1 = true;
            else if (arguments[i] == "--expanded-v5" && !expandedV5 && !expandedV6) expandedV5 = true;
            else if (arguments[i] == "--expanded-v6" && !expandedV6 && !expandedV5) expandedV6 = true;
            else if (arguments[i] == "--string-array-identities" && !identities) identities = true;
            else if (arguments[i] == "--expanded-static-reclamation" && !expandedStaticReclamation) expandedStaticReclamation = true;
            else if (arguments[i] == "--monitor-entry" && !monitorEntry) monitorEntry = true;
            else if (arguments[i] == "--typed-entry" && !typedEntry) typedEntry = true;
            else if (arguments[i] == "--managed-heap" && !managed) managed = true;
            else if (arguments[i] == "--ownership-slots" && !owned) owned = true;
            else if (arguments[i] == "--last-use-reclamation" && !early) early = true;
            else if (arguments[i] == "--optimize-ownership" && !optimized) optimized = true;
            else if (arguments[i] == "--move-ownership" && !moving) moving = true;
            else if (arguments[i] == "--optimize-edges" && !edges) edges = true;
            else if (arguments[i] == "--reuse-scalar-slots" && !reuse) reuse = true;
            else if (arguments[i] == "--reuse-reference-slots" && !reuseReferences) reuseReferences = true;
            else if (arguments[i] == "--compact-references" && !compact) compact = true;
            else if (arguments[i] == "--compact-staging" && !compactStaging) compactStaging = true;
            else if (arguments[i] == "--compact-text" && !compactText) compactText = true;
            else if (arguments[i] == "--compact-buffer" && !compactBuffer) compactBuffer = true;
            else if ((arguments[i] is "--tir-max-steps" or "--tir-budget") && !budgetSet && i + 1 < arguments.Length &&
                long.TryParse(arguments[++i], NumberStyles.None, CultureInfo.InvariantCulture, out budget) &&
                budget >= 1 && budget <= TernaryVmBackend.MaximumTirBudget) budgetSet = true;
            else return InvalidCommand();
        }
        if (m1 && arguments.Length != (budgetSet ? 7 : 5) + (early ? 1 : 0))
            throw new ArgumentException("--m1 accepts only --last-use-reclamation and an optional TIR budget.");
        string input = Path.GetFullPath(arguments[1]), output = Path.GetFullPath(arguments[3]);
        if (string.Equals(input, output, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Input and output must differ.");
        if (identities && !(expandedV5 || expandedV6))
            throw new ArgumentException("--string-array-identities requires --expanded-v5 or --expanded-v6.");
        ValidatedProgram program;
        if (string.Equals(Path.GetExtension(input), ".tir", StringComparison.OrdinalIgnoreCase))
            program = TirParser.ParseAndValidate(File.ReadAllText(input), input);
        else
        {
            var compilation = identities
                ? TriadCompiler.CompileWithStringArrayIdentities(File.ReadAllText(input), input,
                    name => File.ReadAllText(Path.Combine(Path.GetDirectoryName(input)!, name + ".triad")))
                : TriadCompiler.CompileFile(input);
            if (compilation.Target is not null)
                throw new NotSupportedException("VM compilation requires unannotated source; existing @target names select other backends.");
            program = compilation.Validated;
        }
        if (m1)
        {
            string image = M1ScalarBackend.Compile(program, budget, early);
            File.WriteAllText(output, image);
            Console.Error.WriteLine($"Compiled M1 image to {output}.");
            return 0;
        }
        var artifact = TernaryVmBackend.Compile(program, budget, managed, owned, early, optimized, moving, edges, reuse, reuseReferences, compact, compactStaging, compactText, compactBuffer, monitorEntry, typedEntry, expandedV5, expandedStaticReclamation,
            enableAdaptivePush: identities, enableStringServices: identities,
            enableStringOwnership: identities, enableStringArrays: identities,
            enableStringArrayBulkMutation: identities, enableStringArrayIdentities: identities, expandedV6: expandedV6);
        File.WriteAllText(output, TernaryVmImageCodec.Serialize(artifact.Image));
        Console.Error.WriteLine($"Compiled {artifact.Image.Words.Count} words; {artifact.StackWords} stack words.");
        return 0;
    }

    /// <summary>
    /// Parse execution options, load an image, run its machine and report the result or
    /// architectural trap.
    /// </summary>
    /// <param name="arguments">Run command and image path, optional positive machine step limit, legacy profiling/packed allocator, expanded identity flag or legacy entry tokens after --.</param>
    /// <returns>Zero on HALT or zero exit; one on trap, limit or nonzero guest exit; two for invalid syntax.</returns>
    static int Run(string[] arguments)
    {
        if (arguments.Length < 2)
            return InvalidCommand();

        long maxSteps = 100_000;
        bool profiling = false, maxStepsSet = false, packedAllocator = false, identities = false;
        string[]? entryTokens = null;
        for (int i = 2; i < arguments.Length; i++)
        {
            if (arguments[i] == "--")
            {
                entryTokens = arguments[(i + 1)..];
                if (entryTokens.Any(token => token.Contains('\r') || token.Contains('\n')))
                    throw new ArgumentException("Line-based VM argument tokens cannot contain newlines.");
                break;
            }
            if (arguments[i] == "--string-array-identities" && !identities) identities = true;
            else if (arguments[i] == "--profile" && !profiling) profiling = true;
            else if (arguments[i] == "--packed-allocator" && !packedAllocator) packedAllocator = true;
            else if (arguments[i] == "--max-steps" && !maxStepsSet && i + 1 < arguments.Length &&
                long.TryParse(arguments[++i], NumberStyles.None, CultureInfo.InvariantCulture, out maxSteps) &&
                maxSteps >= 1) maxStepsSet = true;
            else return InvalidCommand();
        }

        var image = TernaryVmImageCodec.Parse(File.ReadAllText(arguments[1]));
        if (identities && image.Version is not (5 or 6))
            throw new NotSupportedException("--string-array-identities requires a v5 or v6 image.");
        if (image.Version is 5 or 6)
        {
            if (profiling || packedAllocator || entryTokens is not null)
                throw new NotSupportedException($"Expanded v{image.Version} does not support legacy run profiles or entry arguments.");
            var expanded = new ExpandedVmMachine(image,
                enableAdaptivePush: identities, enableStringServices: identities,
                enableStringOwnership: identities, enableStringArrays: identities,
                enableStringArrayBulkMutation: identities, enableStringArrayIdentities: identities);
            var stop = expanded.Run(maxSteps);
            var snapshot = expanded.Snapshot();
            if (stop == TernaryVmStopReason.Halted)
            {
                Console.Error.WriteLine($"HALT result={FormatResult(image, snapshot.Registers[0], image.ResultFormat is TernaryVmResultFormat.Complex or TernaryVmResultFormat.ComplexP ? snapshot.Registers[1] : null)} steps={snapshot.MachineSteps}");
                return 0;
            }
            if (stop == TernaryVmStopReason.Trapped)
                Console.Error.WriteLine($"TRAP {snapshot.Trap} at pc={snapshot.ProgramCounter}");
            else Console.Error.WriteLine($"INSTRUCTION LIMIT reached at pc={snapshot.ProgramCounter}");
            return 1;
        }
        using TextReader? entryInput = entryTokens is null ? null : new StringReader(
            entryTokens.Length.ToString(CultureInfo.InvariantCulture) + "\n" + string.Join("\n", entryTokens) + "\n");
        var machine = new TernaryVmMachine(image, entryInput ?? Console.In, Console.Out, enableProfiling: profiling, usePackedAllocator: packedAllocator);
        TernaryVmRunResult result = machine.Run(maxSteps);
        if (packedAllocator) Console.Error.WriteLine("ALLOCATOR kind=packed");
        if (machine.Profile is { } profile) PrintProfile(profile);
        if (machine.MetadataProfile is { } metadata)
            Console.Error.WriteLine(FormattableString.Invariant($"METADATA globalReads={metadata.GlobalReads} globalWrites={metadata.GlobalWrites} descriptorReads={metadata.DescriptorReads} descriptorWrites={metadata.DescriptorWrites} totalReads={metadata.TotalReads} totalWrites={metadata.TotalWrites} shiftReads={metadata.ShiftReads} shiftWrites={metadata.ShiftWrites} clearedWords={metadata.ClearedWords} initializationWrites={metadata.InitializationWrites} activeWords={metadata.ActiveWords} peakActiveWords={metadata.PeakActiveWords} reservedWords={metadata.ReservedWords}"));
        if (machine.MetadataAlgorithmProfile is { } algorithm)
        {
            Console.Error.WriteLine(FormattableString.Invariant($"METADATA algorithm firstFitIterations={algorithm.FirstFitIterations} handleLookupIterations={algorithm.HandleLookupIterations} liveWordIterations={algorithm.LiveWordIterations} liveSpanIterations={algorithm.LiveSpanIterations} diagnosticIterations={algorithm.DiagnosticIterations} snapshotIterations={algorithm.SnapshotIterations} validationIterations={algorithm.ValidationIterations} generationComparisons={algorithm.GenerationComparisons} splits={algorithm.Splits} mergeLeft={algorithm.MergeLeft} mergeRight={algorithm.MergeRight} referenceUpdates={algorithm.ReferenceUpdates} shiftedDescriptors={algorithm.ShiftedDescriptors}"));
            foreach (var op in algorithm.Operations)
                Console.Error.WriteLine(FormattableString.Invariant($"METADATA operation {op.Name} calls={op.Calls} reads={op.Reads} writes={op.Writes}"));
        }
        if (machine.MetadataAluProfile is { } alu)
        {
            PrintMetadataAlu("METADATA alu", alu.Total);
            foreach (var op in alu.Operations) PrintMetadataAlu($"METADATA aluOperation {op.Name}", op.Work);
        }
        if (machine.ManagedHeapDiagnostics is { } heap)
            Console.Error.WriteLine($"HEAP live={heap.LiveWords} pinned={heap.PinnedWords} peak={heap.PeakLiveWords} allocations={heap.Allocations} reclaimed={heap.Reclamations} largestFree={heap.LargestFreeBlock}");
        switch (result.StopReason)
        {
            case TernaryVmStopReason.Halted:
                string programResult = FormatResult(image, result.Result);
                Console.Error.WriteLine($"HALT result={programResult} steps={result.Snapshot.MachineSteps}");
                return 0;
            case TernaryVmStopReason.Exited:
                Console.Error.WriteLine($"EXIT code={result.Snapshot.ExitCode} steps={result.Snapshot.MachineSteps}");
                return result.Snapshot.ExitCode == 0 ? 0 : 1;
            case TernaryVmStopReason.Trapped:
                Console.Error.WriteLine($"TRAP {result.Snapshot.Trap} at pc={result.Snapshot.ProgramCounter}");
                return 1;
            case TernaryVmStopReason.VmInstructionLimit:
                Console.Error.WriteLine($"INSTRUCTION LIMIT reached at pc={result.Snapshot.ProgramCounter}");
                return 1;
            default:
                throw new InvalidOperationException($"Unexpected VM stop reason {result.StopReason}.");
        }
    }

    /// <summary>
    /// Print modeled packed-metadata ALU work with the supplied output prefix.
    /// </summary>
    /// <param name="prefix">Diagnostic line prefix identifying total or operation-specific metadata work.</param>
    /// <param name="work">Modeled packed allocator ALU work counters to emit to stderr.</param>
    static void PrintMetadataAlu(string prefix, PackedHeapAluWork work) =>
        Console.Error.WriteLine(FormattableString.Invariant($"{prefix} descriptorEncodes={work.DescriptorEncodes} descriptorDecodes={work.DescriptorDecodes} descriptorValidations={work.DescriptorValidations} wordValidations={work.WordValidations} fieldExtractions={work.FieldExtractions} extractedTrits={work.ExtractedTrits} fieldInsertions={work.FieldInsertions} insertedTrits={work.InsertedTrits} limbEncodes={work.LimbEncodes} encodedTrits={work.EncodedTrits} limbDecodes={work.LimbDecodes} decodedTrits={work.DecodedTrits} referenceArithmetic={work.ReferenceArithmetic} generationArithmetic={work.GenerationArithmetic} counterArithmetic={work.CounterArithmetic}"));

    /// <summary>
    /// Run repeatable host VM timing trials under the requested configuration and report
    /// their statistics.
    /// </summary>
    /// <param name="arguments">Benchmark command and image path, warmup/trial counts, step limit, optional input file, allocator and profiling mode.</param>
    /// <returns>Zero after successful equivalent trials and diagnostic output, two on invalid syntax.</returns>
    static int Benchmark(string[] arguments)
    {
        if (arguments.Length < 2) return InvalidCommand();
        long maxSteps = 100_000;
        int warmups = 2, trials = 5;
        var mode = TernaryVmBenchmarkMode.Plain;
        string input = "";
        bool packedAllocator = false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 2; i < arguments.Length; i++)
        {
            string option = arguments[i];
            if (!seen.Add(option)) return InvalidCommand();
            switch (option)
            {
                case "--packed-allocator": packedAllocator = true; break;
                case "--profile" when mode == TernaryVmBenchmarkMode.Plain:
                    mode = TernaryVmBenchmarkMode.Profiled; break;
                case "--compare-profile" when mode == TernaryVmBenchmarkMode.Plain:
                    mode = TernaryVmBenchmarkMode.Compare; break;
                case "--max-steps" when i + 1 < arguments.Length &&
                    long.TryParse(arguments[++i], NumberStyles.None, CultureInfo.InvariantCulture, out maxSteps) && maxSteps > 0:
                    break;
                case "--warmup" when i + 1 < arguments.Length &&
                    int.TryParse(arguments[++i], NumberStyles.None, CultureInfo.InvariantCulture, out warmups) && warmups is >= 0 and <= 1000:
                    break;
                case "--trials" when i + 1 < arguments.Length &&
                    int.TryParse(arguments[++i], NumberStyles.None, CultureInfo.InvariantCulture, out trials) && trials is >= 1 and <= 1000:
                    break;
                case "--input" when i + 1 < arguments.Length:
                    input = File.ReadAllText(arguments[++i]); break;
                default: return InvalidCommand();
            }
        }
        var image = TernaryVmImageCodec.Parse(File.ReadAllText(arguments[1]));
        var result = TernaryVmHostBenchmark.Measure(image, maxSteps, warmups, trials, mode, input, usePackedAllocator: packedAllocator);
        if (result.UsePackedAllocator) Console.Error.WriteLine("ALLOCATOR kind=packed");
        // Emit a benchmark report line with invariant formatting.
        void Report(FormattableString line) => Console.Error.WriteLine(FormattableString.Invariant(line));
        Report($"BENCHMARK runtime={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} arch={System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} os={System.Runtime.InteropServices.RuntimeInformation.OSDescription} serverGC={System.Runtime.GCSettings.IsServerGC} stopwatchHz={System.Diagnostics.Stopwatch.Frequency}");
        string programResult = result.Execution.StopReason == TernaryVmStopReason.Halted ? FormatResult(image, result.Execution.Result) : "n/a";
        Report($"BENCHMARK warmups={warmups} trials={trials} steps={result.Execution.StepsExecuted} stop={result.Execution.StopReason} result={programResult} exit={result.Execution.Snapshot.ExitCode} outputChars={result.OutputCharacters} outputSha256={result.OutputSha256}");
        foreach (var sample in result.Trials)
            Report($"BENCHMARK trial={sample.Round} profile={sample.Profiled} ticks={sample.ElapsedTicks} ms={sample.Milliseconds:R} allocatedBytes={sample.AllocatedBytes} gen0={sample.Gen0} gen1={sample.Gen1} gen2={sample.Gen2}");
        foreach (var group in result.Trials.GroupBy(t => t.Profiled).OrderBy(g => g.Key))
        {
            var stats = TernaryVmHostStatistics.Calculate(group, result.Execution.StepsExecuted);
            Report($"BENCHMARK summary profile={group.Key} medianMs={stats.MedianMilliseconds:R} p95Ms={stats.P95Milliseconds:R} medianAllocatedBytes={stats.MedianAllocatedBytes:R} stepsPerSecond={stats.StepsPerSecond:R}");
        }
        if (mode == TernaryVmBenchmarkMode.Compare)
        {
            double plain = TernaryVmHostStatistics.Calculate(result.Trials.Where(t => !t.Profiled), result.Execution.StepsExecuted).MedianMilliseconds;
            double profiled = TernaryVmHostStatistics.Calculate(result.Trials.Where(t => t.Profiled), result.Execution.StepsExecuted).MedianMilliseconds;
            if (plain > 0) Report($"BENCHMARK profileOverheadPercent={(profiled / plain - 1) * 100:R}");
        }
        if (result.Heap is { } heap)
            Report($"HEAP live={heap.LiveWords} pinned={heap.PinnedWords} peak={heap.PeakLiveWords} allocations={heap.Allocations} reclaimed={heap.Reclamations} largestFree={heap.LargestFreeBlock}");
        Console.Error.WriteLine("BENCHMARK equivalence=PASSED");
        return 0;
    }

    /// <summary>
    /// Print the VM's accumulated instruction and memory profiling counters.
    /// </summary>
    /// <param name="profile">Detached legacy VM profile with occurrence, transfer, routing and allocator counters; emits invariant diagnostic lines to stderr.</param>
    static void PrintProfile(TernaryVmProfile profile)
    {
        Console.Error.WriteLine(FormattableString.Invariant($"PROFILE steps={profile.MachineSteps} fetchFaults={profile.FetchFaults} decodeFaults={profile.DecodeFaults} taken={profile.BranchTaken} notTaken={profile.BranchNotTaken} packs={profile.HandlePacks} unpacks={profile.HandleUnpacks}"));
        // Print a named profiling category and its individual counter values.
        void Print<TKey>(string category, IReadOnlyDictionary<TKey, long> counts) where TKey : notnull
        {
            foreach (var pair in counts.OrderBy(p => p.Key))
                Console.Error.WriteLine(FormattableString.Invariant($"PROFILE {category} {pair.Key}={pair.Value}"));
        }
        Print("opcode", profile.Opcodes);
        Print("field", profile.FieldFunctions);
        Print("float", profile.FloatFunctions);
        Print("sys", profile.SystemCalls);
        Print("selector", profile.ExtendedSelectors);
        var w = profile.Work;
        Console.Error.WriteLine(FormattableString.Invariant($"PROFILE memory fetch={w.FetchWords} guestRead={w.GuestReadWords} guestWrite={w.GuestWriteWords} stackRead={w.StackReadWords} stackWrite={w.StackWriteWords} monitorRead={w.MonitorReadWords} monitorWrite={w.MonitorWriteWords} totalRead={w.TotalReadWords} totalWrite={w.TotalWriteWords}"));
        Console.Error.WriteLine(FormattableString.Invariant($"PROFILE memorySubset initialized={w.InitializationWords} copied={w.CopyPayloadWords} reclaimed={w.ReclamationWords}"));
        Console.Error.WriteLine(FormattableString.Invariant($"PROFILE routing extractTrits={w.GuestExtractTrits} insertTrits={w.GuestInsertTrits} packTrits={w.HandlePackTrits} unpackTrits={w.HandleUnpackTrits}"));
        Console.Error.WriteLine(FormattableString.Invariant($"PROFILE allocator init={w.AllocatorInitCalls} allocate={w.AllocatorAllocateCalls} size={w.AllocatorSizeCalls} retain={w.AllocatorRetainCalls} release={w.AllocatorReleaseCalls} diagnostics={w.AllocatorDiagnosticsCalls} snapshot={w.AllocatorSnapshotCalls} validate={w.AllocatorValidateCalls}"));
    }

    /// <summary>
    /// Format the returned word or complex register pair according to the image's result
    /// metadata.
    /// </summary>
    /// <param name="image">Image supplying declared result format metadata.</param>
    /// <param name="word">Raw result or real component word.</param>
    /// <param name="imaginary">Optional imaginary component word required by complex result metadata.</param>
    /// <returns>Invariant integer, Float27 decimal or complex display string.</returns>
    /// <exception cref="FormatException">Floating result is not canonical or the required imaginary word is missing.</exception>
    static string FormatResult(TernaryVmImage image, TritNumber word, TritNumber? imaginary = null)
    {
        if (image.ResultFormat == TernaryVmResultFormat.Raw)
            return TernaryVmIntegerValue(word).ToString(CultureInfo.InvariantCulture);
        int formatId = image.ResultFormat is TernaryVmResultFormat.F27Range or TernaryVmResultFormat.Complex ? 1 : 0;
        try
        {
            string real = TernaryVmFloatCodec.FormatText(word, false, formatId);
            if (image.ResultFormat is not (TernaryVmResultFormat.Complex or TernaryVmResultFormat.ComplexP)) return real;
            string imag = TernaryVmFloatCodec.FormatText(imaginary ?? throw new FormatException("Missing imaginary result word."), false, formatId);
            return imag.StartsWith('-') ? $"{real} - {imag[1..]}i" : $"{real} + {imag.TrimStart('+')}i";
        }
        catch (TernaryVmDecodeException exception)
        {
            throw new FormatException("HALT result is not a canonical " + (formatId == 1 ? "tf<18,9>" : "tf<21,6>") + " word: " + exception.Message, exception);
        }
    }

    /// <summary>
    /// Convert a balanced-ternary result word to a signed host integer.
    /// </summary>
    /// <param name="number">Balanced-ternary word whose signed value fits Int64.</param>
    /// <returns>Signed host integer reconstructed from digits.</returns>
    /// <exception cref="OverflowException">Value exceeds host range.</exception>
    static long TernaryVmIntegerValue(TritNumber number)
    {
        long result = 0;
        for (int position = number.Width - 1; position >= 0; position--)
            result = checked(result * 3 + number.GetDigit(position));
        return result;
    }

    /// <summary>
    /// Report an unsupported command or invalid options and return a failure exit code.
    /// </summary>
    /// <returns>Process exit code two after writing usage to stderr.</returns>
    static int InvalidCommand()
    {
        PrintUsage();
        return 2;
    }

    /// <summary>
    /// Print command syntax and recognized tool options.
    /// </summary>
    static void PrintUsage()
    {
        Console.Error.WriteLine("Usage:");
        Console.Error.WriteLine("  ternaryvm assemble <source.asm> -o <program.tvm> [--image-version 1|2|3|4|5|6]");
        Console.Error.WriteLine("  ternaryvm compile <source.triad|program.tir> -o <program.tvm> --m1 [--last-use-reclamation] [--tir-budget <positive-integer>]");
        Console.Error.WriteLine("  ternaryvm compile <source.triad|program.tir> -o <program.tvm> [--expanded-v5 | --expanded-v6] [--string-array-identities] [--expanded-static-reclamation] [--tir-budget <positive-integer> | --tir-max-steps <positive-integer>] [--managed-heap] [--ownership-slots] [--last-use-reclamation] [--optimize-ownership] [--move-ownership] [--optimize-edges] [--reuse-scalar-slots] [--reuse-reference-slots] [--compact-references] [--compact-staging] [--compact-text] [--compact-buffer] [--monitor-entry | --typed-entry]");
        Console.Error.WriteLine("  ternaryvm run <program.tvm> [--string-array-identities] [--max-steps <positive-integer>] [--profile] [--packed-allocator] [-- <entry tokens...>]");
        Console.Error.WriteLine("    Typed text arguments use one JSON string token each (escape CR/LF/NUL). Numeric tokens are unchanged.");
        Console.Error.WriteLine("  ternaryvm benchmark <program.tvm> [--max-steps N] [--warmup N] [--trials N] [--profile | --compare-profile] [--input file] [--packed-allocator]");
    }

}
