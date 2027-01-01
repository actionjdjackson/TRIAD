using System.Text;
using Triad.Tir;

namespace Triad.Language;

/// <summary>
/// Source character/string literal lexing, interpolation parsing and TIR text emission.
/// </summary>
public static partial class TriadCompiler
{
    // Source interpolation is lexical syntax. TIR text.const never interpolates.
    /// <summary>
    /// Advance over a source escape, validating braced Unicode escapes and rejecting line
    /// continuations.
    /// </summary>
    /// <param name="text">Original source text.</param>
    /// <param name="start">Zero-based UTF-16 index of the escape's backslash.</param>
    /// <returns>Exclusive index immediately following the escape.</returns>
    /// <exception cref="FormatException">The escape is incomplete, crosses a line or has invalid Unicode syntax.</exception>
    private static int EscapeEnd(string text,int start)
    {
        int end=start+2;
        if(end>text.Length||text[start+1] is '\r' or '\n')throw new FormatException("Incomplete escape or unsupported line continuation.");
        if(text[start+1]=='u'&&end<text.Length&&text[end]=='{')
        {
            int close=text.IndexOf('}',end+1);
            if(close<0)throw new FormatException("Unterminated Unicode escape.");
            // The shared decoder validates hex digits and the scalar range.
            _=TextLiterals.Decode("\""+text[start..(close+1)]+"\"");return close+1;
        }
        return end;
    }
    /// <summary>
    /// Locate the matching end of an interpolation expression, respecting nested braces,
    /// quoted literals and the source nesting limit.
    /// </summary>
    /// <param name="text">Original source text.</param>
    /// <param name="start">Zero-based UTF-16 index immediately after the opening interpolation brace.</param>
    /// <param name="nesting">Current interpolation nesting depth.</param>
    /// <returns>Index of the matching closing brace (not consumed).</returns>
    /// <exception cref="FormatException">The region is unterminated or violates newline, comment or depth rules.</exception>
    private static int InterpolationEnd(string text,int start,int nesting)
    {
        if(nesting>128)throw new FormatException("Interpolation nesting exceeds 128.");
        int braces=0;
        for(int i=start;i<text.Length;i++)
        {
            if(text[i] is '\r' or '\n')throw new FormatException("Interpolation must remain on one source line.");
            if(text[i]=='/'&&i+1<text.Length&&text[i+1]=='/')throw new FormatException("Line comments are not supported inside interpolation.");
            if(text[i]=='/'&&i+1<text.Length&&text[i+1]=='*')
            {
                int end=text.IndexOf("*/",i+2,StringComparison.Ordinal);
                if(end<0)throw new FormatException("Unterminated block comment.");
                for(int j=i;j<end+2;j++)if(text[j] is '\r' or '\n')throw new FormatException("Interpolation must remain on one source line.");
                i=end+1;continue;
            }
            if(text[i] is '\'' or '"'){i=SourceLiteralEnd(text,i,nesting+1)-1;continue;}
            if(text[i]=='{')braces++;
            if(text[i]=='}'){if(braces==0)return i;braces--;}
        }
        throw new FormatException("Unterminated interpolation; expected '}'.");
    }
    /// <summary>
    /// Find the end of a quoted source literal while skipping escaped characters and nested
    /// interpolation regions.
    /// </summary>
    /// <param name="text">Original source text.</param>
    /// <param name="start">Zero-based UTF-16 index of the opening quote.</param>
    /// <param name="nesting">Current nested literal/interpolation depth.</param>
    /// <returns>Exclusive index following the closing quote.</returns>
    /// <exception cref="FormatException">The source literal is malformed or unterminated.</exception>
    private static int SourceLiteralEnd(string text,int start,int nesting=0)
    {
        if(nesting>128)throw new FormatException("Interpolation nesting exceeds 128.");
        if(text[start]=='\'')return TextLiterals.End(text,start);
        for(int i=start+1;i<text.Length;i++)
        {
            if(text[i] is '\r' or '\n')throw new FormatException("Text literals cannot contain raw line breaks; use \\n or \\r.");
            if(text[i]=='"')return i+1;
            if(text[i]=='\\'){i=EscapeEnd(text,i)-1;continue;}
            if(text[i]=='{')
            {
                if(i+1<text.Length&&text[i+1]=='{'){i++;continue;}
                i=InterpolationEnd(text,i+1,nesting+1);continue;
            }
            if(text[i]=='}')
            {
                if(i+1<text.Length&&text[i+1]=='}'){i++;continue;}
                throw new FormatException("Use '}}' for a literal closing brace in a string.");
            }
        }
        throw new FormatException("Unterminated text literal.");
    }
    /// <summary>
    /// Compiler-session text expression parsing and emission.
    /// </summary>
    private sealed partial class Compiler
    {
        /// <summary>
        /// Parse a quoted literal into a source expression and translate literal-format
        /// errors into source diagnostics.
        /// </summary>
        /// <param name="literal">Quoted source token with coordinates.</param>
        /// <returns>Parsed text or interpolation expression.</returns>
        /// <exception cref="TriadException">The literal contains invalid source text syntax.</exception>
        private Expr StringExpression(Token literal)
        {
            try {return ParseStringExpression(literal);}
            catch(FormatException error){throw Error(literal,error.Message);}
        }
        /// <summary>
        /// Split a string literal into decoded text chunks and nested source expressions,
        /// preserving interpolation order and source coordinates.
        /// </summary>
        /// <param name="literal">Quoted string token with source coordinates.</param>
        /// <returns>Literal-chunk or interpolation expression with source-ordered pieces.</returns>
        private Expr ParseStringExpression(Token literal)
        {
            var parts=new List<Expr>();var raw=new StringBuilder();
            // Flush the accumulated literal chunk into the interpolation expression list
            // without emitting an empty piece.
            void Flush()
            {
                if(raw.Length==0)return;
                string value;
                try {value=TextLiterals.Decode("\""+raw+"\"");}
                catch(FormatException error){throw Error(literal,error.Message);}
                parts.Add(new(literal with {Text="#text-chunk"},Text:value));raw.Clear();
            }
            for(int i=1;i<literal.Text.Length-1;i++)
            {
                char c=literal.Text[i];
                if(c=='\\')
                {
                    int end=EscapeEnd(literal.Text,i);raw.Append(literal.Text,i,end-i);i=end-1;continue;
                }
                if(c=='{')
                {
                    if(literal.Text[i+1]=='{'){raw.Append('{');i++;continue;}
                    Flush();int end=InterpolationEnd(literal.Text,i+1,depth);
                    var parser=new Compiler(literal.Text[(i+1)..end],source,literal.Line,literal.Column+i+1){depth=depth+1};
                    foreach(var item in structs)parser.structs.Add(item.Key,item.Value);
                    foreach(var item in imports)parser.imports.Add(item.Key,item.Value);
                    var expression=parser.Expression();parser.Expect("<eof>");parts.Add(expression);i=end;continue;
                }
                if(c=='}'){raw.Append('}');i++;continue;} // lexer requires doubled braces
                raw.Append(c);
            }
            Flush();
            if(parts.Count==0)return new(literal with {Text="#text-chunk"},Text:"");
            return new(literal with {Text="#interpolation"},Arguments:parts.ToArray());
        }
        /// <summary>
        /// Lower bound text operations to TIR; format interpolation pieces, evaluate operands
        /// in source order and use the shared text literal encoder.
        /// </summary>
        /// <param name="e">Typed text operation or interpolation.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="current">Current block, updated by nested evaluation.</param>
        /// <returns>SSA identifier for the text or indexed character/count result.</returns>
        private string TextValue(Bound e,Dictionary<string,Binding> env,ref Block current)
        {
            if(e.Operation=="text-interpolation")
            {
                string? result=null;
                foreach(var part in e.Choices!)
                {
                    string value=Stringify(part,env,ref current);
                    result=result is null?value:Emit(current,TirType.String,$"text.concat {result}, {value}");
                }
                return result!;
            }
            string operand=Value(e.Left!,env,ref current);
            if(e.Operation=="text-count")return Emit(current,e.Type,$"text.count {operand}");
            if(e.Operation=="text-copy")return Emit(current,e.Type,$"text.copy {operand}");
            if(e.Operation=="text-slice")
            {
                string start=Value(e.Choices![0],env,ref current),count=Value(e.Choices![1],env,ref current);
                return Emit(current,e.Type,$"text.slice {operand}, {start}, {count}");
            }
            string other=Value(e.Right!,env,ref current);
            return Emit(current,e.Type,$"{(e.Operation=="text-at"?"text.at":"text.concat")} {operand}, {other}");
        }
    }
}
