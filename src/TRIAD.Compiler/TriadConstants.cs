using System.Numerics;
using Triad.Float;
using Triad.Tir;

namespace Triad.Language;

/// <summary>
/// Compile-time constant lookup and exact arithmetic evaluation for the source frontend.
/// </summary>
public static partial class TriadCompiler
{
    /// <summary>
    /// A typed constant declaration with unevaluated initializer syntax, owning module,
    /// export status, rounding policy and optional enum identity.
    /// </summary>
    /// <param name="At">Source declaration token.</param>
    /// <param name="Type">Declared representation type.</param>
    /// <param name="Initializer">Parsed initializer expression.</param>
    /// <param name="Public">Whether the constant is exported.</param>
    /// <param name="Rounding">Declared rounding mode for constant evaluation.</param>
    /// <param name="Owner">Defining module and memoization owner.</param>
    /// <param name="Nominal">Nominal enum identity when declared.</param>
    private sealed record TypedConstant(
        Token At, TirType Type, Expr Initializer, bool Public,
        string Rounding, Compiler Owner,EnumDefinition? Nominal=null);

    /// <summary>
    /// Compiler-session constant resolution, dependency checking and compile-time evaluation.
    /// </summary>
    private sealed partial class Compiler
    {
        private readonly HashSet<TypedConstant> evaluatingConstants = [];
        private readonly Dictionary<TypedConstant, Bound> constantValues = [];

        /// <summary>
        /// Resolve a constant in lexical/module context without mistaking a local value for a
        /// declaration; enforce explicit imports and exports.
        /// </summary>
        /// <param name="at">Name or qualified token to resolve.</param>
        /// <param name="env">Local bindings with precedence over unqualified constants.</param>
        /// <returns>Visible constant declaration, synthesized named trit constant, or null if no constant matches.</returns>
        private TypedConstant? LookupConstant(Token at, Dictionary<string,Binding> env)
        {
            // Local names take precedence over unqualified module constants.
            if (!at.Text.Contains('.') && env.ContainsKey(at.Text)) return null;
            if(at.Text is "Trit.True" or "Trit.Unknown" or "Trit.False")
            {
                BigInteger value=at.Text switch
                {
                    "Trit.True"=>BigInteger.One,
                    "Trit.Unknown"=>BigInteger.Zero,
                    _=>-BigInteger.One
                };
                return new(at,TirType.Trit,new Expr(at with {Text=value.ToString(System.Globalization.CultureInfo.InvariantCulture)}),
                    true,"evenrank",Context);
            }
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

        /// <summary>
        /// Determine whether a token names a visible constant and expose the declared type
        /// for expression inference without emitting code.
        /// </summary>
        /// <param name="at">Candidate constant name token.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="type">Receives the declared type on success, otherwise null.</param>
        /// <returns>True when a constant declaration resolves.</returns>
        private bool TryGetConstant(Token at, Dictionary<string,Binding> env, out TirType? type)
        {
            var constant = LookupConstant(at, env);
            type = constant?.Type;
            return constant is not null;
        }

        /// <summary>
        /// Resolve the nominal declaration behind a qualified enum member for compile-time
        /// type checking.
        /// </summary>
        /// <param name="at">Possible local or imported enum-member token.</param>
        /// <returns>Corresponding enum declaration if a member exists; otherwise null.</returns>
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

        /// <summary>
        /// Bind a visible constant to its evaluated typed value and preserve enum identity
        /// for later compatibility checks.
        /// </summary>
        /// <param name="at">Visible constant or enum member token.</param>
        /// <returns>Evaluated bound constant anchored to the use site with nominal identity retained.</returns>
        private Bound BindConstant(Token at)
        {
            var constant = LookupConstant(at, new Dictionary<string,Binding>())
                ?? throw Error(at, $"Unknown constant '{at.Text}'.");
            var evaluated = EvaluateConstant(constant);
            var member = LookupEnumMember(at);
            return evaluated with {At = at, Nominal = constant.Nominal??member};
        }

        /// <summary>
        /// Memoize a constant evaluation in its defining module and detect circular
        /// dependencies using the active evaluation set.
        /// </summary>
        /// <param name="constant">Typed declaration to evaluate in its owning module.</param>
        /// <returns>Memoized or freshly folded bound constant.</returns>
        /// <exception cref="TriadException">The dependency is circular or the initializer is not an admitted constant expression.</exception>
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
                var result=owner.EvaluateConstantExpression(constant.Initializer,constant.Type,constant.Nominal,constant.Rounding) with {At=constant.At};
                owner.constantValues.Add(constant, result);
                return result;
            }
            finally { owner.evaluatingConstants.Remove(constant); }
        }

