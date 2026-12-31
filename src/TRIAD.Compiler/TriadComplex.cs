using System.Numerics;
using Triad.Tir;

namespace Triad.Language;

/// <summary>
/// Complex expression type inference and typed binding helpers shared by the frontend.
/// </summary>
public static partial class TriadCompiler
{
    /// <summary>
    /// Compiler-session helpers for constructing complex values from their component
    /// expressions.
    /// </summary>
    private sealed partial class Compiler
    {
        /// <summary>
        /// Recognize numeric tokens with the imaginary suffix i before ordinary scalar
        /// binding.
        /// </summary>
        private static bool ImaginaryLiteral(Expr e) =>
            char.IsAsciiDigit(e.At.Text[0]) && e.At.Text.EndsWith('i');

        /// <summary>
        /// Construct an exact floating-point zero bound node in the requested component
        /// format.
        /// </summary>
        private static Bound Zero(Token at, TirType type) =>
            new(at, type, "fconst", Denominator:BigInteger.One);

        /// <summary>
        /// Combine two typed real component expressions into a first-class cx.make operation
        /// without emitting either operand yet.
        /// </summary>
        private static Bound Pair(Token at, TirType type, Bound real, Bound imaginary) =>
            new(at, type, "cx.make", Left:real, Right:imaginary);

        /// <summary>
        /// Choose the natural numeric context of two operands; complex precision aliases can
        /// supply context but do not authorize implicit conversion of an already typed pair.
        /// </summary>
        private static TirType? NumericContext(TirType? left, TirType? right)
        {
            if (left?.IsComplex != true && right?.IsComplex != true) return left ?? right;
            // An unconstrained imaginary suffix defaults to complex. A precision
            // operand supplies context, but an already typed pair cannot widen.
            return left == TirType.ComplexP || right == TirType.ComplexP ||
                left == TirType.Tf(21,6) || right == TirType.Tf(21,6)
                ? TirType.ComplexP : TirType.Complex;
        }

        /// <summary>
        /// Determine the result type of a supported complex projection or method; conjugation
        /// retains the complex type while real, imaginary and squared magnitude return the
        /// component format.
        /// </summary>
        private TirType? ComplexMember(Expr e, Dictionary<string,Binding> env, int depth)
        {
            if (e.Left is null || e.At.Text is not (".real" or ".imag" or ".conjugate" or ".absSquared"))
                return null;
            var receiver = Natural(e.Left, env, depth+1);
            if (receiver?.IsComplex != true) return null;
            return e.At.Text == ".conjugate" ? receiver : receiver.Component;
        }

        /// <summary>
        /// Detect a complex-valued result or complex operand even when the result itself is a
        /// Boolean comparison or real projection.
        /// </summary>
        private static bool ComplexExpression(Bound expression) =>
            expression.Type.IsComplex || expression.Left?.Type.IsComplex == true ||
            expression.Right?.Type.IsComplex == true;
    }
}
