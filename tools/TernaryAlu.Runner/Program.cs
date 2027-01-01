using System.Globalization;
using Triad.Language;
using Triad.TernaryAlu.Runner;
using Triad.Tir;
using Triad.Tir.Text;

// Hybrid TIR execution tool: compile TRIAD or parse textual TIR, then run the
// interpreter with digit-level integer and scalar float adapters. Guest outputs
// go to stdout; diagnostics and research counters go to stderr.
if (args.Length < 2 || args[0] != "run")
{
    Console.Error.WriteLine("Usage: ternary-alu-runner run file.triad|file.tir [max-instructions] [--tir] [--max-cells N] [--max-allocations N]");
    return 2;
}

long maxInstructions = 100_000;
long maxCells = 1_000_000;
long maxAllocations = 10_000;
bool hasInstructionLimit = false;
bool hasCellLimit = false;
bool hasAllocationLimit = false;
bool isTir = false;
for (int index = 2; index < args.Length; index++)
{
    if (args[index] == "--tir")
    {
        if (isTir)
        {
            Console.Error.WriteLine("Specify --tir only once.");
            return 2;
        }
        isTir = true;
    }
    else if (args[index] is "--max-instructions" or "--max-cells" or "--max-allocations")
    {
        string option = args[index];
        if (++index >= args.Length ||
            !long.TryParse(args[index], NumberStyles.None, CultureInfo.InvariantCulture, out long value) ||
            value < (option == "--max-instructions" ? 1 : 0))
        {
            Console.Error.WriteLine($"{option} requires a valid {(option == "--max-instructions" ? "positive" : "nonnegative")} 64-bit integer.");
            return 2;
        }

        if (option == "--max-instructions")
        {
            if (hasInstructionLimit)
            {
                Console.Error.WriteLine("Specify --max-instructions only once.");
                return 2;
            }
            maxInstructions = value;
            hasInstructionLimit = true;
        }
        else if (option == "--max-cells")
        {
            if (hasCellLimit)
            {
                Console.Error.WriteLine("Specify --max-cells only once.");
                return 2;
            }
            maxCells = value;
            hasCellLimit = true;
        }
        else
        {
            if (hasAllocationLimit)
            {
                Console.Error.WriteLine("Specify --max-allocations only once.");
                return 2;
            }
            maxAllocations = value;
            hasAllocationLimit = true;
        }
    }
    else if (!hasInstructionLimit &&
             long.TryParse(args[index], NumberStyles.None, CultureInfo.InvariantCulture, out long positionalLimit) &&
             positionalLimit > 0)
    {
        maxInstructions = positionalLimit;
        hasInstructionLimit = true;
    }
    else
    {
        Console.Error.WriteLine($"Unrecognized or invalid argument: {args[index]}");
        return 2;
    }
}

var runner = new TirAluRunner();
bool executionStarted = false;
try
{
    ValidatedProgram program;
    if (isTir)
    {
        program = TirParser.ParseAndValidate(File.ReadAllText(args[1]), args[1]);
    }
    else
    {
        program = TriadCompiler.CompileFile(args[1]).Validated;
    }

    executionStarted = true;
    TirValue value = runner.Run(program, maxInstructions, maxCells, maxAllocations);
    if (value.Type != TirType.Void)
        Console.WriteLine($"{value.DisplayValue()} : {value.Type}");
    PrintMetrics(runner.Metrics);
    return 0;
}
catch (Exception error) when (error is TriadException or TirParseException or TirValidationException or
                               ArgumentException or FormatException or NotSupportedException or IOException or
                               System.ComponentModel.Win32Exception)
{
    Console.Error.WriteLine(error.Message);
    if (executionStarted)
        PrintMetrics(runner.Metrics);
    return 2;
}
catch (Exception error) when (error is OverflowException or DivideByZeroException or
                               ExecutionLimitExceededException or InvalidToleranceException or InvalidRangeException or
                               DigitTrapException or MemoryTrapException or InvalidFloatConversionException or
                               InvalidEnumValueException)
{
    Console.Error.WriteLine(error.Message);
    PrintMetrics(runner.Metrics);
    return 1;
}

// Report integer and float operation counts, conversion volume and algorithm work to standard
// error, separately from the program result.
static void PrintMetrics(TirAluMetrics metrics)
{
    Console.Error.WriteLine(
        $"ALU operations: {metrics.AluOperations}; input trit conversions: {metrics.InputTritConversions}; " +
        $"output trit conversions: {metrics.OutputTritConversions}");
    Console.Error.WriteLine(
        $"ALU algorithm steps: full-adder={metrics.AlgorithmSteps.FullAdderSteps}, " +
        $"trit-products={metrics.AlgorithmSteps.SingleTritProducts}, " +
        $"compare-digits={metrics.AlgorithmSteps.ComparisonDigitChecks}, " +
        $"sign-digits={metrics.AlgorithmSteps.SignDigitChecks}, " +
        $"digit-negations={metrics.AlgorithmSteps.DigitwiseNegations}, " +
        $"division-subtractions={metrics.AlgorithmSteps.DivisionSubtractions}");
    Console.Error.WriteLine(
        $"Float ALU operations: {metrics.FloatAluOperations}; input trit conversions: {metrics.FloatInputTritConversions}; " +
        $"output trit conversions: {metrics.FloatOutputTritConversions}");
    Console.Error.WriteLine(
        $"Float ALU algorithm steps: full-adder={metrics.FloatAlgorithmSteps.FullAdderSteps}, " +
        $"trit-products={metrics.FloatAlgorithmSteps.TritProducts}, " +
        $"compare-digits={metrics.FloatAlgorithmSteps.CompareDigitChecks}, " +
        $"digit-negations={metrics.FloatAlgorithmSteps.DigitwiseNegations}, " +
        $"division-subtractions={metrics.FloatAlgorithmSteps.DivisionSubtractions}, " +
        $"trit-shift-positions={metrics.FloatAlgorithmSteps.TritShiftPositions}, " +
        $"exponent-operations={metrics.FloatAlgorithmSteps.ExponentOperations}");
}
