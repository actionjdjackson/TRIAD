using Triad.Float;

namespace Triad.Tir;

/// <summary>
/// Reference execution adapter for first-class complex TIR instructions, delegating
/// arithmetic to the shared exact ternary complex library.
/// </summary>
internal static class ComplexExecution
{
    /// <summary>
    /// Execute one validated complex operation: construction, component projection,
    /// comparison, conjugation, squared magnitude or arithmetic. The library applies the
    /// instruction's rounding policy; the interpreter charges one TIR step.
    /// </summary>
    /// <param name="op">Validated operation carrying result type, selector and rounding mode.</param>
    /// <param name="a">Left complex carrier, or real component for construction.</param>
    /// <param name="b">Right complex carrier or imaginary construction component; unused by unary operations.</param>
    /// <returns>Typed complex, real float or Boolean result according to operation.</returns>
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
