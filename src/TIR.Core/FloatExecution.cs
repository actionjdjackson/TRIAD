using Triad.Float;

namespace Triad.Tir;

public sealed class InvalidFloatConversionException() : Exception("Cannot convert NaN or infinity to an integer.");

internal static class FloatExecution
{
    internal static TirValue Constant(FloatConstOp a)=>TirValue.FromFloat(a.ResultType,FloatRounder.Round(a.Value,a.ResultType.FloatFormat,a.Rounding));
    internal static TirValue Special(FloatSpecialOp a)=>TirValue.FromFloat(a.ResultType,a.Kind switch
    {
        FloatKind.NaN=>TernaryFloat.NaN(a.ResultType.FloatFormat),
        FloatKind.PositiveInfinity=>TernaryFloat.PositiveInfinity(a.ResultType.FloatFormat),
        FloatKind.NegativeInfinity=>TernaryFloat.NegativeInfinity(a.ResultType.FloatFormat),
        _=>throw new InvalidOperationException("Invalid validated float special.")
    });
    internal static TirValue Binary(FloatBinaryOp a,TernaryFloat left,TernaryFloat right)=>TirValue.FromFloat(a.ResultType,a.Operation switch
    {
        FloatBinaryKind.Add=>FloatArithmetic.Add(left,right,a.Rounding),
        FloatBinaryKind.Subtract=>FloatArithmetic.Subtract(left,right,a.Rounding),
        FloatBinaryKind.Multiply=>FloatArithmetic.Multiply(left,right,a.Rounding),
        FloatBinaryKind.Divide=>FloatArithmetic.Divide(left,right,a.Rounding),
        _=>throw new InvalidOperationException("Invalid validated float operation.")
    });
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
