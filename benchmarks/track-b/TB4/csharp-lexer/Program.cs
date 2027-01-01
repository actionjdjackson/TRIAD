// Extract Roslyn lexer tokens for C# source-size comparisons.
// Input: JSON array of source strings on standard input. Output: JSON array of token-text arrays.
// Exclude EOF tokens; report invalid tokens or input failures to stderr with exit status 2.
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
try
{
    var inputs = JsonSerializer.Deserialize<string[]>(Console.In.ReadToEnd())!;
    var results = inputs.Select(text => SyntaxFactory.ParseTokens(text,
        options: CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Latest))
        .Where(t => !t.IsKind(SyntaxKind.EndOfFileToken)).Select(t => {
            if (t.IsKind(SyntaxKind.BadToken) || t.ContainsDiagnostics)
                throw new InvalidOperationException("Invalid C# token: " + t.Text);
            return t.Text;
        }).ToArray()).ToArray();
    Console.WriteLine(JsonSerializer.Serialize(results));
    return 0;
}
catch (Exception e) { Console.Error.WriteLine(e); return 2; }
