using Triad.TernaryAlu.PackedResearch;

// Host representation experiment entry point. Verify the unpacked and two-bit
// codecs against the interpreter, then write storage and conversion measurements
// to JSON. This does not execute arithmetic directly on packed digits.
if (args.Length == 1 && args[0] is "--help" or "-h")
{
    Console.WriteLine("Usage: dotnet run --project tools/TernaryAlu.PackedResearch -- [--output PATH]");
    return;
}

string outputPath = "TestResults/packed-representation/report.json";
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--output" && i + 1 < args.Length)
    {
        outputPath = args[++i];
        continue;
    }
    throw new ArgumentException($"Unknown or incomplete argument: {args[i]}");
}

string reportPath = PackedRepresentationEvaluation.WriteReport(outputPath);
Console.WriteLine($"PASS: packed representation validation and report written to {reportPath}");
