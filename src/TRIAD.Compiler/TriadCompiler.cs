using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Triad.Tir;
using Triad.Tir.Text;

namespace Triad.Language;

/// <summary>
/// Frontend diagnostic located in the original TRIAD source, including an imported module or
/// interpolation expression.
/// </summary>
/// <param name="source">Source file or diagnostic source label.</param>
/// <param name="line">One-based line of the diagnostic.</param>
/// <param name="column">One-based column of the diagnostic.</param>
/// <param name="message">Details of the frontend failure.</param>
public sealed class TriadException(string source, int line, int column, string message)
    : Exception($"{source}({line},{column}): {message}");
/// <summary>
/// Successful compilation result: raw TIR, the validated immutable execution snapshot,
/// emitted textual IR and any source-selected target.
/// </summary>
/// <param name="Program">Parsed, unvalidated raw IR model.</param>
/// <param name="Validated">Validated, detached snapshot used by execution and backend consumers.</param>
/// <param name="TirText">Generated textual TIR from the frontend.</param>
public sealed record Compilation(TirProgram Program, ValidatedProgram Validated, string TirText)
{
    /// <summary>
    /// Optional source-selected target, validated before compilation succeeds.
    /// </summary>
    public TriadTarget? Target { get; init; }
}

/// <summary>
/// Experimental fixed-factor policies used when lowering growable array append operations;
/// these are not fixed-capacity policies.
/// </summary>
public enum ArrayGrowthPolicy { ThreeHalves, Double, Triple }

/// <summary>
/// Compiles statically typed TRIAD source into validated SSA TIR. Partial declarations
/// implement individual language features without a separate runtime for each feature.
/// </summary>
public static partial class TriadCompiler
{
    /// <summary>
    /// Compile source with the ordinary language profile. The optional resolver supplies
    /// explicitly imported module text; syntax and type failures are reported as source
    /// diagnostics.
    /// </summary>
    /// <param name="text">TRIAD source text to tokenize, bind and lower.</param>
    /// <param name="source">Diagnostic source name, also used as entry module identity.</param>
    /// <param name="moduleResolver">Optional callback from an explicitly imported module name to its TRIAD source.</param>
    /// <returns>Raw and validated TIR with emitted text and any selected target.</returns>
    /// <exception cref="ArgumentNullException">Source text is null.</exception>
    /// <exception cref="TriadException">Source or imported declarations fail frontend checks.</exception>
    public static Compilation Compile(string text, string source = "<input>", Func<string,string>? moduleResolver = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new Compiler(text, source).Compile(moduleResolver);
    }

    // Experimental expanded-VM lowering; ordinary Compile retains legacy semantics.
    /// <summary>
    /// Compile using the experimental fixed-factor append lowering with no module resolver.
    /// </summary>
    /// <param name="text">Entry source text.</param>
    /// <param name="policy">Growth factor selection for eligible growable arrays, not a fixed capacity limit.</param>
    /// <param name="source">Diagnostic source name.</param>
    /// <returns>Compilation containing validated IR and its generated text.</returns>
    public static Compilation CompileWithGrowingPush(string text, ArrayGrowthPolicy policy, string source = "<input>") =>
        CompileWithGrowingPush(text, policy, source, null);

    /// <summary>
    /// Compile with a selected fixed-factor growth policy and module resolver, leaving
    /// experimental bulk string-array mutation disabled.
    /// </summary>
    /// <param name="text">Entry source text.</param>
    /// <param name="policy">Fixed-factor lowering policy.</param>
    /// <param name="source">Diagnostic source name.</param>
    /// <param name="moduleResolver">Optional imported-module source lookup.</param>
    /// <returns>Validated compilation with bulk string-array mutation disabled.</returns>
    public static Compilation CompileWithGrowingPush(string text, ArrayGrowthPolicy policy, string source, Func<string,string>? moduleResolver) =>
        CompileWithGrowingPush(text, policy, false, source, moduleResolver);

