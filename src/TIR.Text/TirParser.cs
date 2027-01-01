using System.Globalization;
using System.Numerics;
using Triad.Tir;
using Triad.Float;

namespace Triad.Tir.Text;

/// <summary>
/// Original textual IR source coordinates used in parser diagnostics.
/// </summary>
/// <param name="Source">Diagnostic source label.</param>
/// <param name="Line">One-based line number.</param>
/// <param name="Column">One-based UTF-16 column.</param>
public sealed record SourceLocation(string Source, int Line, int Column)
{
    /// <summary>
    /// Format a location as source(line,column) for readable parse errors.
    /// </summary>
    /// <returns>Formatted source location as source(line,column).</returns>
    public override string ToString() => $"{Source}({Line},{Column})";
}

/// <summary>
/// Syntax error from textual TIR parsing, retaining the exact token location separately from
/// the formatted message.
/// </summary>
/// <param name="location">Token coordinates where parsing failed.</param>
/// <param name="message">Human-readable parse diagnostic.</param>
public sealed class TirParseException(SourceLocation location, string message)
    : Exception($"{location}: {message}")
{
    /// <summary>
    /// Original location of the syntax failure, separate from the formatted message.
    /// </summary>
    public SourceLocation Location { get; } = location;
}

/// <summary>Parses one function. The first block is its entry; the header declares its parameters.</summary>
public static class TirParser
{
    /// <summary>
    /// Parse textual TIR into a raw program; callers must validate it before assuming
    /// well-formed executable SSA.
    /// </summary>
    /// <param name="text">Full textual IR for one function.</param>
    /// <param name="sourceName">Diagnostic source label.</param>
    /// <returns>Raw parsed program with first block as entry; not yet semantically validated.</returns>
    /// <exception cref="ArgumentNullException">Text or source label is null.</exception>
    /// <exception cref="TirParseException">The input is not admitted textual IR.</exception>
    public static TirProgram Parse(string text, string sourceName = "<input>")
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(sourceName);
        return new Parser(text, sourceName).Parse();
    }

    /// <summary>
    /// Parse and validate text in one operation, returning the copied graph that execution
    /// backends may trust.
    /// </summary>
    /// <param name="text">Full textual IR for one function.</param>
    /// <param name="sourceName">Diagnostic source label.</param>
    /// <returns>Validated detached TIR graph ready for execution.</returns>
    /// <exception cref="TirParseException">The textual syntax is invalid.</exception>
    /// <exception cref="TirValidationException">The parsed graph violates the semantic contract.</exception>
    public static ValidatedProgram ParseAndValidate(string text, string sourceName = "<input>") =>
        TirValidator.Validate(Parse(text, sourceName));

    /// <summary>
    /// A scanned TIR token with its source coordinates.
    /// </summary>
    /// <param name="Text">Token spelling as read from source.</param>
    /// <param name="Location">Original source location at the token's start.</param>
    private sealed record Token(string Text, SourceLocation Location);

    // An iterative lexer/parser: no recursion proportional to program size.
    /// <summary>
    /// Stateful parser over one token sequence, constructing raw typed TIR instruction records
    /// and blocks before validation.
    /// </summary>
    private sealed class Parser
    {
        private readonly List<Token> tokens;
        private int index;
        /// <summary>
        /// Current token without consuming input.
        /// </summary>
        private Token Current => tokens[index];
        /// <summary>
        /// Initialize the parser from the lexer output for one source string.
        /// </summary>
        /// <param name="text">Textual IR source to tokenize.</param>
        /// <param name="source">Diagnostic source label attached to tokens.</param>
        public Parser(string text, string source) => tokens = Lex(text, source);
        /// <summary>
        /// Construct a parse diagnostic at the current token without advancing.
        /// </summary>
        /// <param name="message">Message describing the syntax error at lookahead.</param>
        /// <returns>Located parse exception ready to throw.</returns>
        private TirParseException Error(string message) => new(Current.Location, message);
        /// <summary>
        /// Test the current token spelling.
        /// </summary>
        /// <param name="text">Exact expected token spelling.</param>
        /// <returns>True when the current token has that spelling, without advancing.</returns>
        private bool At(string text) => Current.Text == text;
        /// <summary>
        /// Consume a token and advance unless already at end-of-input.
        /// </summary>
        /// <returns>Current token, advancing unless it is the EOF sentinel.</returns>
        private Token Take()
        {
            var token = Current;
            if (!At("<eof>")) index++;
            return token;
        }
        /// <summary>
        /// Consume the named token only if it matches.
        /// </summary>
        /// <param name="text">Exact token spelling to consume.</param>
        /// <returns>True when the token matched and was consumed.</returns>
        private bool Match(string text)
        {
            if (!At(text)) return false;
            Take(); return true;
        }
        /// <summary>
        /// Require a particular token and report the current location if it is absent.
        /// </summary>
        /// <param name="text">Required token spelling.</param>
        /// <exception cref="TirParseException">The current token does not match.</exception>
        private void Expect(string text)
        {
            if (!Match(text)) throw Error($"Expected '{text}', found '{Current.Text}'.");
        }
        /// <summary>
        /// Read a valid identifier in the TIR text grammar.
        /// </summary>
        /// <returns>Consumed permitted identifier token spelling.</returns>
        /// <exception cref="TirParseException">The next token is not an identifier.</exception>
        private string Identifier()
        {
            if (Current.Text.Length == 0 || !IsStart(Current.Text[0]))
                throw Error($"Expected an identifier, found '{Current.Text}'.");
            return Take().Text;
        }
        /// <summary>
        /// Read a percent-prefixed SSA value name.
        /// </summary>
        /// <returns>Consumed percent-prefixed SSA identifier.</returns>
        private string ValueName() { Expect("%"); return "%" + Identifier(); }
        /// <summary>
        /// Parse a value type, including a homogeneous buffer of a non-buffer leaf type; void
        /// is handled separately in the function return grammar.
        /// </summary>
        /// <returns>Parsed leaf or homogeneous buffer type descriptor.</returns>
        private TirType Type()
        {
            if (Match("buf"))
            {
                Expect("<");
                // A scalar parser prevents recursive/nested buffer types.
                var element = ScalarType(); Expect(">");
                return TirType.Buffer(element);
            }
            return ScalarType();
        }
        /// <summary>
        /// Parse a leaf type with explicit width/format bounds and special scalar aliases.
        /// </summary>
        /// <returns>Parsed admitted leaf type with checked width or format.</returns>
        private TirType ScalarType()
        {
            if (Match("complex"))return TirType.Complex;
            if (Match("complexp"))return TirType.ComplexP;
            if (Match("char"))return TirType.Char;
            if (Match("string"))return TirType.String;
            if (Match("bool")) return TirType.Bool;
            if (Match("trit")) return TirType.Trit;
            if(Match("tf"))
            {
                Expect("<");var p=Take();Expect(",");var e=Take();Expect(">");
                if(!int.TryParse(p.Text,NumberStyles.None,CultureInfo.InvariantCulture,out int precision)||precision is <2 or >256||
                   !int.TryParse(e.Text,NumberStyles.None,CultureInfo.InvariantCulture,out int exponent)||exponent is <2 or >9)
                    throw new TirParseException(p.Location,"Float format requires P=2..256 and E=2..9.");
                return TirType.Tf(precision,exponent);
            }
            Expect("ti"); Expect("<");
            var width = Current;
            if (!width.Text.All(char.IsAsciiDigit) ||
                !int.TryParse(width.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n is < 1 or > 256)
                throw Error("Expected a ti width from 1 through 256.");
            Take(); Expect(">"); return TirType.Ti(n);
        }
        /// <summary>
        /// Parse a signed arbitrary-precision decimal integer literal without host-width
        /// narrowing.
        /// </summary>
        /// <returns>Mathematical signed integer represented by the current token.</returns>
        private BigInteger Integer()
        {
            var token=Take();
            if(!BigInteger.TryParse(token.Text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var value))
                throw new TirParseException(token.Location,"Expected a signed decimal integer.");
            return value;
        }
        /// <summary>
        /// Map a textual nearest-rounding tie policy to its reference arithmetic enumeration.
        /// </summary>
        /// <returns>Selected nearest-rounding tie mode.</returns>
        private TieMode Rounding()
        {
            var token=Take();return token.Text switch {"evenrank"=>TieMode.EvenRank,"towardzero"=>TieMode.TowardZero,
                _=>throw new TirParseException(token.Location,"Expected explicit rounding: evenrank or towardzero.")};
        }
        /// <summary>
        /// Parse a parenthesized ordered list of typed parameters for a function header or
        /// block label.
        /// </summary>
        /// <returns>Ordered typed SSA parameter declarations.</returns>
        private List<BlockParameter> Parameters()
        {
            List<BlockParameter> parameters = [];
            Expect("(");
            if (!At(")"))
            {
                do
                {
                    var parameter = ValueName(); Expect(":");
                    parameters.Add(new(parameter, Type()));
                } while (Match(","));
            }
            Expect(")");
            return parameters;
        }
        /// <summary>
        /// Parse one function header and its labeled blocks, using the first block as entry
        /// and the header as its signature; leave semantic SSA checks to the validator.
        /// </summary>
        /// <returns>Raw single-function graph with an entry label and declared return type.</returns>
        public TirProgram Parse()
        {
            Expect("func"); Expect("@"); Identifier();
            var signature = Parameters(); Expect("->");
            var returnType = Match("void")?TirType.Void:Type(); Expect("{");
            var blocks = new Dictionary<string, TirBlock>(StringComparer.Ordinal);
            string? entry = null;
            while (!At("}"))
            {
                var label = Current;
                string name = Identifier();
                if (blocks.ContainsKey(name)) throw new TirParseException(label.Location, $"Duplicate block '{name}'.");
                bool isEntry = entry is null;
                entry ??= name;
                List<BlockParameter> parameters = At("(") ? Parameters() : [];
                if (isEntry)
                {
                    // Empty parentheses are a legacy spelling emitted by the
                    // existing frontend. The header is the sole signature.
                    if (parameters.Count != 0)
                        throw new TirParseException(label.Location, "Entry parameters must be declared in the function header, not the entry block label.");
                    parameters = signature;
                }
                Expect(":");
                List<TirInstruction> instructions = [];
                while (At("%") || At("mem.store") || At("mem.push.adaptive") || At("mem.push.inplace") || At("mem.push.many") || At("mem.reserve") || At("print")) instructions.Add(Instruction());
                var terminator = Terminator();
                blocks.Add(name, new(parameters, instructions, terminator));
            }
            Expect("}"); Expect("<eof>");
            if (entry is null) throw Error("A function must contain at least one block.");
            return new(entry, returnType, blocks);
        }
        /// <summary>
        /// Parse one destination-bearing or effect-only instruction into its typed IR record,
        /// dispatching by opcode and reading the corresponding operands and policy tokens.
        /// </summary>
        /// <returns>Typed instruction syntax record for the consumed opcode and operands.</returns>
        private TirInstruction Instruction()
        {
            if (Match("print"))return new PrintOp(ValueName());
            if (Match("mem.reserve"))
            {
                var buffer = ValueName(); Expect(",");
                return new ReserveOp(buffer, ValueName());
            }
            if (Match("mem.push.adaptive"))
            {
                var buffer = ValueName(); Expect(",");
                return new PushAdaptiveOp(buffer, ValueName());
            }
            if (Match("mem.push.many"))
            {
                var buffer = ValueName(); Expect(","); var source = ValueName(); Expect(",");
                if (!int.TryParse(Current.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int policy))
                    throw Error("Expected a signed integer bulk growth policy.");
                Take();
                return new PushManyOp(buffer, source, policy);
            }
            if (Match("mem.push.inplace"))
            {
                var buffer = ValueName(); Expect(",");
                return new PushInPlaceOp(buffer, ValueName());
            }
            if (Match("mem.store"))
            {
                var buffer = ValueName(); Expect(","); var index = ValueName(); Expect(",");
                return new StoreOp(buffer, index, ValueName());
            }
            string dest = ValueName(); Expect(":"); var type = Type(); Expect("=");
            var op = Take();
            if(op.Text is "text.concat" or "text.cmp3")
            {
                var a=ValueName();Expect(",");var b=ValueName();
                if(type!=(op.Text=="text.concat"?TirType.String:TirType.Trit))throw Error("Incorrect text operation result type.");
                return op.Text=="text.concat"?new TextConcatOp(dest,a,b):new TextCompareOp(dest,a,b);
            }
            if(op.Text is "text.format" or "text.format.exact")
            {
                if(type!=TirType.String)throw Error("text.format must return string.");
                return new TextFormatOp(dest,ValueName(),op.Text=="text.format.exact");
            }
            if(op.Text=="text.count")return new TextCountOp(dest,type,ValueName());
            if(op.Text=="text.copy")
            {
                if(type!=TirType.String)throw Error("text.copy must return string.");
                return new TextCopyOp(dest,ValueName());
            }
            if(op.Text=="text.slice")
            {
                if(type!=TirType.String)throw Error("text.slice must return string.");
                var operand=ValueName();Expect(",");var start=ValueName();Expect(",");return new TextSliceOp(dest,operand,start,ValueName());
            }
            if(op.Text=="text.at")
            {
                if(type!=TirType.Char)throw Error("text.at must return char.");
                var operand=ValueName();Expect(",");return new TextAtOp(dest,operand,ValueName());
            }
            if(op.Text=="text.const")
            {
                var literal=Take();
                try
                {
                    string value=TextLiterals.Decode(literal.Text);
                    var literalType=literal.Text[0]=='\''?TirType.Char:TirType.String;
                    if(type!=literalType)throw new FormatException("Text literal quote style must match char/string result type.");
                    return new TextConstOp(dest,TirValue.FromText(type,value));
                }
                catch(Exception e) when(e is FormatException or ArgumentException){throw new TirParseException(literal.Location,e.Message);}
            }
            if (op.Text.StartsWith("cx.", StringComparison.Ordinal))
            {
                var kind = op.Text switch
                {
                    "cx.make" => ComplexKind.Make, "cx.add" => ComplexKind.Add,
                    "cx.sub" => ComplexKind.Sub, "cx.mul" => ComplexKind.Mul,
                    "cx.div" => ComplexKind.Div, "cx.eq" => ComplexKind.Eq,
                    "cx.ne" => ComplexKind.Ne, "cx.real" => ComplexKind.Real,
                    "cx.imag" => ComplexKind.Imag, "cx.conj" => ComplexKind.Conj,
                    "cx.abs2" => ComplexKind.Abs2, "cx.neg" => ComplexKind.Neg,
                    _ => throw new TirParseException(op.Location, "Unknown complex operation.")
                };
                var first = ValueName();
                string? second = null;
                if (kind is not (ComplexKind.Real or ComplexKind.Imag or ComplexKind.Conj
                    or ComplexKind.Abs2 or ComplexKind.Neg))
                {
                    Expect(","); second = ValueName();
                }
                var rounding = TieMode.EvenRank;
                if (kind is ComplexKind.Add or ComplexKind.Sub or ComplexKind.Mul or ComplexKind.Div or ComplexKind.Abs2)
                {
                    Expect(","); rounding = Rounding();
                }
                return new ComplexOp(dest, type, kind, first, second, rounding);
            }
            if(op.Text=="fconst")
            {
                if(At("nan")||At("pinf")||At("ninf"))
                    return new FloatSpecialOp(dest,type,Take().Text switch {"nan"=>FloatKind.NaN,"pinf"=>FloatKind.PositiveInfinity,_=>FloatKind.NegativeInfinity});
                var numerator=Integer();Expect(",");var denominator=Integer();Expect(",");
                return new FloatConstOp(dest,type,new Rational(numerator,denominator),Rounding());
            }
            if(op.Text is "fadd" or "fsub" or "fmul" or "fdiv")
            {
                var a=ValueName();Expect(",");var b=ValueName();Expect(",");
                return new FloatBinaryOp(dest,type,op.Text switch {"fadd"=>FloatBinaryKind.Add,"fsub"=>FloatBinaryKind.Subtract,"fmul"=>FloatBinaryKind.Multiply,_=>FloatBinaryKind.Divide},a,b,Rounding());
            }
            if(op.Text is "fconvert" or "itof" or "ftoi.checked")
            {
                var value=ValueName();
                if(op.Text=="ftoi.checked")return new FloatConvertOp(dest,type,FloatConversion.ToInteger,value,TieMode.TowardZero);
                Expect(",");return new FloatConvertOp(dest,type,op.Text=="fconvert"?FloatConversion.Format:FloatConversion.FromInteger,value,Rounding());
            }
            if(op.Text.StartsWith("fcmp.",StringComparison.Ordinal))
            {
                if(type!=TirType.Bool)throw new TirParseException(op.Location,"Float predicates return bool.");
                var predicate=op.Text switch {"fcmp.eq"=>FloatPredicate.Equal,"fcmp.ne"=>FloatPredicate.NotEqual,
                    "fcmp.lt"=>FloatPredicate.Less,"fcmp.le"=>FloatPredicate.LessEqual,"fcmp.gt"=>FloatPredicate.Greater,
                    "fcmp.ge"=>FloatPredicate.GreaterEqual,"fcmp.ord"=>FloatPredicate.Ordered,"fcmp.uno"=>FloatPredicate.Unordered,
                    _=>throw new TirParseException(op.Location,"Unknown float predicate.")};
                var a=ValueName();Expect(",");return new FloatCompareOp(dest,predicate,a,ValueName());
            }
            if(op.Text.StartsWith("fis.",StringComparison.Ordinal))
            {
                if(type!=TirType.Bool)throw new TirParseException(op.Location,"Float classification returns bool.");
                var classification=op.Text switch {"fis.nan"=>FloatClass.NaN,"fis.inf"=>FloatClass.Infinity,
                    "fis.finite"=>FloatClass.Finite,"fis.zero"=>FloatClass.Zero,"fis.subnormal"=>FloatClass.Subnormal,
                    "fis.normal"=>FloatClass.Normal,_=>throw new TirParseException(op.Location,"Unknown float classification.")};
                return new FloatClassOp(dest,classification,ValueName());
            }
            if(op.Text=="mem.copy")return new BufferCopyOp(dest,type,ValueName());
            if(op.Text=="mem.snapshot")return new BufferSnapshotOp(dest,type,ValueName());
            if(op.Text=="mem.deepcopy")return new BufferDeepCopyOp(dest,type,ValueName());
            if(op.Text=="mem.concat"){var firstBuffer=ValueName();Expect(",");return new BufferConcatOp(dest,type,firstBuffer,ValueName());}
            if(op.Text=="mem.slice"){var buffer=ValueName();Expect(",");var start=ValueName();Expect(",");return new BufferSliceOp(dest,type,buffer,start,ValueName());}
            if (op.Text == "mem.alloc") return new AllocOp(dest, type, ValueName());
            if (op.Text is "mem.alloc.capacity" or "mem.alloc.fixed" or "mem.alloc.length")
            {
                var length = ValueName();
                Expect(",");
                return new CapacityAllocOp(dest, type, length, ValueName(), op.Text != "mem.alloc.capacity")
                    { FixedLength = op.Text == "mem.alloc.length" };
            }
            if (op.Text == "mem.capacity") return new CapacityOp(dest, type, ValueName());
            if (op.Text == "mem.len") return new LengthOp(dest, type, ValueName());
            if (op.Text == "mem.pop") return new PopOp(dest, type, ValueName());
            if (op.Text == "mem.pop.many")
            {
                var buffer = ValueName(); Expect(",");
                return new PopManyOp(dest, type, buffer, ValueName());
            }
            if (op.Text == "mem.load")
            {
                var buffer = ValueName(); Expect(",");
                return new LoadOp(dest, type, buffer, ValueName());
            }
            if (op.Text == "const")
            {
                if (!BigInteger.TryParse(Current.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
                    throw Error("Expected a signed decimal integer constant.");
                Take();
                // The common validator, not the parser, checks numeric range.
                return new ConstOp(dest, new TirValue(type, number));
            }
            if (op.Text is "tshl.checked" or "tshr" or "trol" or "tror")
            {
                var value = ValueName(); Expect(","); var count = ValueName();
                var kind = op.Text switch
                {
                    "tshl.checked" => TritShiftKind.LeftChecked, "tshr" => TritShiftKind.Right,
                    "trol" => TritShiftKind.RotateLeft, _ => TritShiftKind.RotateRight
                };
                return new TritShiftOp(dest, type, kind, value, count);
            }
            if (op.Text == "trit.extract")
            {
                if (type != TirType.Trit) throw new TirParseException(op.Location, "trit.extract must declare a trit result.");
                var value = ValueName(); Expect(",");
                return new TritExtractOp(dest, value, ValueName());
            }
            if (op.Text == "trit.insert")
            {
                var value = ValueName(); Expect(","); var index = ValueName(); Expect(",");
                return new TritInsertOp(dest, type, value, index, ValueName());
            }
            if (op.Text == "trit.neg") return new TritwiseNegOp(dest, type, ValueName());
            if (op.Text is "trit.min" or "trit.max" or "trit.xor" or "trit.cons" or "trit.sum" or "trit.mul" or "trit.imp")
            {
                var leftDigit = ValueName(); Expect(","); var rightDigit = ValueName();
                var operation = op.Text switch
                {
                    "trit.min" => TritwiseKind.Min, "trit.max" => TritwiseKind.Max,
                    "trit.xor" => TritwiseKind.Xor, "trit.cons" => TritwiseKind.Consensus,
                    "trit.sum" => TritwiseKind.Sum, "trit.imp" => TritwiseKind.Implication, _ => TritwiseKind.Multiply
                };
                return new TritwiseOp(dest, type, operation, leftDigit, rightDigit);
            }
            if (op.Text == "tabs") return new AbsOp(dest, type, ValueName());
            if (op.Text == "tcmp.range")
            {
                if (type != TirType.Trit) throw new TirParseException(op.Location, "tcmp.range must declare a trit result.");
                var value = ValueName(); Expect(","); var minimum = ValueName(); Expect(",");
                return new RangeOp(dest, value, minimum, ValueName());
            }
            if (op.Text == "tselect3")
            {
                var condition = ValueName(); Expect(",");
                var negative = ValueName(); Expect(",");
                var zero = ValueName(); Expect(",");
                return new Select3Op(dest, type, condition, negative, zero, ValueName());
            }
            if (op.Text == "tcmp.band")
            {
                if (type != TirType.Trit)
                    throw new TirParseException(op.Location, "tcmp.band must declare a trit result.");
                var bandLeft = ValueName(); Expect(",");
                var bandRight = ValueName(); Expect(",");
                return new CmpBandOp(dest, bandLeft, bandRight, ValueName());
            }
            if (op.Text == "enum.checked")
            {
                var operand = ValueName();
                var allowed = new List<BigInteger>();
                do { Expect(","); allowed.Add(Integer()); } while (At(","));
                return new EnumCheckOp(dest, type, operand, allowed);
            }
            if (op.Text is "tneg.checked" or "tconvert.checked")
            {
                var operand = ValueName();
                return op.Text == "tneg.checked" ? new NegOp(dest, type, operand) : new ConvertOp(dest, type, operand);
            }
            if (op.Text is not ("tadd.checked" or "tsub.checked" or "tmul.checked" or "tdiv.checked" or "trem" or "tcmp3" or "tmin" or "tmax"))
                throw new TirParseException(op.Location, $"Unknown instruction '{op.Text}'.");
            var left = ValueName(); Expect(","); var right = ValueName();
            return op.Text switch
            {
                "tadd.checked" => new AddOp(dest, type, left, right),
                "tsub.checked" => new SubOp(dest, type, left, right),
                "tmul.checked" => new MulOp(dest, type, left, right),
                "tdiv.checked" => new DivOp(dest, type, left, right),
                "tmin" => new MinOp(dest, type, left, right),
                "tmax" => new MaxOp(dest, type, left, right),
                "trem" => new RemOp(dest, type, left, right),
                "tcmp3" when type == TirType.Trit => new Cmp3Op(dest, left, right),
                _ => throw new TirParseException(op.Location, "tcmp3 must declare a trit result.")
            };
        }
        /// <summary>
        /// Parse a successor label with its optional ordered SSA argument list.
        /// </summary>
        /// <returns>Parsed branch target with successor label and ordered argument names.</returns>
        private BranchTarget Target()
        {
            var name = Identifier();
            List<string> args = [];
            if (Match("("))
            {
                if (!At(")")) do { args.Add(ValueName()); } while (Match(","));
                Expect(")");
            }
            return new(name, args);
        }
        /// <summary>
        /// Parse an explicit branch, three-way switch, value return or void return.
        /// </summary>
        /// <returns>Parsed explicit block terminator and any successor or result operands.</returns>
        private TirTerminator Terminator()
        {
            if (Match("ret")) return At("%")?new Return(ValueName()):new ReturnVoid();
            if (Match("br")) return new Branch(Target());
            if (Match("switch3"))
            {
                var condition = ValueName(); Expect(",");
                var less = Target(); Expect(",");
                var equal = Target(); Expect(",");
                return new Switch3(condition, less, equal, Target());
            }
            throw Error("Expected a block terminator: ret, br, or switch3.");
        }
    }

    /// <summary>
    /// Recognize an allowed first identifier character in the textual IR grammar.
    /// </summary>
    /// <param name="c">Candidate UTF-16 code unit.</param>
    /// <returns>True for an admitted first ASCII identifier character.</returns>
    private static bool IsStart(char c) => char.IsAsciiLetter(c) || c == '_';
    /// <summary>
    /// Recognize allowed continuation characters of a textual IR identifier.
    /// </summary>
    /// <param name="c">Candidate UTF-16 code unit.</param>
    /// <returns>True for an admitted identifier start, digit or dot.</returns>
    private static bool IsPart(char c) => IsStart(c) || char.IsAsciiDigit(c) || c == '.';
    /// <summary>
    /// Scan punctuation, signed numbers, identifiers and quoted text into location-bearing
    /// tokens; ignore whitespace/comments and reject unexpected characters.
    /// </summary>
    /// <param name="text">Source text to scan.</param>
    /// <param name="source">Diagnostic source label.</param>
    /// <returns>Location-bearing token list with terminal EOF sentinel.</returns>
    /// <exception cref="TirParseException">Token structure contains an unexpected character, malformed sign or invalid quoted literal.</exception>
    private static List<Token> Lex(string text, string source)
    {
        List<Token> tokens = [];
        int offset = 0, line = 1, column = 1;
        while (offset < text.Length)
        {
            char c = text[offset];
            if (c is '\r' or '\n')
            {
                if (c == '\r' && offset + 1 < text.Length && text[offset + 1] == '\n') offset++;
                offset++; line++; column = 1; continue;
            }
            if (char.IsWhiteSpace(c) || (offset == 0 && c == '\uFEFF')) { offset++; column++; continue; }
            if (c == '/' && offset + 1 < text.Length && text[offset + 1] == '/')
            {
                while (offset < text.Length && text[offset] is not ('\r' or '\n')) { offset++; column++; }
                continue;
            }
            var location = new SourceLocation(source, line, column);
            int start = offset;
            if(c is '\'' or '"')
            {
                try {offset=TextLiterals.End(text,offset);}
                catch(FormatException e){throw new TirParseException(location,e.Message);}
            }
            else if (c == '-' && offset + 1 < text.Length && text[offset + 1] == '>') offset += 2;
            else if (IsStart(c)) { do { offset++; } while (offset < text.Length && IsPart(text[offset])); }
            else if (char.IsAsciiDigit(c) || c is '+' or '-')
            {
                if (c is '+' or '-') offset++;
                int digits = offset;
                while (offset < text.Length && char.IsAsciiDigit(text[offset])) offset++;
                if (offset == digits) throw new TirParseException(location, "A sign must be followed by decimal digits.");
            }
            else if ("%@(){}:,=<>".Contains(c)) offset++;
            else throw new TirParseException(location, $"Unexpected character '{c}'.");
            tokens.Add(new(text[start..offset], location));
            column += offset - start;
        }
        tokens.Add(new("<eof>", new(source, line, column)));
        return tokens;
    }
}
