using Triad.TernaryAlu.PackedResearch;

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
