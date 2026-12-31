// Documentation auditor. Compares Roslyn syntax tokens and non-comment trivia
// and counts directly attached descriptions for explicitly declared types and routines.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Select explicit type/delegate and routine declarations, including local functions.
static IEnumerable<SyntaxNode> Declarations(SyntaxNode root) => root.DescendantNodes().Where(n =>
    n is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax);

// Separate type declarations from routine declarations for coverage totals.
static bool IsType(SyntaxNode n) => n is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax;

// Return a readable identifier for the inventory and missing-comment diagnostics.
static string Name(SyntaxNode n) => n switch
{
    BaseTypeDeclarationSyntax x => x.Identifier.ValueText,
    DelegateDeclarationSyntax x => x.Identifier.ValueText,
    MethodDeclarationSyntax x => x.Identifier.ValueText,
    ConstructorDeclarationSyntax x => x.Identifier.ValueText,
    DestructorDeclarationSyntax x => "~" + x.Identifier.ValueText,
    OperatorDeclarationSyntax x => "operator " + x.OperatorToken.Text,
    ConversionOperatorDeclarationSyntax x => "operator " + x.Type,
    LocalFunctionStatementSyntax x => x.Identifier.ValueText,
    _ => n.Kind().ToString()
};

// Recognize ordinary comments and structured XML documentation trivia.
static bool IsComment(SyntaxTrivia t) => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
    || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
    || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

// Collect contiguous comments directly attached to a declaration.
static string Attached(SyntaxNode n)
{
    // Blank lines delimit explanatory sections. A contiguous comment immediately
    // before the declaration (including before attributes) is counted.
    var parts = new List<string>();
    int lineBreaks = 0;
    foreach (var trivia in n.GetLeadingTrivia().Reverse())
    {
        if (trivia.IsKind(SyntaxKind.WhitespaceTrivia)) continue;
        if (trivia.IsKind(SyntaxKind.EndOfLineTrivia))
        {
            if (++lineBreaks > 1) break;
            continue;
        }
        if (!IsComment(trivia)) break;
        parts.Add(trivia.ToFullString().Trim());
        lineBreaks = 0;
    }
    parts.Reverse();
    return string.Join("\n",parts);
}

// Parse a source file with documentation enabled; reject syntax errors.
static SyntaxNode Parse(string text, string path)
{
    var tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Parse), path);
    var errors = tree.GetDiagnostics().Where(d => d.Severity==DiagnosticSeverity.Error).ToArray();
    if (errors.Length != 0) throw new InvalidDataException(string.Join("\n",errors.Select(d=>d.ToString())));
    return tree.GetRoot();
}

// Flatten tokens and significant trivia, excluding whitespace and comments only.
static string[] Significant(SyntaxNode root) => root.DescendantTokens().SelectMany(token =>
    token.LeadingTrivia.Where(t=>!IsComment(t)&&!t.IsKind(SyntaxKind.WhitespaceTrivia)&&!t.IsKind(SyntaxKind.EndOfLineTrivia))
        .Select(t=>$"trivia:{t.RawKind}:{t.ToFullString()}")
    .Append($"token:{token.RawKind}:{token.Text}")
    .Concat(token.TrailingTrivia.Where(t=>!IsComment(t)&&!t.IsKind(SyntaxKind.WhitespaceTrivia)&&!t.IsKind(SyntaxKind.EndOfLineTrivia))
        .Select(t=>$"trivia:{t.RawKind}:{t.ToFullString()}"))).ToArray();

// Hash the ordered token/trivia sequence for reproducible audit reports.
static string Hash(IEnumerable<string> values) =>
    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values))));

