// ContractAudit inventories explicit C# documentation contracts using the SDK's
// Roslyn parser. It reports structural coverage (not semantic accuracy) and, in
// verify mode, checks that existing source differs only by added comments.
// Inputs: mode, checkout(s), relative-path manifest, and a new JSON report path.
// Exit: 0 for an inventory or successful verification, 1 for changed tokens,
// lost comments or invalid XML tags (or gaps in verify-complete mode),
// 2 for an invalid command line. Reports must not already exist.
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Read a source file with documentation diagnostics enabled, rejecting syntax errors.
static SyntaxNode Parse(string text, string path)
{
    var tree = CSharpSyntaxTree.ParseText(text,
        new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose), path);
    var errors = tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS1570").ToArray();
    if (errors.Length != 0)
        throw new InvalidDataException(string.Join("\n", errors.Select(d => d.ToString())));
    return tree.GetRoot();
}

// Enumerate explicit source declarations; exclude synthesized members, fields,
// enum values, accessors and lambdas. Events with explicit accessor bodies count.
static IEnumerable<SyntaxNode> Declarations(SyntaxNode root) =>
    root.DescendantNodes().Where(n => n is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax
        or BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax
        or BasePropertyDeclarationSyntax);

// Classify a source declaration so coverage can distinguish the earlier type/routine
// counts from the newly audited properties, indexers and custom events.
static string Category(SyntaxNode node) => node switch
{
    BaseTypeDeclarationSyntax or DelegateDeclarationSyntax => "type",
    BasePropertyDeclarationSyntax => "property",
    LocalFunctionStatementSyntax => "local",
    _ => "routine"
};

// Return the source identifier, or a readable name for nameless declarations.
static string Name(SyntaxNode node) => node switch
{
    BaseTypeDeclarationSyntax n => n.Identifier.ValueText,
    DelegateDeclarationSyntax n => n.Identifier.ValueText,
    MethodDeclarationSyntax n => n.Identifier.ValueText,
    ConstructorDeclarationSyntax n => n.Identifier.ValueText,
    DestructorDeclarationSyntax n => "~" + n.Identifier.ValueText,
    OperatorDeclarationSyntax n => "operator " + n.OperatorToken.Text,
    ConversionOperatorDeclarationSyntax n => "operator " + n.Type,
    LocalFunctionStatementSyntax n => n.Identifier.ValueText,
    PropertyDeclarationSyntax n => n.Identifier.ValueText,
    IndexerDeclarationSyntax => "this[]",
    EventDeclarationSyntax n => n.Identifier.ValueText,
    _ => node.Kind().ToString()
};

// Return explicit formal parameters in declaration order, including record and
// class primary constructors, delegates and indexers; implicit value is excluded.
static ParameterSyntax[] Parameters(SyntaxNode node) => node switch
{
    TypeDeclarationSyntax n => n.ParameterList?.Parameters.ToArray() ?? [],
    DelegateDeclarationSyntax n => n.ParameterList.Parameters.ToArray(),
    BaseMethodDeclarationSyntax n => n.ParameterList.Parameters.ToArray(),
    LocalFunctionStatementSyntax n => n.ParameterList.Parameters.ToArray(),
    IndexerDeclarationSyntax n => n.ParameterList.Parameters.ToArray(),
    _ => []
};

// Return explicitly declared generic parameters in order; inherited enclosing
// generic parameters belong to their own declaration.
static string[] TypeParameters(SyntaxNode node)
{
    var list = node switch
    {
        TypeDeclarationSyntax n => n.TypeParameterList,
        DelegateDeclarationSyntax n => n.TypeParameterList,
        MethodDeclarationSyntax n => n.TypeParameterList,
        LocalFunctionStatementSyntax n => n.TypeParameterList,
        _ => null
    };
    return list?.Parameters.Select(p => p.Identifier.ValueText).ToArray() ?? [];
}