    // Keep the previous copy-based bulk path available as a research control.
    /// <summary>
    /// Compile with fixed-factor growth and an optional bulk string-array mutation path,
    /// retaining the copy-based path as a research control.
    /// </summary>
    /// <param name="text">Entry source text.</param>
    /// <param name="policy">Defined experimental growth policy.</param>
    /// <param name="enableStringArrayBulkMutation">Whether to opt into the bulk string-array mutation lowering.</param>
    /// <param name="source">Diagnostic source name.</param>
    /// <param name="moduleResolver">Optional lookup of explicitly imported source modules.</param>
    /// <returns>Raw and validated TIR and emitted text for the selected profile.</returns>
    /// <exception cref="ArgumentNullException">Source text is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The growth policy value is not defined.</exception>
    public static Compilation CompileWithGrowingPush(string text, ArrayGrowthPolicy policy, bool enableStringArrayBulkMutation,
        string source = "<input>", Func<string,string>? moduleResolver = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!Enum.IsDefined(policy)) throw new ArgumentOutOfRangeException(nameof(policy));
        return new Compiler(text, source) { GrowthPolicy = policy, StringArrayBulkMutation = enableStringArrayBulkMutation }.Compile(moduleResolver);
    }

    // Experimental adaptive policy; keep fixed-factor research policies unchanged.
    /// <summary>
    /// Compile using adaptive append growth while leaving experimental string-array bulk
    /// mutation disabled.
    /// </summary>
    /// <param name="text">Entry source text.</param>
    /// <param name="source">Diagnostic source name.</param>
    /// <param name="moduleResolver">Optional imported-module source lookup.</param>
    /// <returns>Validated TIR compilation produced with adaptive growth.</returns>
    public static Compilation CompileWithAdaptivePush(string text, string source = "<input>", Func<string,string>? moduleResolver = null) =>
        CompileWithAdaptivePush(text, false, source, moduleResolver);

    /// <summary>
    /// Compile with adaptive push lowering enabled and optionally enable bulk string-array
    /// mutation. The default Compile path is intentionally separate for research comparisons.
    /// </summary>
    /// <param name="text">Entry source text.</param>
    /// <param name="enableStringArrayBulkMutation">Whether to enable the optional bulk string-array mutation lowering.</param>
    /// <param name="source">Diagnostic source name.</param>
    /// <param name="moduleResolver">Optional imported-module source lookup.</param>
    /// <returns>Raw and validated TIR with emitted text under the adaptive profile.</returns>
    /// <exception cref="ArgumentNullException">Source text is null.</exception>
    public static Compilation CompileWithAdaptivePush(string text, bool enableStringArrayBulkMutation,
        string source = "<input>", Func<string,string>? moduleResolver = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new Compiler(text, source) { AdaptivePush = true, StringArrayBulkMutation = enableStringArrayBulkMutation }.Compile(moduleResolver);
    }

    // Backward-compatible entry point for the experimental array identity profile.
    /// <summary>
    /// Compatibility name for the opt-in array identity compilation profile.
    /// </summary>
    /// <param name="text">Entry source text.</param>
    /// <param name="source">Diagnostic source name.</param>
    /// <param name="moduleResolver">Optional imported-module source lookup.</param>
    /// <returns>Same compilation profile as CompileWithArrayIdentities.</returns>
    public static Compilation CompileWithStringArrayIdentities(string text, string source = "<input>",
        Func<string,string>? moduleResolver = null) =>
        CompileWithArrayIdentities(text, source, moduleResolver);

    // Opt-in source semantics for named array bindings.
    // Other array types and interprocedural boundaries retain value copies.
    /// <summary>
    /// Compile with opt-in named array identity binding while retaining value-copy semantics at
    /// the other documented boundaries.
    /// </summary>
    /// <param name="text">Entry source text.</param>
    /// <param name="source">Diagnostic source name.</param>
    /// <param name="moduleResolver">Optional imported-module source lookup.</param>
    /// <returns>Validated IR and emitted text for the identity profile.</returns>
    /// <exception cref="ArgumentNullException">Source text is null.</exception>
    public static Compilation CompileWithArrayIdentities(string text, string source = "<input>",
        Func<string,string>? moduleResolver = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new Compiler(text, source) { ArrayIdentities = true }.Compile(moduleResolver);
    }

    /// <summary>
    /// A lexical token with its original spelling and source coordinates; the optional file
    /// identity survives import and interpolation parsing.
    /// </summary>
    /// <param name="Text">Original token spelling.</param>
    /// <param name="Line">One-based source line.</param>
    /// <param name="Column">One-based source column.</param>
    /// <param name="Source">Optional filename or diagnostic source label.</param>
    private sealed record Token(string Text, int Line, int Column, string? Source = null);
    /// <summary>
    /// Recognize quoted character or string tokens before numeric or identifier binding.
    /// </summary>
    /// <param name="token">Lexical token to inspect.</param>
    /// <returns>True for a nonempty spelling beginning with a character or string quote.</returns>
    private static bool IsTextLiteral(Token token)=>token.Text.Length>0&&token.Text[0] is '\'' or '"';
    /// <summary>
    /// Unbound expression tree produced by the parser; operand, argument, choice,
    /// explicit-type and member fields describe syntax rather than emitted SSA values.
    /// </summary>
    /// <param name="At">Token anchoring the expression, often an operator or member name.</param>
    /// <param name="Left">Left operand or receiver, if present.</param>
    /// <param name="Right">Right operand or unary operand, if present.</param>
    /// <param name="Choices">Ordered alternative expressions or aggregate elements, if present.</param>
    /// <param name="Parenthesized">Whether explicit parentheses enclosed the expression.</param>
    /// <param name="Arguments">Call or index argument expressions, when present.</param>
    /// <param name="ExplicitType">Explicit type annotation carried by syntax.</param>
    /// <param name="Text">Optional decoded or auxiliary literal text.</param>
    /// <param name="ArgumentNames">Optional argument names for named calls.</param>
    private sealed record Expr(Token At, Expr? Left = null, Expr? Right = null,
        Expr[]? Choices = null, bool Parenthesized = false, Expr[]? Arguments = null, TirType? ExplicitType = null, string? Text = null, string[]? ArgumentNames = null);
    // Every expression is fully typed before emission, including unselected arms.
    /// <summary>
    /// Fully typed expression tree, including selected operation, operands and callable or
    /// nominal context; it does not yet emit SSA.
    /// </summary>
    /// <param name="At">Source token for diagnostics.</param>
    /// <param name="Type">Resolved expression result type.</param>
    /// <param name="Operation">Frontend lowering operation identifier.</param>
    /// <param name="Name">Optional local name, member path or other operation-specific name.</param>
    /// <param name="Number">Exact integer payload or rational numerator.</param>
    /// <param name="Left">Bound left operand or receiver.</param>
    /// <param name="Right">Bound right operand.</param>
    /// <param name="Choices">Bound alternatives or positional arguments.</param>
    /// <param name="Function">Resolved function for an inlined operation or call.</param>
    /// <param name="Denominator">Rational denominator for literal forms that require it.</param>
    /// <param name="Text">Optional text payload or operation-specific spelling.</param>
    /// <param name="Nominal">Nominal enum identity, if any.</param>
    /// <param name="Constraint">Protocol constraint retained from generic binding, if any.</param>
    private sealed record Bound(Token At, TirType Type, string Operation, string? Name = null,
        BigInteger Number = default, Bound? Left = null, Bound? Right = null, Bound[]? Choices = null, Function? Function = null, BigInteger Denominator = default, string? Text = null, EnumDefinition? Nominal = null,ProtocolDefinition? Constraint=null);
    /// <summary>
    /// Parsed statement tree covering declarations, mutation, control flow, receiver
    /// destinations, scoped algebra/rounding and array capacity specifications.
    /// </summary>
    /// <param name="At">Token identifying the statement and its source location.</param>
    /// <param name="Name">Optional declared or assigned name.</param>
    /// <param name="Type">Optional declaration type.</param>
    /// <param name="Mutable">Whether the declaration permits mutation.</param>
    /// <param name="Value">Optional expression for initialization, condition, update or return.</param>
    /// <param name="Body">Primary body, when present.</param>
    /// <param name="Else">Fallback body, when present.</param>
    /// <param name="Arms">Polarity arms keyed by signed trit value.</param>
    /// <param name="Algebra">Optional scoped algebra selection.</param>
    /// <param name="Update">Optional assignment or update operator.</param>
    /// <param name="Rounding">Optional scoped rounding mode.</param>
    /// <param name="Destination">Optional structured destination expression.</param>
    /// <param name="Initializer">Optional counted-loop initializer.</param>
    /// <param name="Step">Optional counted-loop update clause.</param>
    /// <param name="Capacity">Optional capacity expression for array declarations.</param>
    /// <param name="Policy">Optional encoded array capacity or length policy.</param>
    /// <param name="Nominal">Optional source enum identity.</param>
    /// <param name="Constraint">Optional protocol constraint associated with the declaration.</param>
    private sealed record Statement(Token At, string? Name = null, TirType? Type = null, bool Mutable = false,
        Expr? Value = null, List<Statement>? Body = null, List<Statement>? Else = null,
        Dictionary<int,List<Statement>>? Arms = null, string? Algebra = null, string? Update = null, string? Rounding = null, Expr? Destination = null, Statement? Initializer = null, Statement? Step = null, Expr? Capacity = null, string? Policy = null, EnumDefinition? Nominal = null,ProtocolDefinition? Constraint=null);
    /// <summary>
    /// Lexical binding of a source name to its current SSA value, mutability,
    /// nominal/constraint information and optional array policy.
    /// </summary>
    /// <param name="Type">Current static source type.</param>
    /// <param name="Mutable">Whether the name can be assigned.</param>
    /// <param name="Value">Current SSA or compiler aggregate value identifier.</param>
    /// <param name="Nominal">Nominal enum identity if applicable.</param>
    /// <param name="Constraint">Protocol constraint if applicable.</param>
    /// <param name="FixedSize">Optional captured fixed size SSA identifier.</param>
    /// <param name="FixedPolicy">Optional fixed capacity or fixed length policy.</param>
    private sealed record Binding(TirType Type, bool Mutable, string Value, EnumDefinition? Nominal = null,ProtocolDefinition? Constraint=null,
        string? FixedSize=null,string? FixedPolicy=null);
    /// <summary>
    /// Mutable compiler-side basic block builder; parameters and instructions are serialized
    /// to TIR only after a terminator has been selected.
    /// </summary>
    /// <param name="name">Unique label used for the emitted TIR block.</param>
    private sealed class Block(string name)
    {
        public string Name = name;
        public List<string> Parameters = [];
        public List<string> Instructions = [];
        public string? Terminator;
    }
    /// <summary>
    /// One compilation session owns lexical tokens, source/module context, expression binding
    /// and SSA construction. Feature-specific partials share these session invariants.
    /// </summary>
    private sealed partial class Compiler
    {
        /// <summary>
        /// Optional fixed-factor research growth policy; null leaves that selection disabled.
        /// </summary>
        internal ArrayGrowthPolicy? GrowthPolicy { get; init; }
        private bool capacitySyntax;
        /// <summary>
        /// Whether eligible growable pushes use adaptive growth lowering.
        /// </summary>
        internal bool AdaptivePush { get; init; }
        /// <summary>
        /// Whether the experimental bulk string-array mutation path is enabled.
        /// </summary>
        internal bool StringArrayBulkMutation { get; init; }
        /// <summary>
        /// Whether named bindings use the opt-in array identity profile.
        /// </summary>
        internal bool ArrayIdentities { get; init; }
        private readonly string source;
        private readonly List<Token> tokens = [];
        private int position, depth, serial, delimiters;
        private TirType returnType = TirType.Ti(12);
        private bool implicitEntry;
        private bool implicitReturnSeen;
        private bool deferredEntryLiteral;
        // A bare signed integer literal has no fixed width until it is bound.
        /// <summary>
        /// Detect a bare integer or signed integer literal whose entry return width can be
        /// inferred later.
        /// </summary>
        /// <param name="e">Parsed expression before contextual binding.</param>
        /// <returns>True only for the recognized unconstrained literal shape.</returns>
        private static bool IsEntryIntegerLiteral(Expr e) =>
            e.ExplicitType is null && e.Choices is null && e.Arguments is null && e.Left is null &&
            (e.Right is null ? BigInteger.TryParse(e.At.Text,out _) :
                e.At.Text is "+" or "-" && e.Right is {Left:null,Right:null,Choices:null,Arguments:null,ExplicitType:null}
                && BigInteger.TryParse(e.Right.At.Text,out _));
        private EnumDefinition? returnNominal;
        private ProtocolDefinition? returnConstraint;
        private bool genericSpecialization;
        private readonly List<Block> blocks = [];
        /// <summary>
        /// Current lookahead token without advancing the lexical cursor.
        /// </summary>
        private Token Current => tokens[position];
        /// <summary>
        /// Attach a diagnostic to the token's defining source, falling back to the active
        /// module or compilation source.
        /// </summary>
        /// <param name="t">Token whose location and source identify the error.</param>
        /// <param name="message">Diagnostic message describing the rejected construct.</param>
        /// <returns>Located exception ready for the caller to throw.</returns>
        private TriadException Error(Token t, string message) => new(t.Source??activeModule?.source??source,t.Line,t.Column,message);
        /// <summary>
        /// Tokenize source while retaining line and column information. Recognize quoted
        /// literals and comments separately from the regex lexer and impose the source-size
        /// limit before scanning.
        /// </summary>
        /// <param name="text">Source text to lex.</param>
        /// <param name="source">Source label attached to its tokens.</param>
        /// <param name="startLine">Initial one-based line, including interpolation offset.</param>
        /// <param name="startColumn">Initial one-based column, including interpolation offset.</param>
        /// <exception cref="TriadException">Source exceeds the size limit or contains invalid lexical syntax.</exception>
        public Compiler(string text, string source, int startLine=1, int startColumn=1)
        {
            this.source=source;
            if(text.Length>100_000)throw new TriadException(source,1,1,"Source exceeds 100,000 characters.");
            int line=startLine,column=startColumn;
            // Polarity labels precede numbers and signs: 0=> is one token.
            var pattern=new Regex(@"\G(\s+|//[^\r\n]*|-=>|0=>|\+=>|<=>|::=|:=|~=|->|<=|>=|==|!=|&&|\|\||\.\.\.|\.\.<|\+\+|--|[+*/%&|^\-]=|[A-Za-z_][A-Za-z_0-9]*|[0-9]+(?:\.[0-9]+)?(?:[eE][+\-]?[0-9]+)?i?|[\[\]{}();:,.@&|^+*/%<>=!\-])");
            for(int i=0;i<text.Length;)
            {
                if(text[i] is '\'' or '"')
                {
                    try {int end=SourceLiteralEnd(text,i);tokens.Add(new(text[i..end],line,column,source));column+=end-i;i=end;continue;}
                    catch(FormatException e){throw new TriadException(source,line,column,e.Message);}
                }
                if(text[i]=='/' && i+1<text.Length && text[i+1]=='*')
                {
                    int end=text.IndexOf("*/",i+2,StringComparison.Ordinal);
                    if(end<0)throw new TriadException(source,line,column,"Unterminated block comment.");
                    end+=2;
                    while(i<end){if(text[i++]=='\n'){line++;column=1;}else column++;}
                    continue;
                }
                var m=pattern.Match(text,i);
                if(!m.Success)throw new TriadException(source,line,column,$"Unexpected character '{text[i]}'.");
                string s=m.Value;
                if(!char.IsWhiteSpace(s[0])&&!s.StartsWith("//"))tokens.Add(new(s,line,column,source));
                foreach(char c in s){if(c=='\n'){line++;column=1;}else column++;}
                i+=s.Length;
            }
            tokens.Add(new("<eof>",line,column,source));
        }
        /// <summary>
        /// Whether the current token begins on a later line than the preceding consumed token.
        /// </summary>
        private bool NewLine => position>0 && Current.Line>tokens[position-1].Line;
        /// <summary>
        /// Whether an expression may continue across the current boundary, including inside
        /// parentheses or brackets.
        /// </summary>
        private bool Continues => delimiters>0 || !NewLine;
        /// <summary>
        /// Consume the current token and maintain nesting counts for parentheses and
        /// brackets, which determine whether newlines end statements.
        /// </summary>
        /// <returns>Consumed token; the EOF sentinel is returned without advancing.</returns>
        private Token Take()
        {
            var t=Current;
            if(t.Text!="<eof>")position++;
            if(t.Text is "(" or "[")delimiters++;
            else if(t.Text is ")" or "]")delimiters--;
            return t;
        }
        /// <summary>
        /// Consume a semicolon or accept a permitted newline/end-of-block; header clauses may
        /// require an explicit semicolon.
        /// </summary>
        /// <param name="required">Whether only an explicit semicolon is allowed, as in a counted-loop header.</param>
        /// <exception cref="TriadException">No permitted statement terminator is present.</exception>
        private void EndStatement(bool required=false)
        {
            if(Match(";"))return;
            if(!required && (NewLine || Current.Text is "<eof>" or "}"))return;
            throw Error(Current,"Expected ';' or a newline after the statement.");
        }
        /// <summary>
        /// Consume an expected spelling if present, without advancing on a mismatch.
        /// </summary>
        /// <param name="s">Exact token spelling to test.</param>
        /// <returns>True if the matching token was consumed; false leaves the cursor unchanged.</returns>
        private bool Match(string s){if(Current.Text!=s)return false;Take();return true;}
        /// <summary>
        /// Consume a required spelling or report the unexpected token at its original
        /// location.
        /// </summary>
        /// <param name="s">Required exact token spelling.</param>
        /// <returns>Matching token consumed from the input.</returns>
        /// <exception cref="TriadException">The expected spelling is absent.</exception>
        private Token Expect(string s){if(Current.Text!=s)throw Error(Current,$"Expected '{s}', found '{Current.Text}'.");return Take();}
        /// <summary>
        /// Read an ASCII identifier and reject language keywords and reserved names.
        /// </summary>
        /// <returns>Consumed non-keyword ASCII identifier token.</returns>
        /// <exception cref="TriadException">The token is not an allowed name.</exception>
        private Token Name()
        {
            var t=Take();
            if(!Regex.IsMatch(t.Text,@"^[A-Za-z_][A-Za-z_0-9]*$")||new[]{"func","let","var","if","else","while","return","trit","Trit","bool","ti","tf","char","string","true","false","algebra","extends","for","in","print","override","infix","prefix","import","public","const","enum","void","float","floatp","complex","complexp","break","continue","struct","protocol","mutating","self","static","init"}.Contains(t.Text))
                throw Error(t,"Expected a variable name (keywords are reserved).");
            return t;
        }
        /// <summary>
        /// Parse a source type while discarding nominal enum identity when the caller only
        /// needs its underlying type.
        /// </summary>
        /// <param name="allowVoid">Whether void is accepted in this type position.</param>
        /// <returns>Parsed representation type without its nominal enum identity.</returns>
        private TirType Type(bool allowVoid=false) => Type(out _, allowVoid);
        /// <summary>
        /// Resolve primitive, float, complex, buffer, generic, struct and nominal enum types.
        /// Enforce width limits, import visibility and unsupported aggregate restrictions.
        /// </summary>
        /// <param name="nominal">Receives the source enum declaration when the annotation names one; otherwise null.</param>
        /// <param name="allowVoid">Whether void is permitted at this position.</param>
        /// <returns>Resolved representation or compiler-internal type.</returns>
        /// <exception cref="TriadException">The type is unknown, inaccessible, malformed or outside supported limits.</exception>
        private TirType Type(out EnumDefinition? nominal, bool allowVoid=false)
        {
            nominal = null;
            if(allowVoid&&Match("void"))return TirType.Void;
            if(genericTypeParameters.TryGetValue(Current.Text,out var genericType))
            {Take();return genericType;}
            if(Match("["))
            {
                Enter();var at=Current;var element=Type(out var elementEnum);Expect("]");depth--;
                if(IsGenericType(element))throw Error(at,"Protocol type parameters cannot be used as array element types.");
                if(IsStruct(element))throw Error(at,"Arrays of structs are not supported yet.");
                if(elementEnum is not null)throw Error(at,"Arrays of nominal enums are not yet supported.");
                if(element.Kind=="buf")throw Error(at,"Nested arrays are not supported yet.");
                return TirType.Buffer(element);
            }
            if(Match("char"))return TirType.Char;
            if(Match("string"))return TirType.String;
            if(Match("trit"))return TirType.Trit;
            if(Match("complex"))return TirType.Complex;
            if(Match("complexp"))return TirType.ComplexP;
            if(Match("float"))return TirType.Tf(18,9);
            if(Match("floatp"))return TirType.Tf(21,6);
            if(Match("bool"))return TirType.Bool;
            if(Match("tf"))
            {
                Expect("<");var precision=Take();Expect(",");var exponent=Take();Expect(">");
                if(!int.TryParse(precision.Text,out int p)||p is <2 or >256)
                    throw Error(precision,"Float precision must be 2..256.");
                if(!int.TryParse(exponent.Text,out int e)||e is <2 or >9)
                    throw Error(exponent,"Float exponent width must be 2..9.");
                return TirType.Tf(p,e);
            }
            // Enum names are nominal at source level, but lower to ti<N> in TIR.
            // Qualified enum types require an explicit import in the defining module.
            if (Current.Text is not ("ti" or "<eof>"))
            {
                var name = Current;
                var owner = this;
                string typeName = name.Text;
                if (tokens[Math.Min(position + 1, tokens.Count - 1)].Text == ".")
                {
                    if (!imports.TryGetValue(typeName, out var imported))
                        throw Error(name, $"Module '{typeName}' must be explicitly imported in this file.");
                    owner = imported;
                    Take(); Expect("."); typeName = Name().Text;
                }
                else if (enums.ContainsKey(typeName)||structs.ContainsKey(typeName)) Take();
                if(owner.structs.TryGetValue(typeName,out var structure))
                {
                    if(owner!=this&&!structure.Public)throw Error(name,$"Struct '{typeName}' is private.");
                    return structure.Type;
                }
                if (owner.enums.TryGetValue(typeName, out var declaration))
                {
                    if (owner != this && !declaration.Public)
                        throw Error(name, $"Enum '{typeName}' is private.");
                    nominal = declaration;
                    return declaration.Type;
                }
                if (owner != this || name.Text != typeName || name.Text != Current.Text)
                    throw Error(name, $"Unknown enum type '{typeName}'.");
            }
            Expect("ti");Expect("<");var width=Take();
            if(!int.TryParse(width.Text,out int n)||n is <1 or >256)throw Error(width,"Type width must be 1..256.");
            Expect(">");return TirType.Ti(n);
        }
        /// <summary>
        /// Charge one level of parser nesting and reject excessively deep syntax.
        /// </summary>
        private void Enter(){if(++depth>128)throw Error(Current,"Nesting exceeds 128.");}
        /// <summary>
        /// Recognize one of the three polarity-arm labels before parsing a labeled body.
        /// </summary>
        /// <param name="s">Lookahead token spelling.</param>
        /// <returns>True for a negative, zero or positive polarity arm label.</returns>
        private static bool IsLabel(string s)=>s is "-=>" or "0=>" or "+=>";
        /// <summary>
        /// Parse a brace-delimited statement list and account for its nesting depth.
        /// </summary>
        /// <returns>Parsed statements inside the consumed braces, in source order.</returns>
        private List<Statement> Body()
        {
            Enter();Expect("{");var result=new List<Statement>();
            while(!Match("}"))result.Add(ParseStatement());
            depth--;return result;
        }
        /// <summary>
        /// Parse a statement in the given syntactic context, including declaration capacity
        /// markers, assignments, calls, branches and loop headers.
        /// </summary>
        /// <param name="header">Whether parsing a counted-loop header clause.</param>
        /// <param name="updateClause">Whether parsing the update clause, where declaration/terminator rules differ.</param>
        /// <returns>Parsed statement carrying source position and feature-specific syntax.</returns>
        private Statement ParseStatement(bool header=false, bool updateClause=false)
        {
            Enter();var at=Current;Statement result;
            if(IsLabel(at.Text))throw Error(at,"Polarity labels cannot be mixed with ordinary statements.");
            if(Current.Text=="@")
            {
                var annotation=Annotation();
                if(annotation.Kind=="derive")throw Error(at,"@derive(equality) applies only to a struct declaration.");
                result=new(at,Body:Body(),Algebra:annotation.Kind=="algebra"?annotation.Value:null,Rounding:annotation.Kind=="rounding"?annotation.Value:null);
            }
            else if(Match("let")||Match("var"))
            {
                bool mutable=at.Text=="var";string name=Name().Text;
                EnumDefinition? nominal = null;
                TirType? type = Match(":") ? Type(out nominal) : null;
                Expr? capacity = null;
                string? policy = null;
                if(type is not null && Match("["))
                {
                    if(type.Kind=="buf" || type==TirType.Void || nominal is not null || IsStruct(type) || IsGenericType(type))
                        throw Error(at,"Unsupported array element type.");
                    type=TirType.Buffer(type);
                    if(!Match("]"))
                    {
                        if(!IdentityArrayElement(type.ElementType!))
                            throw Error(at,"Sized arrays require a supported adaptive array element type.");
                        capacity=Expression();
                        policy=Match("!")?"fixed":Match("=")?"length":"capacity";
                        Expect("]");
                        capacitySyntax=true;
                    }
                }
                var update=Current.Text is ":=" or "::=" or "~="?Take():Expect("=");var value=Expression();EndStatement(header);
                result=new(at,name,type,mutable,value,Update:update.Text=="="?null:update.Text,Nominal:nominal,
                    Capacity:capacity,Policy:policy);
            }
            else if(Match("if")||Match("while"))
            {
                var condition=Expression();List<Statement>? body=null,other=null;
                Dictionary<int,List<Statement>>? arms=null;
                if(at.Text=="if"&&Current.Text=="{"&&IsLabel(tokens[Math.Min(position+1,tokens.Count-1)].Text))
                {
                    Expect("{");arms=[];
                    while(!Match("}"))
                    {
                        var label=Take();
                        if(!IsLabel(label.Text))throw Error(label,"Expected a polarity arm; mixed labeled/unlabeled bodies are prohibited.");
                        int sign=label.Text=="-=>"?-1:label.Text=="0=>"?0:1;
                        if(arms.ContainsKey(sign))throw Error(label,"Duplicate polarity arm.");
                        arms.Add(sign,Current.Text=="{"?Body():[ParseStatement()]);
                    }
                }
                else body=Body();
                if(at.Text=="if"&&Match("else"))
                {
                    if(arms?.Count==3)throw Error(at,"Fallback is unreachable: all three polarities are covered.");
                    other=Body();
                }
                result=new(at,Value:condition,Body:body,Else:other,Arms:arms);
            }
            else if(Match("for"))
            {
                if(Match("("))
                {
                    Statement? initializer=null,step=null;
                    if(!Match(";"))
                    {
                        if(Current.Text is not ("let" or "var") && tokens[Math.Min(position+1,tokens.Count-1)].Text is not ("=" or ":=" or "::=" or "~=" or "."))
                            throw Error(Current,"Counted for initializer requires a declaration or assignment.");
                        initializer=ParseStatement(header:true);
                        if(initializer.Destination is not null&&initializer.Update!="=")throw Error(initializer.At,"Counted for initializer requires assignment.");
                    }
                    Expr condition=Current.Text==";"?new(at with {Text="true"}):Expression();Expect(";");
                    if(Current.Text!=")")
                    {
                        if(tokens[Math.Min(position+1,tokens.Count-1)].Text is not ("." or "=" or ":=" or "::=" or "~=" or "+=" or "-=" or "*=" or "/=" or "%=" or "&=" or "|=" or "^=" or "++" or "--"))
                            throw Error(Current,"Counted for update requires assignment or increment/decrement.");
                        step=ParseStatement(header:true,updateClause:true);
                        if(step.Update is null)throw Error(step.At,"Counted for update requires assignment or increment/decrement.");
                    }
                    Expect(")");result=new(at with {Text="#for-count"},Value:condition,Body:Body(),Initializer:initializer,Step:step);
                }
                else
                {
                    var name=Name();Expect("in");var iterable=Expression();
                    // Ranges are loop-header syntax, not first-class expressions.
                    if(Current.Text is "..." or "..<")
                    {
                        var range=Take();
                        iterable=new(range,Left:iterable,Right:Expression());
                    }
                    result=new(at,name.Text,Value:iterable,Body:Body());
                }
            }
            else if(Match("print"))
            {
                Expect("(");var value=Expression();Expect(")");EndStatement(header);result=new(at,Value:value);
            }
            else if(Current.Text is not ("<eof>" or "return") && tokens[Math.Min(position+1,tokens.Count-1)].Text is "." or "[" or "(")
            {
                var destination=Expression();
                if(Current.Text is ":=" or "::=" or "~=")
                    throw Error(Current,"Explicit copy/snapshot assignment currently requires a named binding; indexed and member destinations are deferred.");
                if(Current.Text is "=" or "+=" or "-=" or "*=" or "/=" or "%=" or "&=" or "|=" or "^=" or "++" or "--")
                {
                    var update=Take();
                    var value=update.Text is "++" or "--"?new Expr(update with {Text="1"}):Expression();
                    if(update.Text!="=")value=new(update with {Text=update.Text is "++"?"+":update.Text is "--"?"-":update.Text[..^1]},destination,value);
                    if(!updateClause)EndStatement(header);
                    result=new(at with {Text="#set-index"},Value:value,Destination:destination,Update:update.Text);
                }
                else {EndStatement(header);result=new(at with {Text="#expression"},Value:destination);}
            }
            else if(Match("break")||Match("continue"))
            {
                EndStatement(header);result=new(at);
            }
            else if(Match("return"))
            {
                Expr? value=NewLine||Current.Text is ";" or "}" or "<eof>"?null:Expression();
                EndStatement(header);result=new(at,Value:value);
            }
            else
            {
                var name=Name();var update=Take();Expr value;
                if(update.Text is "++" or "--")
                    value=new(new(update.Text=="++"?"+":"-",update.Line,update.Column),new(name),new(new("1",update.Line,update.Column)));
                else
                {
                    if(update.Text is not ("=" or ":=" or "::=" or "~=" or "+=" or "-=" or "*=" or "/=" or "%=" or "&=" or "|=" or "^="))
                        throw Error(update,"Expected assignment, compound assignment, or statement increment/decrement.");
                    value=Expression();
                    if(update.Text is not ("=" or ":=" or "::=" or "~="))value=new(new(update.Text[..^1],update.Line,update.Column),new(name),value);
                }
                if(!updateClause)EndStatement(header);result=new(at,name.Text,Value:value,Update:update.Text);
            }
            if(result.Update=="~=" && !ArrayIdentities)
                throw Error(at,"Snapshot assignment requires the experimental array identity source profile.");
            depth--;return result;
        }
        /// <summary>
        /// Return the binding power of a binary operator for precedence-climbing expression
        /// parsing.
        /// </summary>
        /// <param name="op">Operator token spelling.</param>
        /// <returns>Positive operator binding power, or zero if it is not a recognized binary operator.</returns>
        private static int Precedence(string op)=>op switch
        {"||"=>2,"&&"=>3,"|"=>4,"^"=>5,"&"=>6,"==" or "!="=>7,"<=>" or "<" or "<=" or ">" or ">="=>8,"+" or "-"=>9,"*" or "/" or "%"=>10,_=>0};
        /// <summary>
        /// Parse an expression with a minimum binding power, respecting continuation rules
        /// and postfix/member syntax; preserve lazy three-arm selections as syntax until
        /// lowering.
        /// </summary>
        /// <param name="minimum">Lowest binary binding power that may be consumed in this recursive expression.</param>
        /// <returns>Unbound expression tree preserving operand and postfix syntax.</returns>
        private Expr Expression(int minimum=1)
        {
            Enter();Expr left;
            if(Current.Text is "-" or "+" or "!"){var at=Take();left=new(at,Right:Expression(11));}
            else if(Match("(")){left=Expression() with {Parenthesized=true};Expect(")");}
            else if(Current.Text=="[")
            {
                var at=Take();var elements=new List<Expr>();
                if(!Match("]")){do {elements.Add(Expression());}while(Match(","));Expect("]");}
                left=new(at with {Text="#array"},Arguments:elements.ToArray());
            }
            else if(Current.Text is "complex" or "complexp")
            {
                var at = Current;
                var type = Type();
                Expect("(");
                var real = Expression();
                Expect(",");
                var imaginary = Expression();
                Expect(")");
                left = new(at, Arguments:[real, imaginary], ExplicitType:type);
            }
            else if(Current.Text is "tf" or "float" or "floatp")
            {
                var at=Current;var type=Type();
                if(Match("."))
                {
                    var member=Name();
                    if(member.Text is not ("nan" or "infinity"))throw Error(member,"Expected tf<P,E>.nan or tf<P,E>.infinity.");
                    left=new(at with {Text=member.Text},ExplicitType:type);
                }
                else
                {
                    Expect("(");var operand=Expression();Expect(")");
                    left=new(at,Arguments:[operand],ExplicitType:type);
                }
            }
            else if(Current.Text=="TruncateToInt")
            {
                var at=Take();Expect("<");var type=Type();Expect(">");
                if(type.Kind!="ti")throw Error(at,"TruncateToInt requires a ti<N> destination.");
                Expect("(");var operand=Expression();Expect(")");
                left=new(at,Arguments:[operand],ExplicitType:type);
            }
            else
            {
                var t=Take();
                if(!IsTextLiteral(t)&&!Regex.IsMatch(t.Text,@"^([0-9]+(?:\.[0-9]+)?(?:[eE][+\-]?[0-9]+)?i?|[A-Za-z_][A-Za-z_0-9]*)$"))throw Error(t,"Expected an expression.");
                left=IsTextLiteral(t)&&t.Text[0]=='"'?StringExpression(t):new(t);
                if(Current.Text=="("&&Continues)
                {
                    if(IsTextLiteral(t))throw Error(t,"Text literals are not callable.");
                    var (args,names)=CallArguments(FindStruct(t) is not null);
                    left=left with {Arguments=args,ArgumentNames=names};
                }
            }
            while(Continues && Current.Text is "[" or ".")
            {
                var at=Take();
                if(at.Text=="[")
                {
                    Expr? lower=Current.Text is "..." or "..<"?null:Expression();
                    if(Current.Text is "..." or "..<")
                    {
                        var range=Take();
                        Expr? upper=Current.Text=="]"?null:Expression();
                        if(upper is null && (lower is null || range.Text=="..<"))
                            throw Error(range,"Expected a range endpoint.");
                        left=new(at with {Text="#range"},Left:left,Right:lower,
                            Choices:upper is null?[]:[upper],Text:range.Text);
                    }
                    else left=new(at with {Text="#index"},Left:left,Right:lower);
                    Expect("]");
                }
                else
                {
                    var member=Name();Expr[]? args=null;string[]? names=null;
                    if(member.Text is "capacity" or "reserve")capacitySyntax=true;
                    if(member.Text=="toString")
                    {
                        Expect("(");string mode="decimal";
                        if(!Match(")"))
                        {
                            Expect(".");var format=Name();mode=format.Text;
                            if(mode is not ("decimal" or "exact"))throw Error(format,"Expected .decimal or .exact formatting.");
                            Expect(")");
                        }
                        left=new(member with {Text="#format"},Left:left,Text:mode);continue;
                    }
                    if(Continues&&Current.Text=="(")
                    {
                        var qualified=QualifiedMember(new Expr(member with {Text="."+member.Text},Left:left),new());
                        (args,names)=CallArguments(FindStruct(qualified.At) is not null);
                    }
                    left=new(member with {Text="."+member.Text},Left:left,Arguments:args,ArgumentNames:names);
                }
            }
            while(Continues && Precedence(Current.Text)>=minimum)
            {
                var at=Take();left=new(at,left,Expression(Precedence(at.Text)+1));
            }
            if(minimum==1&&Continues&&Match(":"))
            {
                if(!left.Parenthesized&&(left.Left is not null||left.Right is not null||left.Choices is not null))
                    throw Error(left.At,"Parenthesize a compound three-way selector.");
                var negative=Expression(2);Expect(":");var zero=Expression(2);Expect(":");var positive=Expression(2);
                left=new(new(":",left.At.Line,left.At.Column),Left:left,Choices:[negative,zero,positive]);
            }
            depth--;return left;
        }
        /// <summary>
        /// Reserve a unique SSA value name within the compilation session.
        /// </summary>
        /// <returns>Fresh SSA value name unique within this compilation.</returns>
        private string Fresh()=>"%v"+serial++;
        /// <summary>
        /// Create and register a numbered basic block, charging the expansion budget.
        /// </summary>
        /// <returns>New uniquely labeled block builder registered in emission order.</returns>
        private Block NewBlock(){Work();var b=new Block("b"+blocks.Count);blocks.Add(b);return b;}
        /// <summary>
        /// Emit a typed SSA definition into a block, charge compilation work and return its
        /// fresh value name.
        /// </summary>
        /// <param name="b">Block receiving the new instruction.</param>
        /// <param name="type">Result type of the emitted definition.</param>
        /// <param name="op">Text of the TIR operation and operands.</param>
        /// <returns>Fresh SSA identifier assigned to the instruction.</returns>
        private string Emit(Block b,TirType type,string op){Work();string v=Fresh();b.Instructions.Add($"{v}: {type} = {op}");return v;}
        /// <summary>
        /// Identify ordering and equality operators, including three-way comparison.
        /// </summary>
        /// <param name="op">Source operator spelling.</param>
        /// <returns>True for a recognized equality or ordering comparison.</returns>
        private static bool Comparison(string op)=>op is "<=>" or "<" or "<=" or ">" or ">=" or "==" or "!=";
        // Intrinsic expression type, with null for unconstrained integer literals.
        /// <summary>
        /// Infer expression's natural type from syntax and lexical bindings without emitting
        /// instructions.
        /// </summary>
        /// <param name="e">Expression whose natural type is queried.</param>
        /// <param name="env">Visible bindings and their current types.</param>
        /// <param name="nesting">Current recursive binding depth.</param>
        /// <returns>Inferred type when available, otherwise null for context-dependent syntax.</returns>
        private TirType? Natural(Expr e,Dictionary<string,Binding> env,int nesting=0)
        {
            if(nesting>128)throw Error(e.At,"Expression depth exceeds 128.");
            if (ImaginaryLiteral(e)) return TirType.Complex;
            if (ComplexMember(e, env, nesting) is { } memberType) return memberType;
            // rawValue is a property of an enum value, not a module symbol.
            if(e.At.Text==".rawValue" && e.Left is not null)
                return Natural(e.Left,env,nesting+1);
            if(TryStructMethod(e,env,out var method,nesting))return method.ReturnType;
            if(TryStructField(e,env,out var sf,nesting))return sf.Type;
            e=QualifiedMember(e,env);
            if(e.Arguments is not null&&FindStruct(e.At) is { } st)return st.Type;
            if(e.Arguments is not null && TryEnumFromRaw(e.At,out var rawEnum))
                return rawEnum.Type;
            if(e.At.Text is "#interpolation" or "#text-chunk" or "#format")return TirType.String;
            if(IsTextLiteral(e.At))return e.At.Text[0]=='\''?TirType.Char:TirType.String;
            if(IsArrayExpression(e))return ArrayNatural(e,env,nesting+1);
            if(e.ExplicitType is not null)return e.ExplicitType;
            if(e.Arguments is not null&&FloatClassName(e.At.Text) is not null)return TirType.Bool;
            if(e.Arguments is not null)
            {
                if(e.At.Text=="BandedComparison")return TirType.Trit;
                var function=GetFunction(e.At);
                return function.TypeParameters.Length==0?function.ReturnType:
                    SpecializeFunction(function,e.Arguments,env,null,e.At,nesting).ReturnType;
            }
            if(e.Left is null && e.Right is null && e.Choices is null && TryGetConstant(e.At,env,out var constantType))return constantType;
            if(e.Choices is not null)return e.Choices.Select(x=>Natural(x,env,nesting+1)).FirstOrDefault(t=>t is not null);
            if(e.At.Text=="<=>")return TirType.Trit;
            if(Comparison(e.At.Text)||e.At.Text is "true" or "false" or "&&" or "||")return TirType.Bool;
            if(e.Left is null&&e.Right is null)return env.TryGetValue(e.At.Text,out var v)?v.Type:null;
            var lhs = e.Left is null ? null : Natural(e.Left,env,nesting+1);
            if (e.Right is null || lhs is { IsFloat:false, IsComplex:false }) return lhs;
            return NumericContext(lhs, Natural(e.Right,env,nesting+1));
        }
        /// <summary>
        /// Bind syntax to a typed operation tree using lexical and expected-type context.
        /// Check operand types, visibility, nominal identity, protocol constraints and all
        /// lazy arms before any corresponding emission.
        /// </summary>
        /// <param name="e">Parsed expression to type-check.</param>
        /// <param name="env">Visible lexical bindings.</param>
        /// <param name="expected">Expected result type when supplied.</param>
        /// <param name="nesting">Current recursive binding depth.</param>
        /// <param name="allowVoid">Whether a void result is allowed at this use site.</param>
        /// <param name="expectedNominal">Required nominal enum identity, if any.</param>
        /// <param name="expectedConstraint">Required protocol constraint, if any.</param>
        /// <returns>Typed expression tree with resolved lowering operations, without instruction emission.</returns>
        /// <exception cref="TriadException">Syntax cannot be bound under the requested type, visibility or operation rules.</exception>
        private Bound Bind(Expr e,Dictionary<string,Binding> env,TirType? expected=null,int nesting=0,bool allowVoid=false,
            EnumDefinition? expectedNominal=null,ProtocolDefinition? expectedConstraint=null)
        {
            if(nesting>128)throw Error(e.At,"Expression depth exceeds 128.");
            // Lift a real subtree only after binding it at the component format.
            // In particular (a / b) stays a real operation in (a / b) + z.
            if (expected is { IsComplex:true } && !ImaginaryLiteral(e) &&
                Natural(e, env, nesting)?.IsComplex != true && e.Choices is null)
            {
                var real = Bind(e, env, expected.Component, nesting + 1);
                return Pair(e.At, expected, real, Zero(e.At, expected.Component));
            }
            if (ComplexMember(e, env, nesting) is { } memberType)
            {
                if (expected is not null && expected != memberType)
                    throw Error(e.At, $"Expected {expected}, found {memberType}.");
                bool isMethod = e.At.Text is ".conjugate" or ".absSquared";
                if (isMethod ? e.Arguments is not { Length:0 } : e.Arguments is not null)
                    throw Error(e.At, isMethod ? "Expected a zero-argument complex method." : "Use a read-only component without parentheses.");
                string op = e.At.Text switch
                {
                    ".real" => "cx.real", ".imag" => "cx.imag",
                    ".conjugate" => "cx.conj", _ => "cx.abs2"
                };
                return new(e.At, memberType, op, Left:Bind(e.Left!, env, nesting:nesting+1));
            }
            // Handle the enum-value property before qualified-name flattening.
            if(e.At.Text==".rawValue" && e.Left is not null)
            {
                if(e.Arguments is not null)throw Error(e.At,"rawValue is a property, not a function.");
                var value=Bind(e.Left,env,nesting:nesting+1);
                if(value.Nominal is null)throw Error(e.At,"rawValue requires a nominal enum value.");
                var raw=value.Operation=="const"
                    ? new Bound(e.At,value.Type,"const",Number:value.Number)
                    : new Bound(e.At,value.Type,"enum-raw",Right:value);
                if(expected is not null && raw.Type!=expected)
                    throw Error(e.At,$"Expected {expected}, found {raw.Type}; implicit conversions are not allowed.");
                RequireEnumCompatibility(e.At,raw,expected,expectedNominal);
                return raw;
            }
            if(TryStructMethod(e,env,out var method,nesting))
            {
                var bound=BindMethod(e,method,env,nesting);
                if(expected is not null&&bound.Type!=expected)throw Error(e.At,$"Expected {expected}, found {bound.Type}.");
                if(bound.Type==TirType.Void&&!allowVoid)throw Error(e.At,"A void method cannot be used as a value.");
                RequireEnumCompatibility(e.At,bound,expected,expectedNominal);return bound;
            }
            if(TryStructField(e,env,out var field,nesting))
            {
                var receiver=Bind(e.Left!,env,nesting:nesting+1);
                if(expected is not null&&expected!=field.Type)throw Error(e.At,$"Expected {expected}, found {field.Type}.");
                var bound=new Bound(e.At,field.Type,"struct-field",Name:field.Name,Left:receiver,Nominal:field.Nominal);
                RequireEnumCompatibility(e.At,bound,expected,expectedNominal);return bound;
            }
            e=QualifiedMember(e,env);
            if(e.Arguments is not null&&FindStruct(e.At) is { } structure)
                return BindStruct(e,structure,env,expected,nesting);
            if(e.ArgumentNames is not null)throw Error(e.At,"Named arguments are currently supported only for struct construction.");
            if(IsArrayExpression(e))
            {
                var bound=BindArray(e,env,expected,nesting+1);
                if(expected is not null&&bound.Type!=expected)throw Error(e.At,$"Expected {expected}, found {bound.Type}; implicit conversions are not allowed.");
                RequireEnumCompatibility(e.At,bound,expected,expectedNominal);
                return bound;
            }
            Bound result;
            // Choose the contextual operand type for the current expression using the
            // surrounding expected and natural types.
            TirType Context()=>expected??Natural(e,env)??(e.At.Text is "&" or "|" or "^" ? TirType.Trit : TirType.Ti(12));
            // Recursively bind an operand with its requested type, nominal identity and
            // protocol constraint, charging expression nesting.
            Bound Child(Expr x,TirType? type=null,EnumDefinition? nominal=null,ProtocolDefinition? constraint=null)=>
                Bind(x,env,type,nesting+1,expectedNominal:nominal,expectedConstraint:constraint);
            // Build a checked literal in the current numeric context, preserving the
            // literal's source location for diagnostics.
            Bound Literal(BigInteger n)
            {
                var type=Context();
                if(type.IsFloat)return new(e.At,type,"fconst",Number:n,Denominator:BigInteger.One);
                if(!type.IsNumeric)throw Error(e.At,"Integer literals cannot initialize bool; use true or false.");
                if(n<type.MinValue||n>type.MaxValue)throw Error(e.At,$"Literal does not fit {type}.");
                return new(e.At,type,"const",Number:n);
            }
            if (ImaginaryLiteral(e))
            {
                var type = expected ?? TirType.Complex;
                if (!type.IsComplex || e.Arguments is not null)
                    throw Error(e.At, "Imaginary literals require a complex type.");
                var scalar = new Expr(e.At with { Text = e.At.Text[..^1] });
                result = Pair(e.At, type, Zero(e.At, type.Component), Child(scalar, type.Component));
            }
            else if (e.ExplicitType is { IsComplex:true } ctor)
                result = Pair(e.At, ctor, Child(e.Arguments![0], ctor.Component), Child(e.Arguments[1], ctor.Component));
            else if(e.At.Text=="#format"&&IsStruct(Natural(e.Left!,env)))
            {
                if(e.Text!="decimal")throw Error(e.At,"Struct toString does not accept a formatting mode.");
                result=new(e.At,TirType.String,"struct-string",Left:Child(e.Left!));
            }
            else if(e.At.Text=="#format")result=new(e.At,TirType.String,e.Text=="exact"?"format-exact":"format-decimal",Left:Child(e.Left!));
            else if(e.At.Text=="#text-chunk")result=new(e.At,TirType.String,"text-const",Text:e.Text);
            else if(e.At.Text=="#interpolation")
            {
                var parts=e.Arguments!.Select(x=>Child(x)).ToArray();
                result=new(e.At,TirType.String,"text-interpolation",Choices:parts);
            }
            else if(IsTextLiteral(e.At))
            {
                if(e.Arguments is not null)throw Error(e.At,"Text literals are not callable.");
                var type=e.At.Text[0]=='\''?TirType.Char:TirType.String;
                try {result=new(e.At,type,"text-const",Text:TextLiterals.Decode(e.At.Text));}
                catch(FormatException error){throw Error(e.At,error.Message);}
            }
            else if(e.ExplicitType is not null)
            {
                if(e.Arguments is null)result=new(e.At,e.ExplicitType,"special",Name:e.At.Text=="nan"?"nan":"pinf");
                else
                {
                    var argument=e.Arguments[0];
                    var natural=Natural(argument,env);
                    if(e.At.Text=="TruncateToInt")
                    {
                        if(natural is null||!natural.IsFloat)throw Error(e.At,"TruncateToInt requires a typed float operand.");
                        result=new(e.At,e.ExplicitType,"ftoi.checked",Right:Child(argument,natural));
                    }
                    else if(natural is null||natural.IsFloat)
                        result=new(e.At,e.ExplicitType,"fconvert",Right:Child(argument,natural??e.ExplicitType));
                    else
                    {
                        if(natural.Kind!="ti")throw Error(e.At,"Float conversion requires a float or ti<N> operand, not bool or trit.");
                        result=new(e.At,e.ExplicitType,"itof",Right:Child(argument,natural));
                    }
                }
            }
            else if(e.Arguments is not null)
            {
                if(TryEnumFromRaw(e.At,out var declaration))
                {
                    if(e.Arguments.Length!=1)
                        throw Error(e.At,"fromRaw expects exactly one integer argument.");
                    var raw=Child(e.Arguments[0],declaration.Type);
                    if(raw.Nominal is not null)
                        throw Error(e.At,"fromRaw expects the underlying integer type; use rawValue explicitly.");
                    if(raw.Operation=="const")
                    {
                        if(!declaration.Members.Values.Contains(raw.Number))
                            throw Error(e.At,$"Raw value {raw.Number} is not a declared member of enum '{declaration.At.Text}'.");
                        result=new(e.At,declaration.Type,"const",Number:raw.Number,Nominal:declaration);
                    }
                    else result=new(e.At,declaration.Type,"enum-checked",Right:raw,Nominal:declaration);
                }
                else if(FloatClassName(e.At.Text) is string classification)
                {
                    if(e.Arguments.Length!=1)throw Error(e.At,$"{e.At.Text} expects one float argument.");
                    var argument=Child(e.Arguments[0]);
                    if(!argument.Type.IsFloat)throw Error(e.At,$"{e.At.Text} requires a typed float argument.");
                    result=new(e.At,TirType.Bool,"classify",Name:classification,Right:argument);
                }
                else if(e.At.Text=="BandedComparison")
                {
                    if(e.Arguments.Length!=3)throw Error(e.At,"BandedComparison expects three arguments.");
                    var type=e.Arguments.Select(x=>Natural(x,env)).FirstOrDefault(t=>t is not null)??TirType.Ti(12);
                    if(type.Kind!="ti")throw Error(e.At,"BandedComparison requires three matching ti<N> operands.");
                    result=new(e.At,TirType.Trit,"band",Choices:e.Arguments.Select(x=>Child(x,type)).ToArray());
                }
                else
                {
                    var function=GetFunction(e.At);
                    var returnConstraint=GenericReturnConstraint(function,e.Arguments,env,expectedConstraint,nesting);
                    function=SpecializeFunction(function,e.Arguments,env,expected,e.At,nesting);
                    if(e.Arguments.Length!=function.Parameters.Length)throw Error(e.At,$"Function '{function.Name}' expects {function.Parameters.Length} arguments.");
                    var args=e.Arguments.Select((x,i)=>Child(x,function.Parameters[i].Type,function.Parameters[i].Nominal,function.Parameters[i].Constraint)).ToArray();
                    result=new(e.At,function.ReturnType,"call",Choices:args,Function:function,Nominal:function.ReturnNominal,Constraint:returnConstraint);
                }
            }
            else if(e.Choices is not null)
            {
                var selector=Child(e.Left!,TirType.Trit);var type=Context();
                var choices=e.Choices.Select(x=>Child(x,type,expectedNominal,expectedConstraint)).ToArray();
                var constraint=choices.Length>0&&choices.All(choice=>choice.Constraint==choices[0].Constraint)
                    ?choices[0].Constraint:null;
                result=new(e.At,type,"select",Left:selector,Choices:choices,Nominal:expectedNominal,Constraint:constraint);
            }
            else if(e.Left is null&&e.Right is null)
            {
                if(e.At.Text is "true" or "false")result=new(e.At,TirType.Bool,"const",Number:e.At.Text=="true"?1:0);
                else if(BigInteger.TryParse(e.At.Text,out var n))result=Literal(n);
                else if(char.IsAsciiDigit(e.At.Text[0]))
                {
                    var type=Context();
                    if(!type.IsFloat)throw Error(e.At,"Decimal/scientific literals require a tf<P,E> context; no default float format is inferred.");
                    var rational=DecimalLiteral(e.At);
                    result=new(e.At,type,"fconst",Number:rational.Numerator,Denominator:rational.Denominator);
                }
                else if(env.TryGetValue(e.At.Text,out var v))result=new(e.At,v.Type,"name",Name:e.At.Text,Nominal:v.Nominal,Constraint:v.Constraint);
                else if(TryGetConstant(e.At,env,out _))result=BindConstant(e.At);
                else throw Error(e.At,$"Unknown variable '{e.At.Text}'.");
            }
            else if(e.Left is null)
            {
                if(e.At.Text is "+" or "-" && e.Right is {Left:null,Right:null,Choices:null,Arguments:null} && BigInteger.TryParse(e.Right.At.Text,out var n))
                    result=Literal(e.At.Text=="-"?-n:n);
                else
                {
                    var operand=Child(e.Right!,Context());
                    if(operand.Nominal is not null)throw Error(e.At,"Unary operators on enum values require explicit conversion.");
                    if(e.At.Text=="!" ? operand.Type!=TirType.Bool&&operand.Type!=TirType.Trit : !operand.Type.IsNumeric&&!operand.Type.IsFloat&&!operand.Type.IsComplex)
                        throw Error(e.At,"! requires bool or trit; unary +/- requires a numeric value.");
                    var implementation=e.At.Text=="!"&&operand.Type==TirType.Trit?Resolve(e.At,operand.Type,1):null;
                    result=implementation is null?new(e.At,operand.Type,e.At.Text,Right:operand):new(e.At,operand.Type,"call",Choices:[operand],Function:implementation);
                }
            }
            else if(e.At.Text is "&&" or "||")
            {
                // Bind both sides even when one will be skipped at runtime.
                result=new(e.At,TirType.Bool,e.At.Text,
                    Left:Child(e.Left,TirType.Bool),Right:Child(e.Right!,TirType.Bool));
            }
            else if(Comparison(e.At.Text))
            {
                var operandType=NumericContext(Natural(e.Left,env),Natural(e.Right!,env))??TirType.Ti(12);
                if (operandType.IsComplex && e.At.Text is not ("==" or "!="))
                    throw Error(e.At, "Complex values support equality and inequality only.");
                // Preserve nominal identity in enum equality rather than contextually
                // erasing both operands to the shared integer backing type.
                bool enumComparison = EnumOfExpression(e.Left,env) is not null || EnumOfExpression(e.Right!,env) is not null;
                var a=enumComparison?Child(e.Left):Child(e.Left,operandType);
                var b=enumComparison?Child(e.Right!):Child(e.Right!,operandType);
                if(a.Type!=b.Type)throw Error(e.At,"Comparison operands must have matching types.");
                if(a.Nominal is not null || b.Nominal is not null)
                {
                    if(!ReferenceEquals(a.Nominal,b.Nominal) || e.At.Text is not ("==" or "!="))
                        throw Error(e.At,"Enum comparison requires two values of the same enum type and == or !=.");
                }
                if(IsStruct(operandType))
                {
                    if(e.At.Text is not ("==" or "!="))throw Error(e.At,"Structs support only == and != comparisons.");
                    if(!structTypes[operandType].DeriveEquality)throw Error(e.At,$"Struct '{operandType}' must declare @derive(equality) before it can be compared.");
                    result=new(e.At,TirType.Bool,e.At.Text=="=="?"struct-eq":"struct-ne",Left:a,Right:b);
                }
                else
                {
                    if(operandType.Kind=="buf")throw Error(e.At,"Array comparisons are not supported; compare elements or counts.");
                    if(operandType==TirType.Bool&&e.At.Text is not ("==" or "!="))throw Error(e.At,"Boolean values only support == and != comparisons.");
                    if(operandType.IsFloat&&e.At.Text=="<=>")throw Error(e.At,"Float <=> is not supported because NaN is unordered; use ordinary comparisons.");
                    result=new(e.At,e.At.Text=="<=>"?TirType.Trit:TirType.Bool,e.At.Text,Left:a,Right:b);
                }
            }
            else
            {
                var type=e.At.Text=="+" && expected is null && HasArrayLiteralReceiver(e)
                    ? Natural(e,env)??TirType.Buffer(TirType.Ti(12)) : Context();
                if(type.Kind=="buf" && e.At.Text=="+")
                    result=new(e.At,type,"array-concat",Left:Child(e.Left,type),Right:Child(e.Right!,type));
                else if(type==TirType.String&&e.At.Text=="+")
                    result=new(e.At,type,"text-concat",Left:Child(e.Left,type),Right:Child(e.Right!,type));
                else
                {
                var implementation=Resolve(e.At,type,2);
                var left=Child(e.Left,type);var right=Child(e.Right!,type);
                if(left.Nominal is not null || right.Nominal is not null)
                    throw Error(e.At,"Arithmetic on enum values requires an explicit conversion to the backing ti<N> type.");
                result=implementation is null?new(e.At,type,e.At.Text,Left:left,Right:right):new(e.At,type,"call",Choices:[left,right],Function:implementation);
                }
            }
            if(result.Type==TirType.Void&&!allowVoid)throw Error(e.At,"A void call has no value; use it as a standalone statement.");
            if(expected is not null&&result.Type!=expected)throw Error(e.At,$"Expected {expected}, found {result.Type}; implicit conversions are not allowed.");
            RequireEnumCompatibility(e.At,result,expected,expectedNominal);
            if(result.Constraint is { } sourceConstraint&&expectedConstraint is not null&&sourceConstraint!=expectedConstraint)
                throw Error(e.At,$"A value constrained by protocol '{sourceConstraint.Name}' cannot be used in this context.");
            if(result.Constraint is { } concreteContextConstraint&&expected is not null&&expectedConstraint is null)
                throw Error(e.At,$"A value constrained by protocol '{concreteContextConstraint.Name}' cannot be used as concrete type '{expected}' here.");
            if(genericSpecialization&&expectedConstraint is not null&&result.Constraint!=expectedConstraint)
                throw Error(e.At,$"A generic value must satisfy protocol '{expectedConstraint.Name}'.");
            return result;
        }
        /// <summary>
        /// Determine a source expression's nominal enum identity without treating its
        /// underlying integer type as equivalent.
        /// </summary>
        /// <param name="e">Expression whose enum identity is queried.</param>
        /// <param name="env">Visible lexical bindings.</param>
        /// <returns>Resolved nominal enum declaration or null if none is determined.</returns>
        private EnumDefinition? EnumOfExpression(Expr e,Dictionary<string,Binding> env)
        {
            if(TryStructMethod(e,env,out var method))return method.ReturnNominal;
            if(TryStructField(e,env,out var field))return field.Nominal;
            e=QualifiedMember(e,env);
            if(e.Arguments is not null)
                return TryEnumFromRaw(e.At,out var constructed) ? constructed : null;
            if(e.Left is not null || e.Right is not null)return null;
            if(env.TryGetValue(e.At.Text,out var value))return value.Nominal;
            return LookupEnumMember(e.At);
        }
        /// <summary>
        /// Reject implicit conversion between nominal enums or between an enum and its raw
        /// backing integer.
        /// </summary>
        /// <param name="at">Source token for reporting an incompatible use.</param>
        /// <param name="value">Typed value to check.</param>
        /// <param name="expected">Expected representation type.</param>
        /// <param name="nominal">Required source enum identity, if any.</param>
        /// <exception cref="TriadException">The nominal enum use is incompatible.</exception>
        private void RequireEnumCompatibility(Token at, Bound value, TirType? expected, EnumDefinition? nominal)
        {
            if(expected is null && nominal is null)return;
            if(!ReferenceEquals(value.Nominal, nominal))
                throw Error(at, $"Nominal enum mismatch: expected {EnumName(nominal) ?? expected?.ToString()}, found {EnumName(value.Nominal) ?? value.Type.ToString()}; explicit conversion required.");
        }
        /// <summary>
        /// Return the nominal enum declaration name for diagnostics, or null so the caller
        /// can fall back to a type name.
        /// </summary>
        /// <param name="definition">Optional enum declaration to describe.</param>
        /// <returns>Source enum name, or null if the declaration is absent.</returns>
        private static string? EnumName(EnumDefinition? definition) => definition?.At.Text;
        /// <summary>
        /// Emit a typed constant, choosing a default text literal, an exact rational float
        /// literal or an integer/Boolean constant as appropriate.
        /// </summary>
        /// <param name="b">Block receiving the literal definition.</param>
        /// <param name="type">Type of the constant, including admitted text or float types.</param>
        /// <param name="number">Exact numeric payload; text defaults ignore this argument.</param>
        /// <returns>Fresh SSA value containing the constant.</returns>
        private string Const(Block b,TirType type,BigInteger number)=>Emit(b,type,type.IsText?$"text.const {TextLiterals.Quote(type==TirType.Char?"\0":"",type==TirType.Char)}":type.IsFloat?$"fconst {number.ToString(CultureInfo.InvariantCulture)}, 1, {activeRounding}":"const "+number.ToString(CultureInfo.InvariantCulture));
        /// <summary>
        /// Convert a Boolean SSA value explicitly to trit when required by TIR control flow;
        /// preserve an existing trit unchanged.
        /// </summary>
        /// <param name="value">SSA value to use as a condition.</param>
        /// <param name="type">Static type of the condition.</param>
        /// <param name="b">Block receiving any necessary conversion.</param>
        /// <returns>SSA trit selector, unchanged for trit input or converted from bool.</returns>
        private string AsTrit(string value,TirType type,Block b)=>type==TirType.Trit?value:Emit(b,TirType.Trit,$"tconvert.checked {value}");
        /// <summary>
        /// Lower a checked bound expression into executable SSA blocks. Evaluate operands in
        /// source order, turn lazy operators into branches, and return the emitted result or
        /// aggregate handle.
        /// </summary>
        /// <param name="e">Fully bound expression.</param>
        /// <param name="env">Current lexical environment, updated by effectful expression forms.</param>
        /// <param name="current">Current live block, replaced when evaluation creates control flow.</param>
        /// <returns>SSA or aggregate value identifier; empty for void.</returns>
        private string Value(Bound e,Dictionary<string,Binding> env,ref Block current)
        {
            if (e.Operation.StartsWith("cx.", StringComparison.Ordinal))
            {
                string first = Value(e.Left!, env, ref current);
                string operands = e.Right is null ? first : $"{first}, {Value(e.Right, env, ref current)}";
                string mode = e.Operation == "cx.abs2" ? $", {activeRounding}" : "";
                return Emit(current, e.Type, $"{e.Operation} {operands}{mode}");
            }
            if(e.Operation is "struct-new" or "struct-init" or "struct-field")return StructValue(e,env,ref current);
            if(e.Operation is "struct-eq" or "struct-ne")return StructEqualityValue(e,env,ref current);
            if(e.Operation is "text-interpolation" or "text-count" or "text-at" or "text-concat" or "text-slice" or "text-copy")return TextValue(e,env,ref current);
            if(e.Operation is "format-exact" or "format-decimal")
            {
                string operand=Value(e.Left!,env,ref current);
                return Emit(current,TirType.String,$"{(e.Operation=="format-exact"?"text.format.exact":"text.format")} {operand}");
            }
            if(e.Operation=="struct-string")
            {
                string receiver=Value(e.Left!,env,ref current);
                return StructStringValue(receiver,e.Left!.Type,ref current);
            }
            if(e.Operation=="text-const")return Emit(current,e.Type,$"text.const {TextLiterals.Quote(e.Text!,e.Type==TirType.Char)}");
            if(e.Operation=="array-deep-copy")
            {
                string operand=Value(e.Left!,env,ref current);
                return Emit(current,e.Type,$"mem.deepcopy {operand}");
            }
            if(e.Operation.StartsWith("array-",StringComparison.Ordinal))return ArrayValue(e,env,ref current);
            if(e.Operation=="special")return Emit(current,e.Type,$"fconst {e.Name}");
            if(e.Operation is "fconvert" or "itof" or "ftoi.checked" or "classify")
            {
                string operand=Value(e.Right!,env,ref current);
                string operation=e.Operation=="classify"?$"fis.{e.Name}":e.Operation;
                return Emit(current,e.Type,$"{operation} {operand}"+(e.Operation is "fconvert" or "itof"?$", {activeRounding}":""));
            }
            if(e.Operation=="fconst")return Emit(current,e.Type,$"fconst {e.Number.ToString(CultureInfo.InvariantCulture)}, {e.Denominator.ToString(CultureInfo.InvariantCulture)}, {activeRounding}");
            if(e.Operation=="typed-fconst")return Emit(current,e.Type,$"fconst {e.Number.ToString(CultureInfo.InvariantCulture)}, {e.Denominator.ToString(CultureInfo.InvariantCulture)}, evenrank");
            if(e.Operation=="const")return Const(current,e.Type,e.Number);
            if(e.Operation=="enum-raw")return Value(e.Right!,env,ref current);
            if(e.Operation=="enum-checked")
            {
                string raw=Value(e.Right!,env,ref current);
                string values=string.Join(", ", e.Nominal!.Members.Values.Distinct().OrderBy(x=>x)
                    .Select(x=>x.ToString(CultureInfo.InvariantCulture)));
                return Emit(current,e.Type,$"enum.checked {raw}, {values}");
            }
            if(e.Operation=="name")return env[e.Name!].Value;
            if(e.Operation=="band")
            {
                var values=new List<string>();
                foreach(var arg in e.Choices!)values.Add(Value(arg,env,ref current));
                return Emit(current,TirType.Trit,$"tcmp.band {string.Join(", ",values)}");
            }
            if(e.Operation=="method")return MethodValue(e,env,ref current);
            if(e.Operation=="call")
            {
                var values=new List<string>();
                foreach(var arg in e.Choices!){string value=Value(arg,env,ref current);values.Add(CopyAtBoundary(arg,value,current));}
                return Inline(e.Function!,values.ToArray(),ref current);
            }
            if(e.Operation is "&&" or "||")
            {
                string left=Value(e.Left!,env,ref current);
                string selector=AsTrit(left,TirType.Bool,current);
                var evaluate=NewBlock();var skip=NewBlock();
                bool conjunction=e.Operation=="&&";
                current.Terminator=$"switch3 {selector}, {skip.Name}, {(conjunction?skip.Name:evaluate.Name)}, {(conjunction?evaluate.Name:skip.Name)}";
                var rightEnv=new Dictionary<string,Binding>(env);
                var skipEnv=new Dictionary<string,Binding>(env);
                var rightTail=evaluate;
                string right=Value(e.Right!,rightEnv,ref rightTail);
                var paths=new List<(Block? End,Dictionary<string,Binding> Env)>{(rightTail,rightEnv),(skip,skipEnv)};
                var join=Join(env,paths)!;
                string result=Fresh();join.Parameters.Add($"{result}: bool");
                foreach(var (tail,value) in new[]{(rightTail,right),(skip,left)})
                {
                    string edge=tail.Terminator!;
                    tail.Terminator=edge[..^1]+(edge.EndsWith("()",StringComparison.Ordinal)?"":", ")+value+")";
                }
                current=join;return result;
            }
            if(e.Operation=="select")
            {
                string selector=Value(e.Left!,env,ref current);
                var arms=new[]{NewBlock(),NewBlock(),NewBlock()};
                current.Terminator=$"switch3 {selector}, {arms[0].Name}, {arms[1].Name}, {arms[2].Name}";
                var paths=new List<(Block? End,Dictionary<string,Binding> Env)>();var results=new List<string>();
                for(int i=0;i<3;i++)
                {
                    var tail=arms[i];var armEnv=new Dictionary<string,Binding>(env);
                    results.Add(Value(e.Choices![i],armEnv,ref tail));paths.Add((tail,armEnv));
                }
                var join=Join(env,paths)!;string result=AddValueParameters(join,e.Type);
                for(int i=0;i<3;i++)
                {
                    string edge=paths[i].End!.Terminator!;
                    paths[i].End!.Terminator=edge[..^1]+(edge.EndsWith("()",StringComparison.Ordinal)?"":", ")+string.Join(", ",Flatten(results[i]))+")";
                }
                current=join;return result;
            }
            if(e.Left is null)
            {
                string v=Value(e.Right!,env,ref current);
                if(e.Operation=="+")return v;
                if(e.Type.IsComplex)return Emit(current,e.Type,$"cx.neg {v}");
                if(e.Type.IsFloat)
                {
                    string zero=Const(current,e.Type,0);
                    return Emit(current,e.Type,$"fsub {zero}, {v}, {activeRounding}");
                }
                if(e.Type==TirType.Bool)
                {
                    string selector=AsTrit(v,e.Type,current),yes=Const(current,TirType.Bool,1),no=Const(current,TirType.Bool,0);
                    return Emit(current,TirType.Bool,$"tselect3 {selector}, {no}, {yes}, {no}");
                }
                if(e.Type==TirType.Trit)
                {
                    string integer=Emit(current,TirType.Ti(1),$"tconvert.checked {v}");
                    string inverse=Emit(current,TirType.Ti(1),$"tneg.checked {integer}");
                    return Emit(current,TirType.Trit,$"tconvert.checked {inverse}");
                }
                return Emit(current,e.Type,$"tneg.checked {v}");
            }
            string a=Value(e.Left,env,ref current),b=Value(e.Right!,env,ref current);
            if (e.Left.Type.IsComplex)
            {
                string cxOp = e.Operation switch
                {
                    "+" => "add", "-" => "sub", "*" => "mul", "/" => "div",
                    "==" => "eq", "!=" => "ne", _ => throw Error(e.At, "Unknown complex operation.")
                };
                return Emit(current, e.Type, $"cx.{cxOp} {a}, {b}" + (Comparison(e.Operation) ? "" : $", {activeRounding}"));
            }
            if(e.Left.Type.IsFloat)
            {
                string operation=e.Operation switch {"+"=>"fadd","-"=>"fsub","*"=>"fmul","/"=>"fdiv","=="=>"fcmp.eq","!="=>"fcmp.ne","<"=>"fcmp.lt","<="=>"fcmp.le",">"=>"fcmp.gt",">="=>"fcmp.ge",_=>throw new InvalidOperationException("Unknown float operation.")};
                return Emit(current,e.Type,$"{operation} {a}, {b}"+(Comparison(e.Operation)?"":$", {activeRounding}"));
            }
            if(e.Operation=="&")
            {
                string x=Emit(current,TirType.Ti(1),$"tconvert.checked {a}");
                string y=Emit(current,TirType.Ti(1),$"tconvert.checked {b}");
                string cmp=Emit(current,TirType.Trit,$"tcmp3 {x}, {y}");
                return Emit(current,TirType.Trit,$"tselect3 {cmp}, {a}, {a}, {b}");
            }
            if(Comparison(e.Operation))
            {
                if(!e.Left.Type.IsText&&e.Left.Type.Kind!="ti")
                {
                    a=Emit(current,TirType.Ti(1),$"tconvert.checked {a}");
                    b=Emit(current,TirType.Ti(1),$"tconvert.checked {b}");
                }
                string cmp=Emit(current,TirType.Trit,$"{(e.Left.Type.IsText?"text.cmp3":"tcmp3")} {a}, {b}");
                if(e.Operation=="<=>")return cmp;
                string yes=Const(current,TirType.Bool,1),no=Const(current,TirType.Bool,0);
                bool less=e.Operation is "<" or "<=" or "!=",equal=e.Operation is "==" or "<=" or ">=",greater=e.Operation is ">" or ">=" or "!=";
                return Emit(current,TirType.Bool,$"tselect3 {cmp}, {(less?yes:no)}, {(equal?yes:no)}, {(greater?yes:no)}");
            }
            string op=e.Operation switch {"+"=>"tadd.checked","-"=>"tsub.checked","*"=>"tmul.checked","/"=>"tdiv.checked","%"=>"trem",_=>throw new InvalidOperationException("Unknown bound operation.")};
            return Emit(current,e.Type,$"{op} {a}, {b}");
        }
        /// <summary>
        /// Bind an ordinary condition or explicit polarity selector and enforce the permitted
        /// bool/trit result type.
        /// </summary>
        /// <param name="e">Parsed branch condition.</param>
        /// <param name="env">Visible lexical bindings.</param>
        /// <param name="polarity">Whether the condition belongs to a polarity branch requiring a trit selector.</param>
        /// <returns>Bound condition with appropriate static type.</returns>
        private Bound Selector(Expr e,Dictionary<string,Binding> env,bool polarity=false)
        {
            var bound=Bind(e,env);
            if(polarity?bound.Type!=TirType.Trit:bound.Type!=TirType.Trit&&bound.Type!=TirType.Bool)
                throw Error(e.At,polarity?"Polarity branches require a trit selector.":"Conditions require bool or trit; integers have no implicit truthiness.");
            return bound;
        }
        /// <summary>
        /// Format a basic block successor and its ordered, simultaneous SSA edge arguments.
        /// </summary>
        /// <param name="b">Destination basic block.</param>
        /// <param name="args">Current argument SSA values, including any aggregate values to flatten.</param>
        /// <returns>Textual TIR branch target with its argument list.</returns>
        private string Target(Block b,IEnumerable<string> args)=>$"{b.Name}({string.Join(", ",args.SelectMany(Flatten))})";
        /// <summary>
        /// Merge live branch environments, forwarding unchanged values and introducing block
        /// parameters only for differing outer bindings; return null if every path
        /// terminates.
        /// </summary>
        /// <param name="outer">Outer lexical environment whose names may escape the branches.</param>
        /// <param name="paths">Predecessor paths and their environments; terminated paths are ignored.</param>
        /// <returns>Joined block, or null if no path falls through; outer bindings are updated in place.</returns>
        private Block? Join(Dictionary<string,Binding> outer,List<(Block? End,Dictionary<string,Binding> Env)> paths)
        {
            var live=paths.Where(p=>p.End is not null).ToArray();
            if(live.Length==0)return null;
            var join=NewBlock();var keys=outer.Keys.ToArray();
            var changed=keys.Where(k=>live.Select(p=>p.Env[k].Value).Distinct().Count()>1).ToArray();
            foreach(string k in keys)
            {
                if(changed.Contains(k)){string v=AddValueParameters(join,outer[k].Type);outer[k]=outer[k] with {Value=v};}
                else outer[k]=live[0].Env[k];
            }
            foreach(var p in live)p.End!.Terminator="br "+Target(join,changed.Select(k=>p.Env[k].Value));
            return join;
        }
        /// <summary>
        /// Collect pending break and continue paths and their lexical environments for the
        /// innermost loop; lowering later connects these paths to the correct blocks.
        /// </summary>
        private sealed class LoopContext
        {
            /// <summary>
            /// Collected break edges and their lexical environments for the active loop.
            /// </summary>
            public List<(Block? End,Dictionary<string,Binding> Env)> Breaks { get; }=[];
            /// <summary>
            /// Collected continue edges and their lexical environments for the active loop.
            /// </summary>
            public List<(Block? End,Dictionary<string,Binding> Env)> Continues { get; }=[];
        }
        private LoopContext? loopContext;
        /// <summary>
        /// Bind assignment and compound-update expressions against an existing mutable
        /// binding, retaining its type, nominal identity and constraints.
        /// </summary>
        /// <param name="statement">Assignment or update statement to bind.</param>
        /// <param name="env">Visible lexical bindings with declared types and mutability.</param>
        /// <returns>Bound replacement expression after mutability and type checks.</returns>
        private Bound Assignment(Statement statement,Dictionary<string,Binding> env)
        {
            if(!env.TryGetValue(statement.Name!,out var binding))throw Error(statement.At,$"Unknown variable '{statement.Name}'.");
            if(!binding.Mutable)throw Error(statement.At,$"Variable '{statement.Name}' is immutable; declare it with 'var'.");
            if(statement.Update is "++" or "--" && binding.Type.Kind!="ti")throw Error(statement.At,"Statement increment/decrement requires a mutable ti<N> variable.");
            var value=Bind(statement.Value!,env,binding.Type,expectedNominal:binding.Nominal,expectedConstraint:binding.Constraint);
            if(statement.Update=="+=" && binding.Type.Kind=="buf")
                return value with {Operation="array-push",Name=statement.Name};
            if(statement.Update=="~=" && (!ArrayIdentities || binding.Type.Kind!="buf"))
                throw Error(statement.At,"Snapshot assignment requires the experimental array identity source profile.");
            return statement.Update is ":=" or "::="?ExplicitCopy(value,statement.At,statement.Update=="::="):value;
        }
        /// <summary>
        /// Lower a statement list to control flow and a new lexical environment. Preserve
        /// source evaluation order, scope visibility, SSA joins, loop edges and return
        /// completeness.
        /// </summary>
        /// <param name="statements">Ordered statement list to lower.</param>
        /// <param name="env">Current lexical bindings; mutated or replaced as SSA versions change.</param>
        /// <param name="current">Current predecessor block.</param>
        /// <returns>Live tail block (or null after termination) and the resulting lexical environment.</returns>
        private (Block? End,Dictionary<string,Binding> Env) Lower(List<Statement> statements,Dictionary<string,Binding> env,Block? current)
        {
            foreach(var s in statements)
            {
                if(current is null)throw Error(s.At,"Unreachable statement after return, break, or continue.");
                Block active=current;
                switch(s.At.Text)
                {
                    case "@":
                    {
                        if(s.Algebra is not null)EnsureAlgebra(s.Algebra,s.At);string previous=activeAlgebra,previousRounding=activeRounding;
                        try
                        {
                            if(s.Algebra is not null)activeAlgebra=s.Algebra;
                            if(s.Rounding is not null)activeRounding=s.Rounding;
                            var scoped=Lower(s.Body!,new(env),active);
                            if(scoped.End is not null)foreach(string key in env.Keys.ToArray())env[key]=scoped.Env[key];
                            current=scoped.End;
                        }
                        finally {activeAlgebra=previous;activeRounding=previousRounding;}
                        break;
                    }
                    case "print":
                    {
                        var printed=Bind(s.Value!,env);
                        // PrintOp formats every built-in array at the output boundary,
                        // including quoted char/string elements. Do not materialize a
                        // text.format result for plain array printing. Structs still
                        // use their own stringification path.
                        string value=printed.Type.IsScalar || printed.Type.IsComplex || printed.Type.IsFloat || printed.Type == TirType.Char ||
                            printed.Type.Kind == "buf"
                            ? Value(printed,env,ref active)
                            : Stringify(printed,env,ref active);
                        Effect(active,$"print {value}");current=active;break;
                    }
                    case "#expression":
                    {
                        var syntax=QualifiedMember(s.Value!,env);
                        if(syntax.At.Text==".reserve" && syntax.Left is { } receiver &&
                            env.TryGetValue(receiver.At.Text,out var arrayBinding) && arrayBinding.Type.Kind=="buf")
                        {
                            if(receiver.Left is not null || receiver.Arguments is not null || !arrayBinding.Mutable ||
                                syntax.Arguments is not {Length:1} || !IdentityArrayElement(arrayBinding.Type.ElementType!))
                                throw Error(syntax.At,"Use mutableArray.reserve(integer) with a supported element type.");
                            string minimum=Value(BindIndex(syntax.Arguments[0],env,0),env,ref active);
                            Effect(active,$"mem.reserve {env[receiver.At.Text].Value}, {minimum}");
                            current=active;break;
                        }
                        var expression=Bind(syntax,env,allowVoid:true);
                        if(syntax.Arguments is null && expression.Operation is not ("array-push" or "array-pop" or "array-pop-many"))throw Error(s.At,"Only calls and push/pop may be used as expression statements.");
                        _=Value(expression,env,ref active);current=active;break;
                    }
                    case "#set-index":
                    {
                        var destination=s.Destination!;
                        if(TrySetStructField(s,env,ref active)){current=active;break;}
                        if(s.Update is not (null or "="))throw Error(s.At,"Compound member updates require a mutable stored struct field.");
                        if(destination.At.Text!="#index"||destination.Left is not {Left:null,Right:null,Arguments:null} receiver||!env.TryGetValue(receiver.At.Text,out var array)||array.Type.Kind!="buf")
                            throw Error(s.At,"Indexed assignment requires a named array.");
                        if(!array.Mutable)throw Error(s.At,"Cannot modify an immutable array.");
                        var bound=Bind(destination,env);
                        string buffer=Value(bound.Left!,env,ref active);
                        bool captured=array.Type.ElementType==TirType.String;
                        string index=ValueWithCapturedStringArray(bound.Right!,env,ref active,captured);
                        string value=ValueWithCapturedStringArray(Bind(s.Value!,env,array.Type.ElementType!),env,ref active,captured);
                        Effect(active,$"mem.store {buffer}, {index}, {value}");current=active;break;
                    }
                    case "for":current=LowerFor(s,env,active);break;
                    case "#for-count":
                    {
                        var scope=new Dictionary<string,Binding>(env);
                        if(s.Initializer is not null)active=Lower([s.Initializer],scope,active).End!;
                        current=Lower([s with {At=s.At with {Text="while"},Initializer=null}],scope,active).End;
                        foreach(string name in env.Keys.ToArray())env[name]=scope[name];
                        break;
                    }
                    case "let":case "var":
                        if(env.ContainsKey(s.Name!))throw Error(s.At,$"Variable '{s.Name}' is already declared; shadowing is not supported.");
                        var initialBound=Bind(s.Value!,env,s.Type!,expectedNominal:s.Nominal,expectedConstraint:s.Constraint);
                        if (s.Type is null && !ComplexExpression(initialBound))
                            throw Error(s.At,"A type annotation is required outside complex expressions.");
                        if(s.Capacity is not null)
                        {
                            if(initialBound.Operation!="array-literal" || s.Update is not null)
                                throw Error(s.At,"A sized array declaration requires = followed by an array literal.");
                            var size=BindIndex(s.Capacity,env,0);
                            string cap=Value(size,env,ref active);
                            string sized=ArrayLiteral(initialBound,env,ref active,cap,s.Policy);
                            env.Add(s.Name!,new(initialBound.Type,s.Mutable,sized,
                                FixedSize:s.Policy=="capacity"?null:cap,FixedPolicy:s.Policy));
                            current=active;
                            break;
                        }
                        if(s.Update is ":=" or "::=")initialBound=ExplicitCopy(initialBound,s.At,s.Update=="::=");
                        string initial=Value(initialBound,env,ref active);
                        initial=BindArrayLocal(initialBound,initial,active,env,s.Mutable,s.Update);
                        env.Add(s.Name!,new(initialBound.Type,s.Mutable,initial,s.Nominal,s.Constraint??initialBound.Constraint));current=active;break;
                    case "break":case "continue":
                        if(loopContext is null)throw Error(s.At,$"{s.At.Text} requires an enclosing loop in this function.");
                        (s.At.Text=="break"?loopContext.Breaks:loopContext.Continues).Add((active,new(env)));
                        current=null;break;
                    case "return":
                        if(implicitEntry && returnJoin is null)
                        {
                            // Infer from the ordinary expression binder, not from source text.
                            // Inline calls have their own return join and retain their declared types.
                            // Defer context-free signed integer literals until all other
                            // return sites have supplied their types. A second lowering
                            // pass binds them in that context, independent of source order.
                            if(s.Value is not null&&IsEntryIntegerLiteral(s.Value))
                            {
                                deferredEntryLiteral=true;
                                active.Terminator="ret";current=null;break;
                            }
                            var inferred=s.Value is null?null:Bind(s.Value,env);
                            var type=inferred?.Type??TirType.Void;
                            if(IsStruct(type)||type.Kind=="buf")
                                throw Error(s.At,"main cannot return a struct or array; print its values instead.");
                            if(implicitReturnSeen && (type!=returnType||inferred?.Nominal!=returnNominal||inferred?.Constraint!=returnConstraint))
                                throw Error(s.At,$"Incompatible top-level return types: expected {returnType}, found {type}.");
                            returnType=type;returnNominal=inferred?.Nominal;returnConstraint=inferred?.Constraint;
                            implicitReturnSeen=true;
                            if(inferred is null)active.Terminator="ret";
                            else
                            {
                                string value=Value(inferred,env,ref active);
                                active.Terminator="ret "+value;
                            }
                            current=null;break;
                        }
                        if(returnType==TirType.Void)
                        {
                            if(s.Value is not null)throw Error(s.At,"A void function cannot return a value; use bare return.");
                            active.Terminator=returnJoin is null?"ret":"br "+Target(returnJoin,ReturnValues(null,env));current=null;break;
                        }
                        if(s.Value is null)throw Error(s.At,"A value-returning function requires a return value on the same line as return.");
                        var returnExpression=Bind(s.Value!,env,returnType,expectedNominal:returnNominal,expectedConstraint:returnConstraint);
                        string returned=CopyAtBoundary(returnExpression,Value(returnExpression,env,ref active),active);
                        active.Terminator=returnJoin is null?"ret "+returned:"br "+Target(returnJoin,ReturnValues(returned,env));current=null;break;
                    case "if":
                    {
                        var selector=Selector(s.Value!,env,s.Arms is not null);
                        string value=Value(selector,env,ref active);value=AsTrit(value,selector.Type,active);
                        var paths=new List<(Block? End,Dictionary<string,Binding> Env)>();
                        if(s.Arms is not null)
                        {
                            var targets=new Dictionary<int,Block>();
                            foreach(var arm in s.Arms)
                            {
                                var start=NewBlock();targets.Add(arm.Key,start);
                                paths.Add(Lower(arm.Value,new(env),start));
                            }
                            if(targets.Count<3)
                            {
                                var fallback=NewBlock();paths.Add(Lower(s.Else??[],new(env),fallback));
                                foreach(int sign in new[]{-1,0,1})targets.TryAdd(sign,fallback);
                            }
                            active.Terminator=$"switch3 {value}, {targets[-1].Name}, {targets[0].Name}, {targets[1].Name}";
                        }
                        else
                        {
                            var yes=NewBlock();var no=NewBlock();
                            active.Terminator=$"switch3 {value}, {yes.Name}, {no.Name}, {yes.Name}";
                            paths.Add(Lower(s.Body!,new(env),yes));paths.Add(Lower(s.Else??[],new(env),no));
                        }
                        current=Join(env,paths);break;
                    }
                    case "while":
                    {
                        if(s.Step is not null)
                        {
                            if(s.Step.Destination is not null)_=BindFieldUpdate(s.Step,env);
                            else _=Assignment(s.Step,env);
                        }
                        var header=NewBlock();var body=NewBlock();var exit=NewBlock();
                        var keys=env.Where(kv=>kv.Value.Mutable).Select(kv=>kv.Key).ToArray();
                        active.Terminator="br "+Target(header,keys.Select(k=>env[k].Value));
                        foreach(string k in keys){string v=AddValueParameters(header,env[k].Type);env[k]=env[k] with {Value=v};}
                        var selector=Selector(s.Value!,env);var tailCondition=header;
                        string value=Value(selector,env,ref tailCondition);value=AsTrit(value,selector.Type,tailCondition);
                        tailCondition.Terminator=$"switch3 {value}, {body.Name}, {exit.Name}, {body.Name}";
                        var context=new LoopContext();var previousLoop=loopContext;
                        (Block? End,Dictionary<string,Binding> Env) tail;
                        try {loopContext=context;tail=Lower(s.Body!,new(env),body);}
                        finally {loopContext=previousLoop;}
                        context.Continues.Add(tail);
                        var updateEnv=new Dictionary<string,Binding>(env);
                        var update=Join(updateEnv,context.Continues);
                        if(update is not null)
                        {
                            if(s.Step is not null)update=Lower([s.Step],updateEnv,update).End;
                            update!.Terminator="br "+Target(header,keys.Select(k=>updateEnv[k].Value));
                        }
                        context.Breaks.Add((exit,new(env)));
                        current=Join(env,context.Breaks);break;
                    }
                    default:
                        var assignment=Assignment(s,env);var binding=env[s.Name!];
                        if(binding.FixedSize is { } limit && s.Update!="+=")
                        {
                            if(assignment.Operation!="array-literal" || s.Update!="=")
                                throw Error(s.At,"A fixed array can only be rebound to a literal using =.");
                            string replacement=ArrayLiteral(assignment,env,ref active,limit,binding.FixedPolicy);
                            env[s.Name!]=binding with {Value=replacement};
                            current=active;break;
                        }
                        string assigned=Value(assignment,env,ref active);
                        // Bulk push already updated the receiver, including any mutable aliases.
                        if(s.Update=="+=" && binding.Type.Kind=="buf"){current=active;break;}
                        assigned=BindArrayLocal(assignment,assigned,active,env,binding.Mutable,s.Update);
                        env[s.Name!]=binding with {Value=assigned};current=active;break;
                }
            }
            return (current,env);
        }
        /// <summary>
        /// Load and validate declarations, lower the entry and definition-checking paths,
        /// serialize blocks, parse the generated TIR and validate it before returning a
        /// Compilation.
        /// </summary>
        /// <param name="moduleResolver">Optional lookup from imported module name to source text.</param>
        /// <returns>Raw TIR, validated snapshot, emitted text and optional source-selected target.</returns>
        /// <exception cref="TriadException">Entry selection, declaration validation, type checking or lowering fails.</exception>
        public Compilation Compile(Func<string,string>? moduleResolver=null)
        {
            var modules=LoadModules(moduleResolver);
            foreach(var module in modules)foreach(var structure in module.structs.Values)structTypes.Add(structure.Type,structure);
            ValidateProtocols(modules);
            ValidateStructLayouts();
            foreach(var module in modules)module.ValidateAlgebras();
            foreach(var module in modules)foreach(var constant in module.constants.Values)module.EvaluateConstant(constant);
            foreach(var module in modules.Where(m=>m!=this))
            {
                if(module.topLevelStatements.Count!=0)
                    throw module.Error(module.topLevelStatements[0].At,"Imported modules cannot contain executable top-level statements.");
                if(module.functions.TryGetValue("main",out var importedMain))
                    throw module.Error(importedMain.At,"An imported module cannot declare main; select the entry file explicitly.");
            }
            functions.TryGetValue("main",out var main);
            if(main is not null&&topLevelStatements.Count!=0)
                throw Error(topLevelStatements[0].At,"Executable top-level statements and explicit main are mutually exclusive.");
            if(main is null&&topLevelStatements.Count==0)
                throw Error(tokens[^1],"A nongeneric main function or executable top-level statements are required.");
            if(main is not null)
            {
                if(main.TypeParameters.Length!=0)throw Error(main.At,"A nongeneric main function is required.");
                // Reject source-only identity before enum erasure or struct flattening.
                foreach(var parameter in main.Parameters)
                    if(parameter.Nominal is not null||parameter.Constraint is not null||!parameter.Type.IsValid||parameter.Type.ElementType?.IsComplex==true)
                        throw Error(main.At,$"UnsupportedEntryType: main parameter '{parameter.Name}' must be a numeric, text, or one-dimensional value array type; found {parameter.Nominal?.At.Text??parameter.Type.ToString()}.");
                if(IsStruct(main.ReturnType))throw Error(main.At,"main cannot return a struct; return or print its fields.");
                if(main.ReturnType.Kind=="buf")throw Error(main.At,"main must return a scalar; use print(array) to display an array.");
            }
            // Check even unused definitions; emitted validation graphs are discarded.
            foreach(var function in modules.SelectMany(m=>m.functions.Values.Where(f=>f.TypeParameters.Length==0).Concat(m.algebras.Values.SelectMany(a=>a.Operators.Values))
                .Concat(m.structs.Values.SelectMany(s=>s.Methods.Values.Concat(s.Initializer is { } initializer?new[]{initializer}:Array.Empty<Function>())
                    .Concat(s.Fields.Where(f=>f.DefaultInitializer is not null).Select(f=>f.DefaultInitializer!))))))
            {
                blocks.Clear();serial=0;var check=NewBlock();Inline(function,function.Parameters.Select(p=>DefaultValue(p.Type,check)).ToArray(),ref check);
            }
            blocks.Clear();serial=0;implicitEntry=main is null;implicitReturnSeen=false;deferredEntryLiteral=false;
            returnType=main?.ReturnType??TirType.Void;returnNominal=main?.ReturnNominal;returnConstraint=main?.ReturnConstraint;
            returnJoin=null;activeAlgebra=main?.Algebra??entryAlgebra;activeRounding=main?.Rounding??entryRounding;
            int workBeforeEntry=work;
            var entry=NewBlock();
            var entryEnv=new Dictionary<string,Binding>(StringComparer.Ordinal);
            if(main is not null)
                foreach(var parameter in main.Parameters)
                {
                    // The public invocation binder has already constructed independent
                    // buffers. Do not emit placeholder constants or copy those buffers
                    // again. Source parameters are immutable, as in ordinary functions.
                    string value=AddValueParameters(entry,parameter.Type);
                    entryEnv.Add(parameter.Name,new(parameter.Type,false,value));
                }
            var result=Lower(main?.Body??topLevelStatements,entryEnv,entry);
            if(implicitEntry&&deferredEntryLiteral)
            {
                if(!implicitReturnSeen)returnType=TirType.Ti(12);
                // Discard the inference graph. Emit ordinary typed returns in
                // their original control-flow positions, preserving SSA order.
                implicitEntry=false;blocks.Clear();serial=0;work=workBeforeEntry;
                result=Lower(topLevelStatements,new(StringComparer.Ordinal),NewBlock());
            }
            if(result.End is not null)
            {
                if(returnType!=TirType.Void)throw Error(main?.At??topLevelStatements[0].At,"Not every path returns a value.");
                result.End.Terminator="ret";
            }
            // Preserve the exact legacy output for zero-argument programs, including
            // implicit-entry inference that may have rebuilt the block list.
            var signature=blocks[0].Parameters;
            var output=new StringBuilder($"func @main({string.Join(", ",signature)}) -> {returnType} {{\n");
            foreach(var b in blocks)
            {
                output.AppendLine(b==blocks[0]&&signature.Count!=0
                    ?$"{b.Name}:"
                    :$"{b.Name}({string.Join(", ",b.Parameters)}):");
                foreach(string instruction in b.Instructions)output.AppendLine("    "+instruction);
                output.AppendLine("    "+(b.Terminator??throw new InvalidOperationException("Unterminated compiler block.")));
            }
            output.AppendLine("}");string text=output.ToString();var program=TirParser.Parse(text,source+" (generated TIR)");
            var compilation=new Compilation(program,TirValidator.Validate(program),text) { Target=target };
            if(target is not null)TriadTargets.Validate(compilation);
            return compilation;
        }
    }
}
