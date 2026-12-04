namespace Triad.Float;

/// <summary>
/// Reference arithmetic: operate on exact rationals and round once to the
/// operands' common format. There is one zero, no NaN payload, and no FP flags.
/// </summary>
public static class FloatArithmetic
{
    public static TernaryFloat Add(TernaryFloat a,TernaryFloat b,TieMode mode)
    {
        Validate(a,b,mode);
        return AddCore(a,b,mode);
    }

    public static TernaryFloat Subtract(TernaryFloat a,TernaryFloat b,TieMode mode)
    {
        Validate(a,b,mode);
        return AddCore(a,Negate(b),mode);
    }

    public static TernaryFloat Multiply(TernaryFloat a,TernaryFloat b,TieMode mode)
    {
        Validate(a,b,mode);
        if(IsNaN(a)||IsNaN(b))return TernaryFloat.NaN(a.Format);
        if(IsInfinity(a)||IsInfinity(b))
        {
            if(a.IsZero||b.IsZero)return TernaryFloat.NaN(a.Format);
            return Infinity(a.Format,Sign(a)*Sign(b));
        }
        return FloatRounder.Round(a.ToExactRational()*b.ToExactRational(),a.Format,mode);
    }

    public static TernaryFloat Divide(TernaryFloat a,TernaryFloat b,TieMode mode)
    {
        Validate(a,b,mode);
        if(IsNaN(a)||IsNaN(b))return TernaryFloat.NaN(a.Format);
        if((a.IsZero&&b.IsZero)||(IsInfinity(a)&&IsInfinity(b)))return TernaryFloat.NaN(a.Format);
        // Canonical zero has no negative sign; division by it preserves the
        // numerator's sign, including an infinite numerator.
        if(b.IsZero)return Infinity(a.Format,Sign(a));
        if(IsInfinity(a))return Infinity(a.Format,Sign(a)*Sign(b));
        if(IsInfinity(b))return TernaryFloat.Finite(a.Format,0,a.Format.Emin);
        return FloatRounder.Round(a.ToExactRational()/b.ToExactRational(),a.Format,mode);
    }

    private static TernaryFloat AddCore(TernaryFloat a,TernaryFloat b,TieMode mode)
    {
        if(IsNaN(a)||IsNaN(b))return TernaryFloat.NaN(a.Format);
        if(IsInfinity(a)&&IsInfinity(b)&&Sign(a)!=Sign(b))return TernaryFloat.NaN(a.Format);
        if(IsInfinity(a))return a;
        if(IsInfinity(b))return b;
        return FloatRounder.Round(a.ToExactRational()+b.ToExactRational(),a.Format,mode);
    }
    private static void Validate(TernaryFloat a,TernaryFloat b,TieMode mode)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if(a.Format!=b.Format)throw new ArgumentException("Floating-point operands must have the same format; implicit conversions are not supported.",nameof(b));
        if(!Enum.IsDefined(mode))throw new ArgumentOutOfRangeException(nameof(mode),"Unsupported rounding mode.");
    }
    private static bool IsNaN(TernaryFloat a)=>a.Kind==FloatKind.NaN;
    private static bool IsInfinity(TernaryFloat a)=>a.Kind is FloatKind.PositiveInfinity or FloatKind.NegativeInfinity;
    private static int Sign(TernaryFloat a)=>a.Kind switch
    {
        FloatKind.PositiveInfinity=>1,
        FloatKind.NegativeInfinity=>-1,
        _=>a.Significand.Sign
    };
    private static TernaryFloat Infinity(FloatFormat format,int sign)=>sign<0
        ? TernaryFloat.NegativeInfinity(format):TernaryFloat.PositiveInfinity(format);
    private static TernaryFloat Negate(TernaryFloat a)=>a.Kind switch
    {
        FloatKind.PositiveInfinity=>TernaryFloat.NegativeInfinity(a.Format),
        FloatKind.NegativeInfinity=>TernaryFloat.PositiveInfinity(a.Format),
        FloatKind.NaN=>TernaryFloat.NaN(a.Format),
        _=>TernaryFloat.Finite(a.Format,-a.Significand,a.Exponent)
    };
}
