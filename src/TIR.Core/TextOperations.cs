using System.Numerics;
using System.Text;

namespace Triad.Tir;

// Operations consume already validated Unicode-scalar sequences. Ordering is
// ordinal by scalar value, never culture-sensitive or based on UTF-16 halves.
internal static class TextOperations
{
    /// <summary>
    /// Create a logically independent immutable string copy, with canonical empty text.
    /// </summary>
    internal static TirValue Copy(TirValue value)
    {
        string text=value.Text!;
        return TirValue.FromText(TirType.String,text.Length==0?string.Empty:new string(text.AsSpan()));
    }
    /// <summary>
    /// Concatenate both Unicode scalar sequences into a string value.
    /// </summary>
    internal static TirValue Concat(TirValue left,TirValue right)=>TirValue.FromText(TirType.String,string.Concat(left.Text!,right.Text!));
    /// <summary>
    /// Slice a string by mathematical Unicode scalar start/count, rejecting negative or
    /// out-of-range requests.
    /// </summary>
    internal static TirValue Slice(TirValue value,BigInteger start,BigInteger count)
    {
        if(start.Sign<0||count.Sign<0)throw new MemoryTrapException("IndexOutOfBounds","Invalid string slice.");
        var result=new StringBuilder(); BigInteger index=0;
        foreach(var rune in value.Text!.EnumerateRunes())
        {
            if(index>=start&&index<start+count)result.Append(rune.ToString());
            index++;
        }
        if(start+count>index)throw new MemoryTrapException("IndexOutOfBounds","String slice exceeds scalar count.");
        return TirValue.FromText(TirType.String,result.ToString());
    }
    /// <summary>
    /// Count Unicode scalars by rune enumeration and construct the checked destination
    /// integer.
    /// </summary>
    internal static TirValue Count(TirValue value,TirType type)
    {
        int count=0;foreach(var rune in value.Text!.EnumerateRunes())count++;
        return TirValue.Create(type,count);
    }
    /// <summary>
    /// Read one character by scalar index, never splitting a surrogate pair.
    /// </summary>
    internal static TirValue At(TirValue value,BigInteger index)
    {
        if(index.Sign>=0)
        {
            foreach(var rune in value.Text!.EnumerateRunes())
            {
                if(index.IsZero)return TirValue.FromText(TirType.Char,rune.ToString());
                index--;
            }
        }
        throw new MemoryTrapException("IndexOutOfBounds","String index is outside its Unicode scalar sequence.");
    }
    /// <summary>
    /// Compare Unicode scalar sequences lexicographically and return an ordering trit;
    /// shorter matching prefixes sort first.
    /// </summary>
    internal static TirValue Compare(TirValue left,TirValue right)
    {
        var a=left.Text!.EnumerateRunes();var b=right.Text!.EnumerateRunes();
        while(true)
        {
            bool av=a.MoveNext(),bv=b.MoveNext();
            if(!av||!bv)return TirValue.Create(TirType.Trit,av?1:bv?-1:0);
            int difference=a.Current.Value.CompareTo(b.Current.Value);
            if(difference!=0)return TirValue.Create(TirType.Trit,Math.Sign(difference));
        }
    }
    /// <summary>
    /// Format a scalar using display semantics or a buffer using the reference printer,
    /// removing its trailing output newline.
    /// </summary>
    internal static TirValue Format(RuntimeValue value,bool exact=false)
    {
        if(value.Buffer is null)return TirValue.FromText(TirType.String,value.Scalar.DisplayValue(exact));
        using var writer=new StringWriter();MemoryState.Print(value,writer,exact);
        string text=writer.ToString();return TirValue.FromText(TirType.String,text[..^writer.NewLine.Length]);
    }
}
