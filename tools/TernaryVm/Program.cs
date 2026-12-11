using System.Globalization;
using Triad.TernaryAlu;
using Triad.TernaryVm;

return MainEntry(args);

static int MainEntry(string[] arguments)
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
            "run" => Run(arguments),
            _ => InvalidCommand()
        };
    }
    catch (Exception exception) when (
        exception is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
    {
        Console.Error.WriteLine(exception.Message);
        return 2;
    }
}

static int Assemble(string[] arguments)
{
    if (arguments.Length != 4 || arguments[2] != "-o")
        return InvalidCommand();

    string source = File.ReadAllText(arguments[1]);
    var image = new TernaryVmAssembler().Assemble(source);
    File.WriteAllText(arguments[3], TernaryVmImageCodec.Serialize(image));
    Console.Error.WriteLine($"Assembled {image.Words.Count} words to {arguments[3]}.");
    return 0;
}

static int Run(string[] arguments)
{
    if (arguments.Length is < 2 or > 4)
        return InvalidCommand();

    long maxSteps = 100_000;
    if (arguments.Length == 4)
    {
        if (arguments[2] != "--max-steps" ||
            !long.TryParse(arguments[3], NumberStyles.None, CultureInfo.InvariantCulture, out maxSteps) ||
            maxSteps < 1)
            return InvalidCommand();
    }

    var image = TernaryVmImageCodec.Parse(File.ReadAllText(arguments[1]));
    var machine = new TernaryVmMachine(image, Console.In, Console.Out);
    TernaryVmRunResult result = machine.Run(maxSteps);
    long programResult = TernaryVmIntegerValue(result.Result);
    switch (result.StopReason)
    {
        case TernaryVmStopReason.Halted:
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
    Console.Error.WriteLine("  ternaryvm assemble <source.asm> -o <program.tvm>");
    Console.Error.WriteLine("  ternaryvm run <program.tvm> [--max-steps <positive-integer>]");
}
