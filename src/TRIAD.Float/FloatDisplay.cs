using System.Globalization;
using System.Numerics;

namespace Triad.Float;

/// <summary>Culture-independent decimal presentation without binary floating-point conversion.</summary>
public static class FloatDisplay
{
    /// <summary>
    /// Format a finite exact rational with a precision-derived decimal digit count and
    /// decimal ties-to-even, choosing fixed or scientific notation. Nonfinite values have
    /// explicit spellings.
    /// </summary>
    /// <param name="value">Floating-point value to format.</param>
    /// <returns>Invariant decimal representation or the special-value spelling.</returns>
    public static string Decimal(TernaryFloat value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if(value.Kind!=FloatKind.Finite)return value.Kind switch
        {FloatKind.NaN=>"nan",FloatKind.PositiveInfinity=>"+inf",_=>"-inf"};
        if(value.IsZero)return "0";
        var rational=value.ToExactRational();
        BigInteger n=BigInteger.Abs(rational.Numerator),d=rational.Denominator;
        // One guard digit beyond the decimal digit count of 3^P.
        int digits=BigInteger.Pow(3,value.Format.P).ToString(CultureInfo.InvariantCulture).Length+1;
        int exponent=n.ToString(CultureInfo.InvariantCulture).Length-d.ToString(CultureInfo.InvariantCulture).Length;
        if(exponent>=0 ? n<d*BigInteger.Pow(10,exponent) : n*BigInteger.Pow(10,-exponent)<d)exponent--;
        int scale=digits-1-exponent;
        if(scale>=0)n*=BigInteger.Pow(10,scale);else d*=BigInteger.Pow(10,-scale);
        BigInteger rounded=BigInteger.DivRem(n,d,out var remainder);
        int halfway=(remainder*2).CompareTo(d);
        if(halfway>0 || halfway==0&&!rounded.IsEven)rounded++;
        string text=rounded.ToString(CultureInfo.InvariantCulture);
        if(text.Length>digits){rounded/=10;exponent++;text=rounded.ToString(CultureInfo.InvariantCulture);}
        string result;
        if(exponent < -4 || exponent>=digits)
        {
            string tail=text[1..].TrimEnd('0');
            result=text[..1]+(tail.Length==0?"":"."+tail)+"e"+(exponent>=0?"+":"")+exponent.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            int point=exponent+1;
            result=point<=0?"0."+new string('0',-point)+text
                :point>=text.Length?text+new string('0',point-text.Length):text.Insert(point,".");
            if(result.Contains('.'))result=result.TrimEnd('0').TrimEnd('.');
        }
        return (value.Significand.Sign<0?"-":"")+result;
    }
}
