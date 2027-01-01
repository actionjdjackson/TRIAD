using System.Globalization;
using Triad.Architecture;
using Triad.Float;
using Triad.TernaryVm.M1;

// The process entry point delegates argument parsing and execution to the isolated M1 runner.
return M1Cli.MainEntry(args, Console.Error);

/// <summary>
/// Provides the independent M1 command-line runner and its diagnostics, without using the
/// legacy machine.
/// </summary>
public static class M1Cli
{
    private const string Usage = "Usage: TernaryVm.M1 run IMAGE [--memory-words N] [--max-steps N] [--metadata host|modeled] [--profile-metadata]";

    // The CLI is a trusted single-user scheduler; no guest-selected credentials,
    // no assembler/compiler/legacy executor, and no automatic retry or fallback.
    /// <summary>
    /// Parse the isolated M1 runner's arguments, load and schedule a user context, report
    /// halt/trap or load diagnostics, optionally report metadata counters before teardown, and
    /// always release an admitted context.
    /// </summary>
    /// <param name="arguments">Command arguments: run IMAGE with optional positive whole-page --memory-words, positive --max-steps, --metadata host or modeled, and --profile-metadata (modeled only); --help or -h prints usage.</param>
    /// <param name="diagnostics">Destination for usage, result, trap and optional modeled metadata output.</param>
    /// <returns>Exit code 0 for help or successful halt, 1 for execution trap or invalid displayed float result, 2 for invalid arguments, image/load or handled file errors.</returns>
    public static int MainEntry(string[] arguments, TextWriter diagnostics)
    {
        if (arguments.Length == 1 && arguments[0] is "--help" or "-h")
        {
            diagnostics.WriteLine(Usage);
            return 0;
        }
        if (arguments.Length < 2 || arguments[0] != "run") return Invalid(diagnostics);
        long memory = ExpandedMemoryGeometry.InstalledWords, budget = 100_000;
        bool memorySet = false, budgetSet = false, profile = false;
        M1PageMode? mode = null;
        for (int i = 2; i < arguments.Length; i++)
        {
            string option = arguments[i];
            if (option == "--profile-metadata" && !profile)
            {
                profile = true;
                continue;
            }
            if (option == "--metadata" && mode is null && ++i < arguments.Length)
            {
                mode = arguments[i] switch
                {
                    "host" => M1PageMode.Host,
                    "modeled" => M1PageMode.Modeled,
                    _ => null
                };
                if (mode is null) return Invalid(diagnostics);
                continue;
            }
            if (++i >= arguments.Length || !PositiveDecimal(arguments[i], out long value))
                return Invalid(diagnostics);
            if (option == "--memory-words" && !memorySet &&
                value <= ExpandedMemoryGeometry.LogicalWords && value % ExpandedMemoryGeometry.PageWords == 0)
            {
                memory = value;
                memorySet = true;
            }
            else if (option == "--max-steps" && !budgetSet)
            {
                budget = value;
                budgetSet = true;
            }
            else return Invalid(diagnostics);
        }

        if (profile && mode != M1PageMode.Modeled) return Invalid(diagnostics);
        var kernel = new M1MemoryKernel(memory,mode ?? M1PageMode.Host,profile);
        M1ContextMemory? context = null;
        try
        {
            var load = kernel.TryLoad(1, File.ReadAllText(arguments[1]), out context);
            if (load != M1MemoryStatus.Success)
            {
                diagnostics.WriteLine($"LOAD {load}");
                return 2;
            }
            var processor = kernel.Processor;
            if (processor.TryRegister(context!, M1ProcessorMode.User, 1, budget) != M1ExecutionStatus.Success ||
                processor.TrySchedule(context!) != M1ExecutionStatus.Success)
                throw new InvalidOperationException("Trusted M1 admission failed.");
            var status = processor.TryRun();
            if (processor.TryObserve(context!, out var observation) != M1ExecutionStatus.Success)
                throw new InvalidOperationException("Trusted M1 observation failed.");
            var o = observation!;
            if (status != M1ExecutionStatus.Success)
            {
                diagnostics.WriteLine(FormattableString.Invariant($"TRAP {status} at pc={o.Pc} steps={o.Steps}"));
                return 1;
            }
            if (!o.Halted) throw new InvalidOperationException("Successful M1 run did not halt.");
            long word = o.Registers[0].Word;
            var format = context!.Image!.Value.ResultFormat;
            string result;
            if (format == M1ResultFormat.Raw) result = word.ToString(CultureInfo.InvariantCulture);
            else
            {
                if (o.Registers[0].Owned || !M1FloatCodec.TryDecode(word, format == M1ResultFormat.F27 ? 0 : 1, out var f))
                {
                    // Display metadata is a host diagnostic, not a retroactive
                    // guest trap or modification of the completed register bank.
                    diagnostics.WriteLine(FormattableString.Invariant($"RESULT InvalidFloatEncoding at pc={o.Pc} steps={o.Steps}"));
                    return 1;
                }
                result = FloatDisplay.Decimal(f);
            }
            diagnostics.WriteLine(FormattableString.Invariant($"HALT result={result} steps={o.Steps}"));
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            diagnostics.WriteLine(ex.Message);
            return 2;
        }
        finally
        {
            if (context is not null)
            {
                if (profile)
                {
                    var map = context.Map!;
                    var pages = map.Store.Usage;
                    var handles = context.HandleMap!;
                    var records = handles.Store.Usage;
                    var control = context.Control!.Store.Usage;
                    var sequence = kernel.Sequences!.Store.Usage;
                    var backing = kernel.Backings!.Store.Usage;
                    // Format one modeled metadata region's access and storage counters for
                    // the profile output.
                    static string Traffic(string name, M1MetadataUsage usage) =>
                        FormattableString.Invariant($" {name}Reads={usage.Reads} {name}Writes={usage.Writes} {name}Peak={usage.PeakActiveWords} {name}Reserved={usage.ReservedWords}");
                    diagnostics.WriteLine(FormattableString.Invariant($"METADATA mode=modeled walks={map.Walks} mapReads={pages.Reads} mapWrites={pages.Writes} backingReads={backing.Reads} backingWrites={backing.Writes} mapPeak={pages.PeakActiveWords} backingPeak={backing.PeakActiveWords} mapReserved={pages.ReservedWords} backingReserved={backing.ReservedWords} resident={kernel.ResidentPages} handleChecks={handles.Checks}") +
                        Traffic("handle", records) + Traffic("control", control) + Traffic("sequence", sequence) +
                        Traffic("execution", context.Execution!.Store.Usage));
                }
                kernel.Exit(1, context);
            }
        }
    }

    /// <summary>
    /// Parse a strictly positive decimal option value.
    /// </summary>
    /// <param name="token">Command-line token consisting only of ASCII decimal digits.</param>
    /// <param name="value">Receives parsed number when valid; may hold the parsed zero when rejected.</param>
    /// <returns>True for a representable positive Int64 value.</returns>
    private static bool PositiveDecimal(string token, out long value)
    {
        value = 0;
        return token.Length != 0 && !token.AsSpan().ContainsAnyExceptInRange('0', '9') &&
            long.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    /// <summary>
    /// Print the invalid-command usage and return the corresponding process exit code.
    /// </summary>
    /// <param name="diagnostics">Destination for the usage diagnostic.</param>
    /// <returns>Exit code 2.</returns>
    private static int Invalid(TextWriter diagnostics)
    {
        diagnostics.WriteLine(Usage);
        return 2;
    }
}
