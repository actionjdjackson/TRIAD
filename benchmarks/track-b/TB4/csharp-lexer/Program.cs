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
