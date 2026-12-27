using System.Numerics;
using Triad.Tir;

namespace Triad.Language;

public static partial class TriadCompiler
{
    private sealed partial class Compiler
    {
        private static bool ImaginaryLiteral(Expr e) =>
            char.IsAsciiDigit(e.At.Text[0]) && e.At.Text.EndsWith('i');

        private static Bound Zero(Token at, TirType type) =>
            new(at, type, "fconst", Denominator:BigInteger.One);

        private static Bound Pair(Token at, TirType type, Bound real, Bound imaginary) =>
            new(at, type, "cx.make", Left:real, Right:imaginary);

        private static TirType? NumericContext(TirType? left, TirType? right)
        {
            if (left?.IsComplex != true && right?.IsComplex != true) return left ?? right;
            // An unconstrained imaginary suffix defaults to complex. A precision
            // operand supplies context, but an already typed pair cannot widen.
            return left == TirType.ComplexP || right == TirType.ComplexP ||
                left == TirType.Tf(21,6) || right == TirType.Tf(21,6)
                ? TirType.ComplexP : TirType.Complex;
        }

        private TirType? ComplexMember(Expr e, Dictionary<string,Binding> env, int depth)
        {
            if (e.Left is null || e.At.Text is not (".real" or ".imag" or ".conjugate" or ".absSquared"))
                return null;
            var receiver = Natural(e.Left, env, depth+1);
            if (receiver?.IsComplex != true) return null;
            return e.At.Text == ".conjugate" ? receiver : receiver.Component;
        }

        private static bool ComplexExpression(Bound expression) =>
            expression.Type.IsComplex || expression.Left?.Type.IsComplex == true ||
            expression.Right?.Type.IsComplex == true;
    }
}