        /// <summary>
        /// Evaluate a supported constant expression recursively with the declared type,
        /// nominal identity and rounding policy; fold checked operations without executing
        /// guest code.
        /// </summary>
        /// <param name="expression">Parsed initializer or nested constant expression.</param>
        /// <param name="type">Required result type.</param>
        /// <param name="nominal">Required nominal enum identity, if any.</param>
        /// <param name="rounding">Rounding mode used for floating computations.</param>
        /// <param name="depth">Current recursion depth.</param>
        /// <returns>Folded bound constant with its exact or canonical typed payload.</returns>
        private Bound EvaluateConstantExpression(Expr expression,TirType type,EnumDefinition? nominal,string rounding,int depth=0)
        {
            if(depth>128)throw Error(expression.At,"Constant expression exceeds maximum nesting depth.");
            expression=QualifiedMember(expression,new Dictionary<string,Binding>());
            if(expression.At.Text=="#interpolation")
            {
                if(type!=TirType.String||expression.Arguments is null||expression.Arguments.Any(part=>part.At.Text!="#text-chunk"))
                    throw Error(expression.At,"Compile-time text constants may contain literal text only.");
                return new(expression.At,type,"text-const",Text:string.Concat(expression.Arguments.Select(part=>part.Text)));
            }
            if((expression.Arguments is not null&&!IsStruct(type))||expression.Choices is not null||expression.ExplicitType is not null)
                throw Error(expression.At,"Constant initializers cannot call functions or select branches.");

            var referenced=expression.Left is null&&expression.Right is null
                ?LookupConstant(expression.At,new Dictionary<string,Binding>())
                :null;
            var enumMember=expression.Left is null&&expression.Right is null?LookupEnumMember(expression.At):null;
            if(referenced is not null)
            {
                if(referenced.Type!=type)throw Error(expression.At,$"Constant '{expression.At.Text}' has type {referenced.Type}; expected {type}.");
                var actualNominal=referenced.Nominal??enumMember;
                if(!ReferenceEquals(actualNominal,nominal))
                    throw Error(expression.At,$"Nominal enum mismatch: expected {nominal?.At.Text??type.ToString()}, found {actualNominal?.At.Text??referenced.Type.ToString()}.");
                return EvaluateConstant(referenced) with {At=expression.At,Nominal=nominal};
            }
            if(enumMember is not null)
            {
                if(!ReferenceEquals(enumMember,nominal))
                    throw Error(expression.At,$"Enum member '{expression.At.Text}' does not match expected type {nominal?.At.Text??type.ToString()}.");
                throw Error(expression.At,$"Unknown enum constant '{expression.At.Text}'.");
            }
            if(nominal is not null)
                throw Error(expression.At,$"Enum constant of type '{nominal.At.Text}' must name one of its members or another constant.");
            if(IsStruct(type))return EvaluateStructConstant(expression,type,rounding,depth+1);
            if(type.Kind=="buf")throw Error(expression.At,"Array constants are not supported yet.");

            if(type==TirType.Bool)
            {
                if(expression.Left is null&&expression.Right is null&&expression.At.Text is ("true" or "false"))
                    return new(expression.At,type,"const",Number:expression.At.Text=="true"?BigInteger.One:BigInteger.Zero);
                if(expression.Left is null&&expression.Right is not null&&expression.At.Text=="!")
                {
                    var operand=EvaluateConstantExpression(expression.Right,type,null,rounding,depth+1);
                    return operand with {At=expression.At,Number=operand.Number.IsZero?BigInteger.One:BigInteger.Zero};
                }
                throw Error(expression.At,"Boolean constants must be true, false, or a compile-time boolean constant.");
            }
            if(type.IsText)
            {
                if(expression.At.Text=="#text-chunk"&&type==TirType.String)
                    return new(expression.At,type,"text-const",Text:expression.Text);
                if(IsTextLiteral(expression.At))
                {
                    var actualType=expression.At.Text[0]=='\''?TirType.Char:TirType.String;
                    if(actualType!=type)throw Error(expression.At,$"Expected {type}, found {actualType}.");
                    try{return new(expression.At,type,"text-const",Text:TextLiterals.Decode(expression.At.Text));}
                    catch(FormatException error){throw Error(expression.At,error.Message);}
                }
                throw Error(expression.At,$"Text constant of type {type} must be a literal or another constant.");
            }
            if(!type.IsNumeric&&!type.IsFloat)
                throw Error(expression.At,$"Constants of type {type} are not supported.");

            TieMode mode=rounding=="towardzero"?TieMode.TowardZero:TieMode.EvenRank;
            // Normalize the exact rational, round it to the declared finite float format or
            // check integer representability, and produce the corresponding bound constant;
            // reject nonfinite constant results.
            Bound Wrap(Rational exact,Token at)
            {
                exact=exact.Normalize();
                if(type.IsFloat)
                {
                    var rounded=FloatRounder.Round(exact,type.FloatFormat,mode);
                    if(rounded.Kind!=FloatKind.Finite)throw Error(at,"Nonfinite compile-time constants are not supported yet.");
                    var value=rounded.ToExactRational().Normalize();
                    return new(at,type,"typed-fconst",Number:value.Numerator,Denominator:value.Denominator);
                }
                if(exact.Denominator!=BigInteger.One)throw Error(at,"Constant expression requires an integer result compatible with its declared type.");
                if(exact.Numerator<type.MinValue||exact.Numerator>type.MaxValue)throw Error(at,$"Constant does not fit {type}.");
                return new(at,type,"const",Number:exact.Numerator);
            }
            // Recover an exact rational from a bound integer or finite float constant for
            // subsequent compile-time arithmetic.
            static Rational Exact(Bound bound)=>bound.Operation=="const"
                ?Rational.FromInteger(bound.Number):new Rational(bound.Number,bound.Denominator).Normalize();
            if(expression.Left is null&&expression.Right is null)
            {
                if(BigInteger.TryParse(expression.At.Text,out var integer))return Wrap(Rational.FromInteger(integer),expression.At);
                if(expression.At.Text.Length>0&&char.IsAsciiDigit(expression.At.Text[0]))return Wrap(DecimalLiteral(expression.At),expression.At);
                throw Error(expression.At,$"Unknown constant '{expression.At.Text}' in compile-time initializer.");
            }
            if(expression.Left is null&&expression.Right is not null)
            {
                if(expression.At.Text is not ("+" or "-"))throw Error(expression.At,"Unsupported unary constant operator.");
                Rational operand=Exact(EvaluateConstantExpression(expression.Right,type,null,rounding,depth+1));
                return Wrap(expression.At.Text=="-"?new Rational(-operand.Numerator,operand.Denominator):operand,expression.At);
            }
            if(expression.Left is not null&&expression.Right is not null)
            {
                if(expression.At.Text is not ("+" or "-" or "*" or "/"))throw Error(expression.At,"Unsupported compile-time arithmetic operator.");
                Rational left=Exact(EvaluateConstantExpression(expression.Left,type,null,rounding,depth+1));
                Rational right=Exact(EvaluateConstantExpression(expression.Right,type,null,rounding,depth+1));
                if(expression.At.Text=="/"&&right.Numerator.IsZero)throw Error(expression.At,"Division by zero in constant initializer.");
                Rational value=expression.At.Text switch
                {
                    "+"=>left+right,"-"=>left-right,"*"=>left*right,"/"=>left/right,
                    _=>throw new InvalidOperationException()
                };
                return Wrap(value,expression.At);
            }
            throw Error(expression.At,"Invalid compile-time constant expression.");
        }

