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
            if (parts.Length > 3) return null;
            Compiler owner = Context;
            if (parts.Length >= 2 && (parts.Length == 3 || !owner.enums.ContainsKey(parts[0])))
            {
                if (!owner.imports.TryGetValue(parts[0], out var imported))
                    throw Error(at, $"Module '{parts[0]}' must be explicitly imported in this file.");
                owner = imported;
            }
            string symbol = parts.Length == 3 ? parts[1] + "." + parts[2]
                : parts.Length == 2 && owner.enums.ContainsKey(parts[0])
                    ? parts[0] + "." + parts[1] : parts[^1];
            if (!owner.constants.TryGetValue(symbol, out var constant)) return null;
            if (parts.Length >= 2 && !(parts.Length == 2 && owner == Context && owner.enums.ContainsKey(parts[0])) && !constant.Public)
                throw Error(at, $"Constant '{at.Text}' is private; export it with public const.");
            return constant;
        }

        private bool TryGetConstant(Token at, Dictionary<string,Binding> env, out TirType? type)
        {
            var constant = LookupConstant(at, env);
            type = constant?.Type;
            return constant is not null;
        }

        private EnumDefinition? LookupEnumMember(Token at)
        {
            string[] parts=at.Text.Split('.');
            if(parts.Length is not (2 or 3))return null;
            var owner=Context;
            int index=0;
            if(parts.Length==3)
            {
                if(!owner.imports.TryGetValue(parts[0],out var imported))return null;
                owner=imported;index=1;
            }
            return owner.enums.TryGetValue(parts[index],out var declaration) &&
                   declaration.Members.ContainsKey(parts[index+1]) ? declaration : null;
        }

        private Bound BindConstant(Token at)
        {
            var constant = LookupConstant(at, new Dictionary<string,Binding>())
                ?? throw Error(at, $"Unknown constant '{at.Text}'.");
            var evaluated = EvaluateConstant(constant);
            var member = LookupEnumMember(at);
            return evaluated with {At = at, Nominal = member};
        }

        private Bound EvaluateConstant(TypedConstant constant)
        {
            // All expressions are evaluated in the declaring module and use
            // the declaration's format and rounding mode, not the caller's.
            var owner = constant.Owner;
            if (owner.constantValues.TryGetValue(constant, out var cached)) return cached;
            if (!owner.evaluatingConstants.Add(constant))
                throw Error(constant.At, $"Circular constant definition involving '{constant.At.Text}'.");
            try
            {
                TieMode mode = constant.Rounding == "towardzero" ? TieMode.TowardZero : TieMode.EvenRank;
                TirType type = constant.Type;

                Bound Wrap(Rational exact, Token at)
                {
                    exact = exact.Normalize();
                    if (type.IsFloat)
                    {
                        var rounded = FloatRounder.Round(exact, type.FloatFormat, mode);
                        if (rounded.Kind != FloatKind.Finite)
                            throw owner.Error(at, "Nonfinite compile-time constants are not supported yet.");
                        var value = rounded.ToExactRational().Normalize();
                        return new Bound(at, type, "typed-fconst", Number:value.Numerator, Denominator:value.Denominator);
                    }
                    if (!type.IsNumeric || exact.Denominator != BigInteger.One)
                        throw owner.Error(at, "Constant expression requires an integer result compatible with its declared type.");
                    if (exact.Numerator < type.MinValue || exact.Numerator > type.MaxValue)
                        throw owner.Error(at, $"Constant does not fit {type}.");
                    return new Bound(at, type, "const", Number:exact.Numerator);
                }

                static Rational Exact(Bound bound) => bound.Operation == "const"
                    ? Rational.FromInteger(bound.Number)
                    : new Rational(bound.Number, bound.Denominator).Normalize();

                Bound Evaluate(Expr expression, int depth = 0)
                {
                    if (depth > 128) throw owner.Error(expression.At, "Constant expression exceeds maximum nesting depth.");
                    expression = owner.QualifiedMember(expression, new Dictionary<string,Binding>());
                    if (expression.Arguments is not null || expression.Choices is not null || expression.ExplicitType is not null)
                        throw owner.Error(expression.At, "Constant initializers cannot call functions or select branches.");
                    if (expression.Left is null && expression.Right is null)
                    {
                        string text = expression.At.Text;
                        if (BigInteger.TryParse(text, out var n)) return Wrap(Rational.FromInteger(n), expression.At);
                        if (text.Length > 0 && char.IsAsciiDigit(text[0]))
                            return Wrap(owner.DecimalLiteral(expression.At), expression.At);
                        var referenced = owner.LookupConstant(expression.At, new Dictionary<string,Binding>());
                        if (referenced is null)
                            throw owner.Error(expression.At, $"Unknown constant '{text}' in compile-time initializer.");
                        if (referenced.Type != type)
                            throw owner.Error(expression.At, $"Constant '{text}' has type {referenced.Type}; expected {type}.");
                        var value = owner.EvaluateConstant(referenced);
                        return value with {At=expression.At};
                    }
                    if (expression.Left is null && expression.Right is not null)
                    {
                        if (expression.At.Text is not ("+" or "-"))
                            throw owner.Error(expression.At, "Unsupported unary constant operator.");
                        var value = Exact(Evaluate(expression.Right, depth+1));
                        return Wrap(expression.At.Text == "-" ? new Rational(-value.Numerator, value.Denominator) : value, expression.At);
                    }
                    if (expression.Left is not null && expression.Right is not null)
                    {
                        if (expression.At.Text is not ("+" or "-" or "*" or "/"))
                            throw owner.Error(expression.At, "Unsupported compile-time arithmetic operator.");
                        // Evaluate and round each operand and each intermediate node
                        // exactly as a typed runtime expression would do.
                        Rational left = Exact(Evaluate(expression.Left, depth+1));
                        Rational right = Exact(Evaluate(expression.Right, depth+1));
                        if (expression.At.Text == "/" && right.Numerator.IsZero)
                            throw owner.Error(expression.At, "Division by zero in constant initializer.");
                        Rational value = expression.At.Text switch
                        {
                            "+" => left + right,
                            "-" => left - right,
                            "*" => left * right,
                            "/" => left / right,
                            _ => throw new InvalidOperationException()
                        };
                        return Wrap(value, expression.At);
                    }
                    throw owner.Error(expression.At, "Invalid compile-time constant expression.");
                }

                var result = Evaluate(constant.Initializer) with {At=constant.At};
                owner.constantValues.Add(constant, result);
                return result;
            }
            finally { owner.evaluatingConstants.Remove(constant); }
        }
    }
}