// Extract a readable declaration header for inspection.
static string Signature(SyntaxNode node)
{
    // Readable declaration header with bodies and initializers removed from the preview.
    var end=node switch
    {
        BaseTypeDeclarationSyntax x when x.OpenBraceToken.RawKind != 0 => x.OpenBraceToken.SpanStart,
        BaseMethodDeclarationSyntax x when x.Body != null => x.Body.OpenBraceToken.SpanStart,
        BaseMethodDeclarationSyntax x when x.ExpressionBody != null => x.ExpressionBody.ArrowToken.SpanStart,
        LocalFunctionStatementSyntax x when x.Body != null => x.Body.OpenBraceToken.SpanStart,
        LocalFunctionStatementSyntax x when x.ExpressionBody != null => x.ExpressionBody.ArrowToken.SpanStart,
        _ => node.Span.End
    };
    return string.Join(" ",node.SyntaxTree.GetText().ToString(Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(node.SpanStart,end))
        .Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
}

// Count documented and total explicit declarations by category.
static object Coverage(SyntaxNode root)
{
    var all=Declarations(root).ToArray();
    var types=all.Where(IsType).ToArray();
    var methods=all.Where(d=>!IsType(d)).ToArray();
    return new { types=types.Length, documentedTypes=types.Count(d=>Attached(d).Length>0),
        routines=methods.Length, documentedRoutines=methods.Count(d=>Attached(d).Length>0) };
}

// Validate the invocation and restrict inputs to an explicit, relative-path scope.
if (args.Length < 3 || args[0] is not ("inventory" or "verify"))
{
    Console.Error.WriteLine("Usage: DocAudit inventory CURRENT SCOPE | verify BASELINE CURRENT SCOPE [REPORT]");
    return 2;
}
bool inventory=args[0]=="inventory";
if ((inventory && args.Length!=3)||(!inventory && args.Length is not (4 or 5))) return 2;
string current=Path.GetFullPath(args[inventory?1:2]);
string scope=Path.GetFullPath(args[inventory?2:3]);
string? baseline=inventory?null:Path.GetFullPath(args[1]);
var paths=File.ReadLines(scope).Select(l=>l.Trim()).Where(l=>l.Length!=0&&!l.StartsWith('#')).ToArray();
if (paths.Length==0||paths.Distinct().Count()!=paths.Length||paths.Any(p=>Path.IsPathRooted(p)||p.Split('/','\\').Contains("..")))
    throw new InvalidDataException("Scope must contain unique relative paths.");
var records=new List<object>();
bool ok=true;
// Inventory locates declarations; verification compares each file to its approved baseline.
foreach(string path in paths)
{
    string text=File.ReadAllText(Path.Combine(current,path));
    var root=Parse(text,path);
    var declarations=Declarations(root).ToArray();
    if(inventory)
    {
        records.Add(new { path, declarations=declarations.Select((n,i)=>new {
            id=i, kind=n.Kind().ToString(), name=Name(n), position=n.SpanStart,
            line=n.GetLocation().GetLineSpan().StartLinePosition.Line+1,
            signature=Signature(n), documentation=Attached(n),
            preview=n.ToString().Length>700?n.ToString()[..700]:n.ToString()
        }).ToArray() });
        continue;
    }
    var before=Parse(File.ReadAllText(Path.Combine(baseline!,path)),path);
    var a=Significant(before); var b=Significant(root);
    bool tokensMatch=a.SequenceEqual(b,StringComparer.Ordinal);
    // Existing comments may not be deleted/reworded in a documentation-only pass.
    var oldComments=before.DescendantTrivia().Where(IsComment).Select(t=>t.ToFullString()).ToArray();
    var newComments=root.DescendantTrivia().Where(IsComment).Select(t=>t.ToFullString()).ToArray();
    int j=0;
    foreach(string c in newComments) if(j<oldComments.Length&&c==oldComments[j]) j++;
    bool commentsPreserved=j==oldComments.Length;
    var missing=declarations.Where(n=>Attached(n).Length==0).Select(n=>new{
        name=Name(n), line=n.GetLocation().GetLineSpan().StartLinePosition.Line+1
    }).ToArray();
    ok &= tokensMatch&&commentsPreserved&&missing.Length==0;
    records.Add(new { path, before=Coverage(before), after=Coverage(root), tokensMatch, commentsPreserved,
        beforeHash=Hash(a), afterHash=Hash(b), missing });
}
// Emit machine-readable evidence even when the audit detects a mismatch.
string json=JsonSerializer.Serialize(records,new JsonSerializerOptions{WriteIndented=true});
if(!inventory && args.Length==5) File.WriteAllText(args[4],json+"\n");
else Console.WriteLine(json);
return ok?0:1;
