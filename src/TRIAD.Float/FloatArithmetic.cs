namespace Triad.Float;

/// <summary>
/// Reference arithmetic: operate on exact rationals and round once to the
/// operands' common format. There is one zero, no NaN payload, and no FP flags.
/// </summary>
public static class FloatArithmetic
{
    /// <summary>
    /// Add matching-format values, handling nonfinite inputs before exact rational addition
    /// and one final rounding.
    /// </summary>
    /// <param name="a">Left operand.</param>
    /// <param name="b">Right operand of the same format.</param>
    /// <param name="mode">Nearest-rounding midpoint tie policy.</param>
    /// <returns>Rounded sum, including the specified infinity and NaN behavior.</returns>
    public static TernaryFloat Add(TernaryFloat a,TernaryFloat b,TieMode mode)
    {
        Validate(a,b,mode);
        return AddCore(a,b,mode);
    }

    /// <summary>
    /// Subtract by negating the right operand exactly and applying the same addition and
    /// special-value rules.
    /// </summary>
    /// <param name="a">Minuend.</param>
    /// <param name="b">Subtrahend of the same format.</param>
    /// <param name="mode">Nearest-rounding midpoint tie policy.</param>
    /// <returns>Rounded difference.</returns>
    public static TernaryFloat Subtract(TernaryFloat a,TernaryFloat b,TieMode mode)
    {
        Validate(a,b,mode);
        return AddCore(a,Negate(b),mode);
    }

    /// <summary>
    /// Multiply exact finite operands before rounding; propagate NaN and treat infinity times
    /// zero as indeterminate.
    /// </summary>
    /// <param name="a">First factor.</param>
    /// <param name="b">Second factor of the same format.</param>
    /// <param name="mode">Nearest-rounding midpoint tie policy.</param>
    /// <returns>Rounded product, with zero times infinity producing NaN.</returns>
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

    /// <summary>
    /// Divide exact finite operands before rounding; return the prescribed NaN, signed
    /// infinity or canonical zero for exceptional operands.
    /// </summary>
    /// <param name="a">Dividend.</param>
    /// <param name="b">Divisor of the same format.</param>
    /// <param name="mode">Nearest-rounding midpoint tie policy.</param>
    /// <returns>Rounded quotient or the applicable special value.</returns>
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

    /// <summary>
    /// Implement addition after validation, including cancellation of opposing infinities to
    /// NaN.
    /// </summary>
    /// <param name="a">Validated left operand.</param>
    /// <param name="b">Validated right operand.</param>
    /// <param name="mode">Nearest-rounding midpoint tie policy.</param>
    /// <returns>Sum with special-value cases handled before exact finite addition and rounding.</returns>
    private static TernaryFloat AddCore(TernaryFloat a,TernaryFloat b,TieMode mode)
    {
        if(IsNaN(a)||IsNaN(b))return TernaryFloat.NaN(a.Format);
        if(IsInfinity(a)&&IsInfinity(b)&&Sign(a)!=Sign(b))return TernaryFloat.NaN(a.Format);
        if(IsInfinity(a))return a;
        if(IsInfinity(b))return b;
        return FloatRounder.Round(a.ToExactRational()+b.ToExactRational(),a.Format,mode);
    }
    /// <summary>
    /// Reject null values, unequal formats and unknown tie modes before any exceptional-value
    /// shortcut.
    /// </summary>
    /// <param name="a">First operand to validate.</param>
    /// <param name="b">Second operand to validate against the first format.</param>
    /// <param name="mode">Supported midpoint tie policy.</param>
    private static void Validate(TernaryFloat a,TernaryFloat b,TieMode mode)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if(a.Format!=b.Format)throw new ArgumentException("Floating-point operands must have the same format; implicit conversions are not supported.",nameof(b));
        if(!Enum.IsDefined(mode))throw new ArgumentOutOfRangeException(nameof(mode),"Unsupported rounding mode.");
    }
    /// <summary>
    /// Identify the canonical NaN classification.
    /// </summary>
    /// <param name="a">Floating-point operand.</param>
    /// <returns>True if the operand is NaN.</returns>
    private static bool IsNaN(TernaryFloat a)=>a.Kind==FloatKind.NaN;
    /// <summary>
    /// Identify either signed infinity classification.
    /// </summary>
    /// <param name="a">Floating-point operand.</param>
    /// <returns>True for either signed infinity.</returns>
    private static bool IsInfinity(TernaryFloat a)=>a.Kind is FloatKind.PositiveInfinity or FloatKind.NegativeInfinity;
    /// <summary>
    /// Obtain the sign of a finite significand or an infinity; callers exclude NaN where sign
    /// is semantically relevant.
    /// </summary>
    /// <param name="a">Floating-point operand.</param>
    /// <returns>Sign of the finite value or infinity; zero for NaN.</returns>
    private static int Sign(TernaryFloat a)=>a.Kind switch
    {
        FloatKind.PositiveInfinity=>1,
        FloatKind.NegativeInfinity=>-1,
        _=>a.Significand.Sign
    };
    /// <summary>
    /// Select the signed infinity encoding from the supplied sign.
    /// </summary>
    /// <param name="format">Destination floating-point format.</param>
    /// <param name="sign">Negative for negative infinity, otherwise positive.</param>
    /// <returns>Signed infinity of the requested format.</returns>
    private static TernaryFloat Infinity(FloatFormat format,int sign)=>sign<0
        ? TernaryFloat.NegativeInfinity(format):TernaryFloat.PositiveInfinity(format);
    /// <summary>
    /// Reverse the sign of a finite or infinite value without rounding; preserve NaN and
    /// canonical zero.
    /// </summary>
    /// <param name="a">Floating-point operand.</param>
    /// <returns>Negated value, preserving canonical zero and NaN.</returns>
    private static TernaryFloat Negate(TernaryFloat a)=>a.Kind switch
    {
        FloatKind.PositiveInfinity=>TernaryFloat.NegativeInfinity(a.Format),
        FloatKind.NegativeInfinity=>TernaryFloat.PositiveInfinity(a.Format),
        FloatKind.NaN=>TernaryFloat.NaN(a.Format),
        _=>TernaryFloat.Finite(a.Format,-a.Significand,a.Exponent)
    };
}
