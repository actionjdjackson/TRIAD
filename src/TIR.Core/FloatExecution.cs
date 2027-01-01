using Triad.Float;

namespace Triad.Tir;

/// <summary>
/// Runtime trap for a checked float-to-integer conversion of NaN or infinity; finite
/// out-of-range results trap separately as overflow.
/// </summary>
public sealed class InvalidFloatConversionException() : Exception("Cannot convert NaN or infinity to an integer.");

/// <summary>
/// Reference TIR floating-point instruction dispatch, sharing exact-rational rounding and
/// special-value handling with TRIAD.Float.
/// </summary>
internal static class FloatExecution
{
    /// <summary>
    /// Round an exact rational constant once to the instruction's format and tie policy.
    /// </summary>
    /// <param name="a">Validated float constant instruction with rational payload, result format and rounding.</param>
    /// <returns>Float carrier containing the rounded exact rational.</returns>
    internal static TirValue Constant(FloatConstOp a)=>TirValue.FromFloat(a.ResultType,FloatRounder.Round(a.Value,a.ResultType.FloatFormat,a.Rounding));
    /// <summary>
    /// Construct the requested canonical NaN or signed infinity in the destination float
    /// format.
    /// </summary>
    /// <param name="a">Validated special-value instruction with destination format and special kind.</param>
    /// <returns>Typed canonical infinity or NaN.</returns>
    internal static TirValue Special(FloatSpecialOp a)=>TirValue.FromFloat(a.ResultType,a.Kind switch
    {
        FloatKind.NaN=>TernaryFloat.NaN(a.ResultType.FloatFormat),
        FloatKind.PositiveInfinity=>TernaryFloat.PositiveInfinity(a.ResultType.FloatFormat),
        FloatKind.NegativeInfinity=>TernaryFloat.NegativeInfinity(a.ResultType.FloatFormat),
        _=>throw new InvalidOperationException("Invalid validated float special.")
    });
    /// <summary>
    /// Dispatch a binary operation to the shared exact floating-point arithmetic
    /// implementation using the explicit tie policy.
    /// </summary>
    /// <param name="a">Validated float arithmetic instruction carrying the result format and tie policy.</param>
    /// <param name="left">Left ternary float operand.</param>
    /// <param name="right">Right ternary float operand.</param>
    /// <returns>Typed rounded arithmetic result.</returns>
    internal static TirValue Binary(FloatBinaryOp a,TernaryFloat left,TernaryFloat right)=>TirValue.FromFloat(a.ResultType,a.Operation switch
    {
        FloatBinaryKind.Add=>FloatArithmetic.Add(left,right,a.Rounding),
        FloatBinaryKind.Subtract=>FloatArithmetic.Subtract(left,right,a.Rounding),
        FloatBinaryKind.Multiply=>FloatArithmetic.Multiply(left,right,a.Rounding),
        FloatBinaryKind.Divide=>FloatArithmetic.Divide(left,right,a.Rounding),
        _=>throw new InvalidOperationException("Invalid validated float operation.")
    });
    /// <summary>
    /// Compare represented values exactly, including ordered/unordered handling of NaN and
    /// ordering of infinities; return a first-class Boolean.
    /// </summary>
    /// <param name="predicate">Requested floating-point comparison predicate.</param>
    /// <param name="a">Left ternary float operand.</param>
    /// <param name="b">Right ternary float operand.</param>
    /// <returns>Boolean carrier reflecting the specified ordered/unordered comparison.</returns>
    internal static TirValue Compare(FloatPredicate predicate,TernaryFloat a,TernaryFloat b)
    {
        bool unordered=a.Kind==FloatKind.NaN||b.Kind==FloatKind.NaN;
        int cmp=0;
        if(!unordered)
        {
            if(a.Kind==b.Kind && a.Kind!=FloatKind.Finite)cmp=0;
            else if(a.Kind==FloatKind.NegativeInfinity||b.Kind==FloatKind.PositiveInfinity)cmp=-1;
            else if(a.Kind==FloatKind.PositiveInfinity||b.Kind==FloatKind.NegativeInfinity)cmp=1;
            else cmp=a.ToExactRational().CompareTo(b.ToExactRational());
        }
        bool result=predicate switch
        {
            FloatPredicate.Unordered=>unordered,FloatPredicate.Ordered=>!unordered,
            FloatPredicate.NotEqual=>unordered||cmp!=0,
            FloatPredicate.Equal=>!unordered&&cmp==0,
            FloatPredicate.Less=>!unordered&&cmp<0,FloatPredicate.LessEqual=>!unordered&&cmp<=0,
            FloatPredicate.Greater=>!unordered&&cmp>0,FloatPredicate.GreaterEqual=>!unordered&&cmp>=0,
            _=>throw new InvalidOperationException("Invalid validated float predicate.")
        };
        return TirValue.Create(TirType.Bool,result?1:0);
    }
    /// <summary>
    /// Classify a float as NaN, infinity, finite, zero, normal or subnormal and return a
    /// first-class Boolean.
    /// </summary>
    /// <param name="kind">Requested floating-point classification.</param>
    /// <param name="a">Ternary float value to classify.</param>
    /// <returns>Boolean carrier indicating whether the predicate holds.</returns>
    internal static TirValue Classify(FloatClass kind,TernaryFloat a)
    {
        bool result=kind switch
        {
            FloatClass.NaN=>a.Kind==FloatKind.NaN,
            FloatClass.Infinity=>a.Kind is FloatKind.PositiveInfinity or FloatKind.NegativeInfinity,
            FloatClass.Finite=>a.Kind==FloatKind.Finite,FloatClass.Zero=>a.IsZero,
            FloatClass.Normal=>a.IsNormal,FloatClass.Subnormal=>a.IsSubnormal,
            _=>throw new InvalidOperationException("Invalid validated classification.")
        };
        return TirValue.Create(TirType.Bool,result?1:0);
    }
    /// <summary>
    /// Convert an integer to a rounded float, round between float formats, or truncate a
    /// finite float toward zero before checking the integer destination range.
    /// </summary>
    /// <param name="a">Validated conversion direction, destination type and rounding mode.</param>
    /// <param name="value">Typed source integer or float.</param>
    /// <returns>Converted and range-checked typed value.</returns>
    /// <exception cref="InvalidFloatConversionException">A nonfinite float is converted to integer.</exception>
    /// <exception cref="OverflowException">A finite truncated value exceeds the integer destination range.</exception>
    internal static TirValue Convert(FloatConvertOp a,TirValue value)
    {
        if(a.Conversion==FloatConversion.FromInteger)
            return TirValue.FromFloat(a.ResultType,FloatRounder.Round(Rational.FromInteger(value.Number),a.ResultType.FloatFormat,a.Rounding));
        var f=value.Float!;
        if(a.Conversion==FloatConversion.ToInteger)
        {
            if(f.Kind!=FloatKind.Finite)throw new InvalidFloatConversionException();
            var q=f.ToExactRational();return TirValue.Create(a.ResultType,q.Numerator/q.Denominator);
        }
        if(f.Kind!=FloatKind.Finite)return Special(new(a.Dest!,a.ResultType,f.Kind));
        return TirValue.FromFloat(a.ResultType,FloatRounder.Round(f.ToExactRational(),a.ResultType.FloatFormat,a.Rounding));
    }
}
