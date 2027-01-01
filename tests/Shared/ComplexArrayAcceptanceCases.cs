using System.Text.Json;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Triad.Verification;
/// <summary>Contains complex array acceptance case behavior and validates the documented test or verification contract.</summary>
/// <param name="Name">The name the scenario value supplied by this test or contract helper.</param>
/// <param name="Type">The type the scenario value supplied by this test or contract helper.</param>
/// <param name="Identity">The identity the scenario value supplied by this test or contract helper.</param>
/// <param name="Source">The source the scenario value supplied by this test or contract helper.</param>
/// <param name="Expected">The expected the scenario value supplied by this test or contract helper.</param>
/// <param name="Trap">The trap the scenario value supplied by this test or contract helper.</param>

internal sealed record ComplexArrayAcceptanceCase(string Name, string Type, bool Identity,
    string Source, int[]? Expected, string? Trap)
{
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal Compilation Compile() => Identity
        ? TriadCompiler.CompileWithArrayIdentities(Source) : TriadCompiler.Compile(Source);
    /// <summary>Gets or sets the expected text value used by the surrounding test scenario.</summary>
    
    internal string ExpectedText => Trap is not null ? "trap:" + Trap :
        FormattableString.Invariant($"{Expected![0]} {(Expected[1] < 0 ? "-" : "+")} {Math.Abs(Expected[1])}i : {Type}");
}
/// <summary>Contains complex array acceptance cases behavior and validates the documented test or verification contract.</summary>

internal static class ComplexArrayAcceptanceCases
{
    /// <summary>Verifies all behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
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
    /// <summary>Verifies snapshot program behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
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
    /// <summary>Verifies host limits behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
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
