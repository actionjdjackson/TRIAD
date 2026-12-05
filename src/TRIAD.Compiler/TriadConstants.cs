using System.Numerics;
using Triad.Float;
using Triad.Tir;

namespace Triad.Language;

public static partial class TriadCompiler
{
    private sealed record TypedConstant(
        Token At, TirType Type, Expr Initializer, bool Public,
        string Rounding, Compiler Owner);

    private sealed partial class Compiler
    {
        private readonly HashSet<TypedConstant> evaluatingConstants = [];
        private readonly Dictionary<TypedConstant, Bound> constantValues = [];

        private TypedConstant? LookupConstant(Token at, Dictionary<string,Binding> env)
        {
            // Local names take precedence over unqualified module constants.
            if (!at.Text.Contains('.') && env.ContainsKey(at.Text)) return null;
            // Numeric decimal literals (e.g. 3.14159) are not module members.
            if (at.Text.Length == 0 || !(char.IsAsciiLetter(at.Text[0]) || at.Text[0] == '_')) return null;
            var parts = at.Text.Split('.');
            if (parts.Length > 2) return null;
            Compiler owner = Context;
            if (parts.Length == 2)
            {
                if (!owner.imports.TryGetValue(parts[0], out var imported))
                    throw Error(at, $"Module '{parts[0]}' must be explicitly imported in this file.");
                owner = imported;
            }
            if (!owner.constants.TryGetValue(parts[^1], out var constant)) return null;
            if (parts.Length == 2 && !constant.Public)
                throw Error(at, $"Constant '{at.Text}' is private; export it with public const.");
            return constant;
        }

        private bool TryGetConstant(Token at, Dictionary<string,Binding> env, out TirType? type)
        {
            var constant = LookupConstant(at, env);
            type = constant?.Type;
            return constant is not null;
        }

        private Bound BindConstant(Token at)
        {
            var constant = LookupConstant(at, new Dictionary<string,Binding>())
                ?? throw Error(at, $"Unknown constant '{at.Text}'.");
            var evaluated = EvaluateConstant(constant);
            return evaluated with {At = at};
        }

        private Bound EvaluateConstant(TypedConstant constant)
        {
            // Cache values at the defining module; importing modules do not
            // alter the initializer's rounding mode or lexical environment.
            var owner = constant.Owner;
            if (owner.constantValues.TryGetValue(constant, out var cached)) return cached;
            if (!owner.evaluatingConstants.Add(constant))
                throw Error(constant.At, $"Circular constant definition involving '{constant.At.Text}'.");
            try
            {
                var expression = constant.Initializer;
                int sign = 1;
                while (expression.At.Text is "+" or "-" && expression.Left is null && expression.Right is not null)
                {
                    if (expression.At.Text == "-") sign = -sign;
                    expression = expression.Right;
                }
                Bound result;
                if (expression.Left is null && expression.Right is null && expression.Arguments is null && expression.Choices is null
                    && (BigInteger.TryParse(expression.At.Text, out _) || char.IsAsciiDigit(expression.At.Text[0])))
                {
                    Rational exact = char.IsAsciiDigit(expression.At.Text[0])
                        && (expression.At.Text.Contains('.') || expression.At.Text.Contains('e') || expression.At.Text.Contains('E'))
                        ? owner.DecimalLiteral(expression.At)
                        : Rational.FromInteger(BigInteger.Parse(expression.At.Text));
                    if (sign < 0) exact = new Rational(-exact.Numerator, exact.Denominator);
                    if (constant.Type.IsFloat)
                    {
                        TieMode mode = constant.Rounding == "towardzero" ? TieMode.TowardZero : TieMode.EvenRank;
                        var rounded = FloatRounder.Round(exact, constant.Type.FloatFormat, mode);
                        if (rounded.Kind != FloatKind.Finite)
                            throw Error(constant.At, "Nonfinite numeric constant initialization is not supported yet.");
                        var canonical = rounded.ToExactRational().Normalize();
                        result = new Bound(constant.At, constant.Type, "typed-fconst", Number: canonical.Numerator,
                            Denominator: canonical.Denominator);
                    }
                    else
                    {
                        if (!constant.Type.IsNumeric || exact.Denominator != BigInteger.One)
                            throw Error(constant.At, "Constant initializer requires a compatible numeric literal.");
                        var n = exact.Numerator;
                        if (n < constant.Type.MinValue || n > constant.Type.MaxValue)
                            throw Error(constant.At, $"Constant does not fit {constant.Type}.");
                        result = new Bound(constant.At, constant.Type, "const", Number:n);
                    }
                }
                else
                {
                    // Permit an already-defined constant as an initializer,
                    // without silently changing its type or rounding.
                    if (sign != 1 || expression.Left is not null || expression.Right is not null || expression.Arguments is not null)
                        throw Error(constant.At, "Compile-time constants currently support signed numeric literals or other constants.");
                    var referenced = owner.LookupConstant(expression.At, new Dictionary<string,Binding>());
                    if (referenced is null)
                        throw Error(constant.At, "Constant initializer must be a compile-time constant.");
                    if (referenced.Type != constant.Type)
                        throw Error(constant.At, $"Constant initializer has type {referenced.Type}; expected {constant.Type}.");
                    result = owner.EvaluateConstant(referenced) with {At = constant.At};
                }
                owner.constantValues.Add(constant, result);
                return result;
            }
            finally { owner.evaluatingConstants.Remove(constant); }
        }
    }
}
