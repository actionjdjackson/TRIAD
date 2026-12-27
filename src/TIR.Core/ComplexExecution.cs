using Triad.Float;

namespace Triad.Tir;

internal static class ComplexExecution
{
    internal static TirValue Run(ComplexOp op, TirValue a, TirValue b)
    {
        var type = op.ResultType;
        if (op.Operation == ComplexKind.Make)
            return TirValue.FromComplex(type, new TernaryComplex(a.Float!, b.Float!));

        var x = a.Complex!;
        var y = b.Complex!;
        var mode = op.Rounding;
        switch (op.Operation)
        {
            case ComplexKind.Real: return TirValue.FromFloat(type, x.Real);
            case ComplexKind.Imag: return TirValue.FromFloat(type, x.Imaginary);
            case ComplexKind.Abs2: return TirValue.FromFloat(type, x.AbsSquared(mode));
            case ComplexKind.Eq:
            case ComplexKind.Ne:
                bool equal = TernaryComplex.NumericEquals(x, y);
                return TirValue.Create(type, equal == (op.Operation == ComplexKind.Eq) ? 1 : 0);
            case ComplexKind.Neg:
                var zero = TernaryFloat.Finite(x.Format, 0, x.Format.Emin);
                return TirValue.FromComplex(type, TernaryComplex.Subtract(new(zero, zero), x, mode));
        }
        return TirValue.FromComplex(type, op.Operation switch
        {
            ComplexKind.Add => TernaryComplex.Add(x, y, mode),
            ComplexKind.Sub => TernaryComplex.Subtract(x, y, mode),
            ComplexKind.Mul => TernaryComplex.Multiply(x, y, mode),
            ComplexKind.Div => TernaryComplex.Divide(x, y, mode),
            ComplexKind.Conj => x.Conjugate(),
            _ => throw new InvalidOperationException("Invalid complex instruction.")
        });
    }
}