// Return the syntactic result type of declarations for which XML returns applies,
// or null for constructors, properties, events and non-returning types.
static TypeSyntax? ReturnType(SyntaxNode node) => node switch
{
    MethodDeclarationSyntax n => n.ReturnType,
    DelegateDeclarationSyntax n => n.ReturnType,
    OperatorDeclarationSyntax n => n.ReturnType,
    ConversionOperatorDeclarationSyntax n => n.Type,
    LocalFunctionStatementSyntax n => n.ReturnType,
    _ => null
};

// Recognize ordinary and XML comments, but not directives or disabled source.
static bool IsComment(SyntaxTrivia trivia) =>
    trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
    || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
    || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
    || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

// Collect contiguous comments immediately preceding the declaration, including
// comments preceding attributes. Blank lines separate unrelated comments.
static SyntaxTrivia[] Attached(SyntaxNode node)
{
    var parts = new List<SyntaxTrivia>();
    int breaks = 0;
    foreach (var trivia in node.GetLeadingTrivia().Reverse())
    {
        if (trivia.IsKind(SyntaxKind.WhitespaceTrivia)) continue;
        if (trivia.IsKind(SyntaxKind.EndOfLineTrivia))
        {
            if (++breaks > 1) break;
            continue;
        }
        if (!IsComment(trivia)) break;
        parts.Add(trivia);
        breaks = 0;
    }
    parts.Reverse();
    return parts.ToArray();
}

// Return a top-level XML element's local name, excluding XML text/formatting nodes.
static string? ElementName(XmlNodeSyntax node) => node switch
{
    XmlElementSyntax n => n.StartTag.Name.LocalName.ValueText,
    XmlEmptyElementSyntax n => n.Name.LocalName.ValueText,
    _ => null
};

// Return the explicit name attribute of a param/typeparam tag, or null if absent.
static string? AttributeName(XmlNodeSyntax node)
{
    var attributes = node switch
    {
        XmlElementSyntax n => n.StartTag.Attributes,
        XmlEmptyElementSyntax n => n.Attributes,
        _ => default
    };
    return attributes.OfType<XmlNameAttributeSyntax>()
        .FirstOrDefault(a => a.Name.LocalName.ValueText == "name")?.Identifier.Identifier.ValueText;
}

// Determine whether a documentation element contains nonblank text or a nested
// element (for example see/paramref). An empty element itself is not a description.
static bool HasContent(XmlNodeSyntax node) => node is XmlElementSyntax e &&
    e.Content.Any(c => c is XmlElementSyntax or XmlEmptyElementSyntax ||
        c is XmlTextSyntax t && t.TextTokens.Any(s => !string.IsNullOrWhiteSpace(s.ValueText)));

// Return the missing and invalid XML contract tags for one declaration. Ordinary
// comments are accepted for local functions, for which XML docs do not attach
// as member documentation. Inheritdoc is recorded separately, not assumed resolved.
static ContractEntry Describe(SyntaxNode node)
{
    var comments = Attached(node);
    var tags = comments.Select(t => t.GetStructure()).OfType<DocumentationCommentTriviaSyntax>()
        .SelectMany(d => d.Content).Where(n => ElementName(n) != null).ToArray();
    var expectedParams = Parameters(node).Select(p => p.Identifier.ValueText).ToArray();
    var expectedTypes = TypeParameters(node);
    var returned = ReturnType(node);
    bool needsReturns = returned != null &&
        !(returned is PredefinedTypeSyntax p && p.Keyword.IsKind(SyntaxKind.VoidKeyword));
    var missing = new List<string>();
    var invalid = new List<string>();
    string category = Category(node);
    bool hasSummary = tags.Any(n => ElementName(n) == "summary" && HasContent(n));
    bool inherited = tags.Any(n => ElementName(n) == "inheritdoc");

    // Check exact parameter correspondence and sufficient nonblank descriptions.
    void CheckNamed(string tag, string[] expected)
    {
        var matching = tags.Where(n => ElementName(n) == tag).ToArray();
        foreach (string name in expected)
            if (!matching.Any(n => AttributeName(n) == name && HasContent(n)))
                missing.Add(tag + ":" + name);
        foreach (var group in matching.GroupBy(AttributeName))
        {
            if (group.Key == null || !expected.Contains(group.Key))
                invalid.Add(tag + ":unknown:" + (group.Key ?? "(missing name)"));
            if (group.Count() > 1)
                invalid.Add(tag + ":duplicate:" + (group.Key ?? "(missing name)"));
        }
    }

    if (category == "local")
    {
        if (comments.Length == 0) missing.Add("comment");
    }
    else
    {
        if (!hasSummary) missing.Add("summary");
        CheckNamed("param", expectedParams);
        CheckNamed("typeparam", expectedTypes);
        if (needsReturns && !tags.Any(n => ElementName(n) == "returns" && HasContent(n)))
            missing.Add("returns");
        if (!needsReturns && tags.Any(n => ElementName(n) == "returns"))
            invalid.Add("returns:not applicable");
        foreach (string tag in new[] { "summary", "returns", "value" })
            if (tags.Count(n => ElementName(n) == tag) > 1) invalid.Add(tag + ":duplicate");
    }
    return new ContractEntry(node.SpanStart, node.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
        node.Kind().ToString(), category, Name(node), comments.Length > 0, hasSummary,
        inherited, expectedParams, expectedTypes, needsReturns, missing.ToArray(), invalid.ToArray());
}

