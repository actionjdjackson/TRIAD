using System.Buffers;
using System.Globalization;
using System.Text;

namespace Triad.Tir;

/// <summary>Shared Unicode-scalar validation and literal spelling for TRIAD and TIR.</summary>
public static class TextLiterals
{
    /// <summary>
    /// Scan a quoted textual literal to its closing delimiter, skipping escaped sequences and
    /// rejecting unterminated or invalid literal structure.
    /// </summary>
    /// <param name="source">Original source text containing the quoted literal.</param>
    /// <param name="start">Zero-based UTF-16 index of the opening quote.</param>
    /// <returns>Exclusive index following the matching closing quote.</returns>
    /// <exception cref="FormatException">The literal is structurally invalid or unterminated.</exception>
    public static int End(string source,int start)
    {
        char quote=source[start];
        if(quote is not ('\'' or '"'))throw new FormatException("Expected a quoted text literal.");
        for(int i=start+1;i<source.Length;i++)
        {
            if(source[i] is '\r' or '\n')throw new FormatException("Text literals cannot contain raw line breaks; use \\n or \\r.");
            if(source[i]==quote)return i+1;
            if(source[i]=='\\')
            {
                if(++i>=source.Length)break;
                if(source[i] is '\r' or '\n')throw new FormatException("Line continuations are not supported in text literals.");
            }
        }
        throw new FormatException("Unterminated text literal.");
    }
    /// <summary>
    /// Check that text is a valid Unicode scalar sequence, optionally requiring exactly one
    /// scalar for char.
    /// </summary>
    /// <param name="value">Text to validate, possibly null.</param>
    /// <param name="character">Whether exactly one Unicode scalar is required.</param>
    /// <returns>True for a valid scalar sequence satisfying the optional count rule.</returns>
    public static bool IsValid(string? value,bool character=false)
    {
        if(value is null)return false;
        int count=0;
        for(int i=0;i<value.Length;)
        {
            if(Rune.DecodeFromUtf16(value.AsSpan(i),out _,out int consumed)!=OperationStatus.Done)return false;
            i+=consumed;count++;
        }
        return !character||count==1;
    }
    /// <summary>
    /// Decode an escaped literal to its Unicode scalar contents, enforcing escape and
    /// surrogate validity.
    /// </summary>
    /// <param name="literal">Complete quoted literal with supported escape spelling.</param>
    /// <returns>Decoded Unicode scalar sequence, with a single scalar required for single quotes.</returns>
    /// <exception cref="FormatException">The literal or an escape is invalid, or the decoded scalar sequence is inadmissible.</exception>
    public static string Decode(string literal)
    {
        if(literal.Length<2||End(literal,0)!=literal.Length)throw new FormatException("Malformed text literal.");
        var result=new StringBuilder();
        for(int i=1;i<literal.Length-1;i++)
        {
            char c=literal[i];
            if(c!='\\'){result.Append(c);continue;}
            c=literal[++i];
            switch(c)
            {
                case '0':result.Append('\0');break;
                case 'n':result.Append('\n');break;
                case 'r':result.Append('\r');break;
                case 't':result.Append('\t');break;
                case '\\':case '\'':case '"':result.Append(c);break;
                case 'u':
                {
                    int first=i+1,last;
                    if(first<literal.Length-1&&literal[first]=='{')
                    {
                        first++;last=literal.IndexOf('}',first);
                        if(last<0||last-first is <1 or >6)throw new FormatException("Use \\u{H...} with 1..6 hexadecimal digits.");
                        i=last;
                    }
                    else {last=first+4;i=last-1;if(last>literal.Length-1)throw new FormatException("\\u requires four hexadecimal digits.");}
                    if(!int.TryParse(literal.AsSpan(first,last-first),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out int scalar)||!Rune.IsValid(scalar))
                        throw new FormatException("Unicode escapes must denote a scalar value (0..10FFFF, excluding D800..DFFF).");
                    result.Append(new Rune(scalar).ToString());break;
                }
                default:throw new FormatException($"Unknown text escape '\\{c}'.");
            }
        }
        string value=result.ToString();
        if(!IsValid(value,literal[0]=='\''))throw new FormatException(literal[0]=='\''?"A char literal must contain exactly one Unicode scalar value.":"Text contains an unpaired UTF-16 surrogate.");
        return value;
    }
    /// <summary>
    /// Encode text as a canonical quoted TIR literal with escapes for special characters,
    /// using single quotes for char.
    /// </summary>
    /// <param name="value">Valid Unicode scalar sequence to encode.</param>
    /// <param name="character">Whether the result is a single-quoted char literal rather than a string.</param>
    /// <returns>Canonical quoted and escaped TIR literal.</returns>
    /// <exception cref="ArgumentException">The text or required character count is invalid.</exception>
    public static string Quote(string value,bool character=false)
    {
        if(!IsValid(value,character))throw new ArgumentException("Invalid Unicode text.",nameof(value));
        char quote=character?'\'':'"';var result=new StringBuilder().Append(quote);
        foreach(var rune in value.EnumerateRunes())
        {
            int c=rune.Value;
            if(c==quote||c=='\\')result.Append('\\').Append((char)c);
            else if(c=='\n')result.Append("\\n");
            else if(c=='\r')result.Append("\\r");
            else if(c=='\t')result.Append("\\t");
            else if(c==0)result.Append("\\0");
            else if(c<32||c==127)result.Append("\\u{").Append(c.ToString("X",CultureInfo.InvariantCulture)).Append('}');
            else result.Append(rune.ToString());
        }
        return result.Append(quote).ToString();
    }
}
