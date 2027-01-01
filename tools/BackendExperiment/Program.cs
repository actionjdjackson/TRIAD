using System.Text.Json;
using Triad.Tir;
using Triad.Tir.Text;

// Research emission harness: translate validated TIR to native REBEL-6 or its
// RV32I/R2R compatibility route, and record an independent interpreter outcome.
// Writing assembly does not execute the external simulator.
bool native = args.Length > 0 && args[0] == "--native";
if (native) args = args[1..];

if (args.Length is < 2 or > 3)
{
    Console.Error.WriteLine("Usage: BackendExperiment [--native] input.tir output.s [max-steps]");
    return 2;
}
try
{
    int limit = args.Length == 3 ? int.Parse(args[2]) : 100_000;
    var program = TirParser.ParseAndValidate(File.ReadAllText(args[0]));
    // Reject unsupported programs before creating or replacing the output file.
    string assembly = native ? NativeRebel6Backend.Emit(program, limit) : R2RBackend.Emit(program, limit);
    int status = 0;
    string value = "0";
    try { value = new TirInterpreter().Run(program, limit, maxCells: 6384, maxAllocations: 10000).Number.ToString(System.Globalization.CultureInfo.InvariantCulture); }
    catch (MemoryTrapException e)
    {
        status = e.Code switch
        {
            "InvalidAllocationSize" => 8, "MemoryLimitExceeded" => 9, "IndexOutOfBounds" => 10,
            _ => throw new NotSupportedException(e.Code)
        };
    }
    catch (DivideByZeroException) { status = 7; }
    catch (OverflowException) { status = 1; }
    catch (ExecutionLimitExceededException) { status = 2; }
    catch (InvalidToleranceException) { status = 3; }
    catch (InvalidRangeException) { status = 4; }
    catch (DigitTrapException e) { status = e.Code == "InvalidDigitCount" ? 5 : 6; }
    File.WriteAllText(args[1], assembly);
    Console.WriteLine(JsonSerializer.Serialize(new { status, value, maxSteps = limit }));
    return 0;
}
catch (Exception e) when (e is TirParseException or TirValidationException or NotSupportedException or ArgumentException or FormatException or OverflowException or IOException)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}
