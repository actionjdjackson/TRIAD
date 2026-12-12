using System.Globalization;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

return TernaryVmCli.MainEntry(args);

public static class TernaryVmCli
{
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

    static int Assemble(string[] arguments)
    {
        if (arguments.Length is not (4 or 6) || arguments[2] != "-o")
            return InvalidCommand();

        int? version = null;
        int selectedVersion = 0;
        if (arguments.Length == 6 && (arguments[4] != "--image-version" ||
            !int.TryParse(arguments[5], NumberStyles.None, CultureInfo.InvariantCulture, out selectedVersion) ||
            selectedVersion is not (1 or 2 or 3)))
            return InvalidCommand();
        if (arguments.Length == 6) version = selectedVersion;
        string source = File.ReadAllText(arguments[1]);
        var image = new TernaryVmAssembler().Assemble(source, version);
        File.WriteAllText(arguments[3], TernaryVmImageCodec.Serialize(image));
        Console.Error.WriteLine($"Assembled {image.Words.Count} words to {arguments[3]}.");
        return 0;
    }

    static int Compile(string[] arguments)
    {
        if (arguments.Length < 4 || arguments[2] != "-o")
            return InvalidCommand();
        long budget = 100_000;
        bool managed = false, owned = false, early = false, optimized = false, moving = false, edges = false, reuse = false, reuseReferences = false, compact = false, compactStaging = false, compactText = false, compactBuffer = false, budgetSet = false;
        for (int i = 4; i < arguments.Length; i++)
        {
            if (arguments[i] == "--managed-heap" && !managed) managed = true;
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
        string input = Path.GetFullPath(arguments[1]), output = Path.GetFullPath(arguments[3]);
        if (string.Equals(input, output, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Input and output must differ.");
        ValidatedProgram program;
        if (string.Equals(Path.GetExtension(input), ".tir", StringComparison.OrdinalIgnoreCase))
            program = TirParser.ParseAndValidate(File.ReadAllText(input), input);
        else
        {
            var compilation = TriadCompiler.CompileFile(input);
            if (compilation.Target is not null)
                throw new NotSupportedException("VM compilation requires unannotated source; existing @target names select other backends.");
            program = compilation.Validated;
        }
        var artifact = TernaryVmBackend.Compile(program, budget, managed, owned, early, optimized, moving, edges, reuse, reuseReferences, compact, compactStaging, compactText, compactBuffer);
        File.WriteAllText(output, TernaryVmImageCodec.Serialize(artifact.Image));
        Console.Error.WriteLine($"Compiled {artifact.Image.Words.Count} words; {artifact.StackWords} stack words.");
        return 0;
    }

    static int Run(string[] arguments)
    {
        if (arguments.Length < 2)
            return InvalidCommand();

        long maxSteps = 100_000;
        bool profiling = false, maxStepsSet = false;
        for (int i = 2; i < arguments.Length; i++)
        {
            if (arguments[i] == "--profile" && !profiling) profiling = true;
            else if (arguments[i] == "--max-steps" && !maxStepsSet && i + 1 < arguments.Length &&
                long.TryParse(arguments[++i], NumberStyles.None, CultureInfo.InvariantCulture, out maxSteps) &&
                maxSteps >= 1) maxStepsSet = true;
            else return InvalidCommand();
        }

        var image = TernaryVmImageCodec.Parse(File.ReadAllText(arguments[1]));
        var machine = new TernaryVmMachine(image, Console.In, Console.Out, enableProfiling: profiling);
        TernaryVmRunResult result = machine.Run(maxSteps);
        if (machine.Profile is { } profile) PrintProfile(profile);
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

    static void PrintProfile(TernaryVmProfile profile)
    {
        Console.Error.WriteLine(FormattableString.Invariant($"PROFILE steps={profile.MachineSteps} fetchFaults={profile.FetchFaults} decodeFaults={profile.DecodeFaults} taken={profile.BranchTaken} notTaken={profile.BranchNotTaken} packs={profile.HandlePacks} unpacks={profile.HandleUnpacks}"));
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

    static string FormatResult(TernaryVmImage image, TritNumber word)
    {
        if (image.ResultFormat == TernaryVmResultFormat.Raw)
            return TernaryVmIntegerValue(word).ToString(CultureInfo.InvariantCulture);
        try { return TernaryVmFloatCodec.FormatDecimal(word); }
        catch (TernaryVmDecodeException exception)
        {
            throw new FormatException("HALT result is not a canonical tf<21,6> word: " + exception.Message, exception);
        }
    }

    static long TernaryVmIntegerValue(TritNumber number)
    {
        long result = 0;
        for (int position = number.Width - 1; position >= 0; position--)
            result = checked(result * 3 + number.GetDigit(position));
        return result;
    }

    static int InvalidCommand()
    {
        PrintUsage();
        return 2;
    }

    static void PrintUsage()
    {
        Console.Error.WriteLine("Usage:");
        Console.Error.WriteLine("  ternaryvm assemble <source.asm> -o <program.tvm> [--image-version 1|2|3]");
        Console.Error.WriteLine("  ternaryvm compile <source.triad|program.tir> -o <program.tvm> [--tir-budget <positive-integer> | --tir-max-steps <positive-integer>] [--managed-heap] [--ownership-slots] [--last-use-reclamation] [--optimize-ownership] [--move-ownership] [--optimize-edges] [--reuse-scalar-slots] [--reuse-reference-slots] [--compact-references] [--compact-staging] [--compact-text] [--compact-buffer]");
        Console.Error.WriteLine("  ternaryvm run <program.tvm> [--max-steps <positive-integer>] [--profile]");
    }

}
