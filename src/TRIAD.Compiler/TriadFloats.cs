using System.Globalization;
using System.Numerics;
using Triad.Float;

namespace Triad.Language;

/// <summary>
/// Frontend helpers for exact decimal literal parsing and floating-point predicates.
/// </summary>
public static partial class TriadCompiler
{
    /// <summary>
    /// Map recognized floating-point classification functions to their corresponding TIR
    /// operation names.
    /// </summary>
    /// <param name="name">Source classification function name.</param>
    /// <returns>Corresponding TIR classification suffix, or null for an unrecognized name.</returns>
    private static string? FloatClassName(string name)=>name switch
    {
        "IsNaN"=>"nan", "IsInfinity"=>"inf", "IsFinite"=>"finite",
        "IsZero"=>"zero", "IsSubnormal"=>"subnormal", "IsNormal"=>"normal", _=>null
    };
    /// <summary>
    /// Compilation-session numeric-literal helpers.
    /// </summary>
    private sealed partial class Compiler
    {
        // Bound the decimal power before allocating a BigInteger. No binary floating
        // point participates in literal parsing or rounding.
        /// <summary>
        /// Convert a decimal literal to an exact rational with bounded decimal scaling, without
        /// host binary floating-point parsing.
        /// </summary>
        /// <param name="token">Numeric token with mantissa and optional exponent.</param>
        /// <returns>Exact numerator and denominator for later ternary rounding.</returns>
        /// <exception cref="TriadException">The spelling has an imaginary suffix or an unsupported exponent or scale.</exception>
        private Rational DecimalLiteral(Token token)
        {
            string text=token.Text;
            if (text.EndsWith('i')) throw Error(token, "An imaginary literal requires complex context.");
            int exponentIndex=text.IndexOfAny(['e','E']);
            int exponent=0;
            if(exponentIndex>=0)
            {
                if(!int.TryParse(text[(exponentIndex+1)..],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out exponent)
                    ||exponent is <-10000 or >10000)
                    throw Error(token,"Decimal exponent must be -10000..10000.");
                text=text[..exponentIndex];
            }
            int dot=text.IndexOf('.');
            int fractional=dot<0?0:text.Length-dot-1;
            if(dot>=0)text=text.Remove(dot,1);
            int scale=exponent-fractional;
            if(scale is <-10000 or >10000)throw Error(token,"Decimal literal scale must be -10000..10000.");
            BigInteger significand=BigInteger.Parse(text,CultureInfo.InvariantCulture);
            return scale>=0?new Rational(significand*BigInteger.Pow(10,scale),BigInteger.One)
                :new Rational(significand,BigInteger.Pow(10,-scale));
        }
    }
}
