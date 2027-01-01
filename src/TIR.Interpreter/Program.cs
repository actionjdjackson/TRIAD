// Standalone reference TIR runner: parse and validate a textual program, then execute
// it with configurable instruction and memory limits. With no file, run the examples.
using System.Globalization;
using Triad.Tir;
using Triad.Tir.Text;

const string usage = "Usage: TIR.Interpreter [file.tir [--check] [--max-steps N] [--max-cells N] [--max-allocations N]]\nWithout arguments, runs the built-in demos.";
if (args.Length == 0)
{
    var demo = new TirInterpreter();
    foreach (int a in new[] { 2, 5, 9 })
        Console.WriteLine($"a={a}, result={demo.Run(Examples.Diamond(a)).Number}");
    Console.WriteLine($"sum(1..10)={demo.Run(Examples.Sum(10)).Number}");
    Console.WriteLine($"factorial(10)={demo.Run(Examples.Factorial(10)).Number}");
    return 0;
}
if (args.Length == 1 && args[0] is "--help" or "-h")
{
    Console.WriteLine(usage); return 0;
}
// Parse invocations separately from execution so invalid options return a usage error.
bool checkOnly = false;
long maxSteps = 100_000, maxCells = 1_000_000, maxAllocations = 10_000;
string? path = null;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--check") checkOnly = true;
    else if (args[i] == "--max-steps" && i + 1 < args.Length &&
        long.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var limit) && limit > 0)
    {
        maxSteps = limit; i++;
    }
    else if (args[i] is "--max-cells" or "--max-allocations" && i + 1 < args.Length &&
        long.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var memoryLimit) && memoryLimit >= 0)
    {
        if (args[i] == "--max-cells") maxCells = memoryLimit; else maxAllocations = memoryLimit;
        i++;
    }
    else if (!args[i].StartsWith('-') && path is null) path = args[i];
    else { Console.Error.WriteLine(usage); return 2; }
}
if (path is null) { Console.Error.WriteLine(usage); return 2; }
// The same parser/validator is used in check-only and execution modes. Runtime traps
// have a distinct exit status from malformed input and file errors.
try
{
    var program = TirParser.ParseAndValidate(File.ReadAllText(path), path);
    if (checkOnly) Console.WriteLine($"Valid TIR: {path}");
    else
    {
        var result = new TirInterpreter().Run(program, maxSteps, maxCells, maxAllocations);
        if(result.Type!=TirType.Void)Console.WriteLine($"{(result.Float is null&&result.Text is null?result.Number.ToString(CultureInfo.InvariantCulture):result.DisplayValue())} : {result.Type}");
    }
    return 0;
}
catch (TirParseException error)
{
    Console.Error.WriteLine(error.Message); return 2;
}
catch (TirValidationException error)
{
    Console.Error.WriteLine($"{path}: {error.Message}"); return 2;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"{path}: {error.Message}"); return 2;
}
catch (Exception error) when (error is OverflowException or DivideByZeroException or ExecutionLimitExceededException or InvalidToleranceException or MemoryTrapException or InvalidRangeException or DigitTrapException or InvalidFloatConversionException or InvalidEnumValueException)
{
    Console.Error.WriteLine($"{path}: runtime trap: {error.Message}"); return 1;
}
