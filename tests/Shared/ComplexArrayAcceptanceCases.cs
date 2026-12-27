using System.Text.Json;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Triad.Verification;

internal sealed record ComplexArrayAcceptanceCase(string Name, string Type, bool Identity,
    string Source, int[]? Expected, string? Trap)
{
    internal Compilation Compile() => Identity
        ? TriadCompiler.CompileWithArrayIdentities(Source) : TriadCompiler.Compile(Source);

    internal string ExpectedText => Trap is not null ? "trap:" + Trap :
        FormattableString.Invariant($"{Expected![0]} {(Expected[1] < 0 ? "-" : "+")} {Math.Abs(Expected[1])}i : {Type}");
}

internal static class ComplexArrayAcceptanceCases
{
    internal static ComplexArrayAcceptanceCase[] All()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "cx6-source-vectors.json")));
        return doc.RootElement.GetProperty("cases").EnumerateArray().Select(c =>
            new ComplexArrayAcceptanceCase(c.GetProperty("name").GetString()!,
                c.GetProperty("type").GetString()!, c.GetProperty("identity").GetBoolean(),
                c.GetProperty("source").GetString()!,
                c.GetProperty("expected").ValueKind == JsonValueKind.Null ? null :
                    c.GetProperty("expected").EnumerateArray().Select(v => v.GetInt32()).ToArray(),
                c.GetProperty("trap").GetString())).ToArray();
    }

    internal static ValidatedProgram SnapshotProgram(string type) =>
        TirParser.ParseAndValidate($$"""
            func @f() -> {{type}} { entry:
                %zero: ti<27> = const 0
                %one: ti<27> = const 1
                %two: ti<27> = const 2
                %a: buf<{{type}}> = mem.alloc.capacity %one, %two
                %s: buf<{{type}}> = mem.snapshot %a
                %v: {{type}} = mem.load %s, %zero
                ret %v
            }
            """);

    // Host memory budgets count logical elements and allocations, not F27 words.
    internal static IEnumerable<(ValidatedProgram Program, int Steps, long Cells, long Allocations, string Expected)> HostLimits()
    {
        foreach (string type in new[] { "complex", "complexp" })
        {
            var p = SnapshotProgram(type);
            yield return (p, 7, 4, 2, $"0 + 0i : {type}");
            yield return (p, 7, 3, 2, "trap:MemoryLimitExceeded");
            yield return (p, 7, 4, 1, "trap:MemoryLimitExceeded");
            yield return (p, 6, 4, 2, "trap:budget");
        }
    }
}