// Flatten significant C# tokens and trivia exactly, retaining comments inside
// string literals, directives and disabled text while ignoring actual comment trivia.
static IEnumerable<string> Significant(SyntaxNode root) => root.DescendantTokens().SelectMany(token =>
    token.LeadingTrivia.Where(t => !IsComment(t) && !t.IsKind(SyntaxKind.WhitespaceTrivia)
        && !t.IsKind(SyntaxKind.EndOfLineTrivia)).Select(t => $"trivia:{t.RawKind}:{t.ToFullString()}")
    .Append($"token:{token.RawKind}:{token.Text}")
    .Concat(token.TrailingTrivia.Where(t => !IsComment(t) && !t.IsKind(SyntaxKind.WhitespaceTrivia)
        && !t.IsKind(SyntaxKind.EndOfLineTrivia)).Select(t => $"trivia:{t.RawKind}:{t.ToFullString()}")));

// Return exact nonblank comment lines in source order. Line-level comparison
// allows adding XML tags inside existing Roslyn documentation trivia, unlike
// byte equality of entire comment blocks. Only line endings are normalized.
static IEnumerable<string> CommentLines(SyntaxNode root) =>
    root.DescendantTrivia().Where(IsComment).SelectMany(t =>
        t.ToFullString().Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        .Where(line => !string.IsNullOrWhiteSpace(line));

// Verify that every original comment line survives in order, allowing inserted
// lines; this does not assert that an inserted comment is semantically correct.
static bool Preserved(SyntaxNode before, SyntaxNode after)
{
    using var next = CommentLines(after).GetEnumerator();
    foreach (string old in CommentLines(before))
    {
        bool found = false;
        while (next.MoveNext())
            if (old == next.Current) { found = true; break; }
        if (!found) return false;
    }
    return true;
}

// Report per-file contract gaps and, in verification mode, preservation evidence.
// The command accepts a scope of unique relative paths. It does not edit sources.
bool complete = args.Length == 5 && args[0] == "verify-complete";
bool verify = complete || (args.Length == 5 && args[0] == "verify");
bool inventory = args.Length == 4 && args[0] == "inventory";
if (!verify && !inventory)
{
    Console.Error.WriteLine("Usage: ContractAudit inventory CURRENT SCOPE REPORT | verify BASELINE CURRENT SCOPE REPORT | verify-complete BASELINE CURRENT SCOPE REPORT");
    return 2;
}
string current = Path.GetFullPath(args[verify ? 2 : 1]);
string scope = args[verify ? 3 : 2];
string output = args[verify ? 4 : 3];
string? baseline = verify ? Path.GetFullPath(args[1]) : null;
var paths = File.ReadLines(scope).Select(s => s.Trim()).Where(s => s.Length > 0 && !s.StartsWith('#')).ToArray();
if (paths.Length == 0 || paths.Distinct(StringComparer.Ordinal).Count() != paths.Length ||
    paths.Any(p => Path.IsPathRooted(p) || p.Split('/', '\\').Contains("..")))
    throw new InvalidDataException("Scope must contain unique relative paths.");

var files = new List<FileEntry>();
bool ok = true;
foreach (string path in paths)
{
    var root = Parse(File.ReadAllText(Path.Combine(current, path)), path);
    var entries = Declarations(root).Select(Describe).ToArray();
    bool? tokensMatch = null, commentsPreserved = null;
    string[] newInvalid = [];
    if (verify)
    {
        var before = Parse(File.ReadAllText(Path.Combine(baseline!, path)), path);
        tokensMatch = Significant(before).SequenceEqual(Significant(root), StringComparer.Ordinal);
        commentsPreserved = Preserved(before, root);
        var prior = Declarations(before).Select(Describe).ToArray();
        // Existing legacy invalid tags remain visible. A new invalid tag fails the verification.
        newInvalid = entries.SelectMany((d, i) => d.Invalid.Except(
            i < prior.Length ? prior[i].Invalid : [], StringComparer.Ordinal)
            .Select(tag => $"{d.Line}:{d.Name}:{tag}")).ToArray();
        ok &= tokensMatch == true && commentsPreserved == true && newInvalid.Length == 0;
    }
    if (complete)
        ok &= entries.All(d => d.Missing.Length == 0 && d.Invalid.Length == 0);
    files.Add(new FileEntry(path, entries, tokensMatch, commentsPreserved, newInvalid));
}

// Persist an inventory even when gaps are found. Gaps are deliberately not a
// regression failure in inventory/verify: use verify-complete for closed scopes.
var options = new JsonSerializerOptions { WriteIndented = true };
using (var stream = new FileStream(output, FileMode.CreateNew))
    JsonSerializer.Serialize(stream, files, options);
Console.WriteLine($"{(ok ? "PASS" : "FAIL")}: {files.Count} files, {files.Sum(f => f.Declarations.Length)} declarations, "
    + $"{files.Sum(f => f.Declarations.Count(d => d.Missing.Length != 0))} with structural gaps.");
return ok ? 0 : 1;

/// <summary>Structural XML contract observation for one explicitly declared source member.</summary>
/// <param name="Position">UTF-16 source position of the declaration.</param>
/// <param name="Line">One-based starting line in the inspected file.</param>
/// <param name="Kind">Roslyn syntax kind.</param>
/// <param name="Category">Type, routine, local function or property category.</param>
/// <param name="Name">Readable source declaration name.</param>
/// <param name="AttachedComment">Whether a directly attached ordinary or XML comment is present.</param>
/// <param name="Summary">Whether a nonblank XML summary is directly attached.</param>
/// <param name="Inheritdoc">Whether an inheritdoc element is present, without resolving it.</param>
/// <param name="Parameters">Explicit formal parameter names.</param>
/// <param name="TypeParameters">Explicit generic parameter names.</param>
/// <param name="NeedsReturns">Whether a non-void return type requires a returns element.</param>
/// <param name="Missing">Required structural tags or local comment absent or blank.</param>
/// <param name="Invalid">Unexpected or duplicate structural tags.</param>
sealed record ContractEntry(int Position, int Line, string Kind, string Category, string Name,
    bool AttachedComment, bool Summary, bool Inheritdoc, string[] Parameters, string[] TypeParameters,
    bool NeedsReturns, string[] Missing, string[] Invalid);

/// <summary>Audit evidence for one source file in the scoped inventory.</summary>
/// <param name="Path">Repository-relative source path.</param>
/// <param name="Declarations">Structural contract observations in source order.</param>
/// <param name="TokensMatch">Whether significant tokens match baseline, or null for inventory.</param>
/// <param name="CommentsPreserved">Whether original comment lines survive, or null for inventory.</param>
/// <param name="NewInvalid">Invalid tags introduced since baseline, if verifying.</param>
sealed record FileEntry(string Path, ContractEntry[] Declarations, bool? TokensMatch,
    bool? CommentsPreserved, string[] NewInvalid);