        /// <summary>
        /// Evaluate supported struct constants field by field, validating initializer shape,
        /// member types and required/default values.
        /// </summary>
        /// <param name="expression">Parsed compile-time struct constructor.</param>
        /// <param name="type">Required struct type.</param>
        /// <param name="rounding">Rounding mode applied when evaluating nested constants.</param>
        /// <param name="depth">Current recursion depth.</param>
        /// <returns>Bound structured constant with folded field values.</returns>
        private Bound EvaluateStructConstant(Expr expression,TirType type,string rounding,int depth)
        {
            var structure=FindStruct(expression.At)??throw Error(expression.At,"Struct constants require a struct construction or another struct constant.");
            if(structure.Type!=type)throw Error(expression.At,$"Expected {type}, found {structure.Type}.");
            if(structure.Initializer is not null)throw Error(expression.At,"Struct constants cannot execute custom init initializers.");
            if(structure.Fields.Any(field=>field.Type.Kind=="buf"))
                throw Error(expression.At,"Struct constants cannot contain array fields yet.");
            if(expression.ArgumentNames is null&&expression.Arguments!.Length!=0)
                throw Error(expression.At,"Struct constant construction requires named fields.");
            var names=new List<string>();var values=new List<Bound>();
            var argumentNames=expression.ArgumentNames??[];
            if(argumentNames.Length!=expression.Arguments!.Length||argumentNames.Distinct().Count()!=argumentNames.Length)
                throw Error(expression.At,"Struct constant construction cannot repeat a field.");
            for(int i=0;i<expression.Arguments.Length;i++)
            {
                var field=structure.Fields.FirstOrDefault(candidate=>candidate.Name==argumentNames[i])
                    ??throw Error(expression.At,$"Unknown constant field '{argumentNames[i]}'.");
                if(structure.Owner!=Context&&!field.Public)throw Error(expression.At,$"Field '{field.Name}' is private.");
                names.Add(field.Name);
                values.Add(EvaluateConstantExpression(expression.Arguments[i],field.Type,field.Nominal,rounding,depth+1));
            }
            var supplied=names.ToHashSet(StringComparer.Ordinal);
            foreach(var field in structure.Fields)
            {
                if(supplied.Contains(field.Name))continue;
                if(field.DefaultInitializer is null)throw Error(expression.At,$"Missing constant field '{field.Name}', which has no default.");
                var defaultExpression=field.DefaultInitializer.Body[0].Value!;
                names.Add(field.Name);
                values.Add(field.DefaultInitializer.Owner.EvaluateConstantExpression(defaultExpression,field.Type,field.Nominal,
                    field.DefaultInitializer.Rounding,depth+1));
            }
            return new(expression.At,type,"struct-new",Name:string.Join(",",names),Choices:values.ToArray());
        }
    }
}
