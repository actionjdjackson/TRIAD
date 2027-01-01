using System.Numerics;

namespace Triad.Tir;

// Common software lowerings use only add/subtract and signed branches. In
// particular, binary bitwise instructions do NOT implement balanced tritwise ops.
// Scratch registers never alias SSA values. Each lowering consumes one TIR step;
// its finite internal loops do not consume additional TIR instruction-budget units.
/// <summary>
/// Emit shared integer and tritwise software sequences using signed arithmetic and branches,
/// with scratch registers outside SSA allocation.
/// </summary>
/// <param name="native">True for native ternary mnemonics; false for binary RV32I.</param>
/// <param name="line">Callback appending one assembly line.</param>
/// <param name="fresh">Callback generating unique local labels.</param>
/// <param name="register">Callback resolving an SSA name to a current operand register.</param>
/// <param name="type">Callback resolving an SSA operand's TIR type.</param>
internal sealed class TernaryScalarLowering(bool native, Action<string> line,
    Func<string> fresh, Func<string,string> register, Func<string,TirType> type)
{
    /// <summary>
    /// Mnemonic suffix selecting native ternary instructions or the unadorned RV32I spelling.
    /// </summary>
    private string S => native ? ".t" : "";
    /// <summary>
    /// Target-specific first digit scratch register.
    /// </summary>
    private string A => native ? "x53" : "x26";
    /// <summary>
    /// Target-specific second digit scratch register.
    /// </summary>
    private string B => native ? "x54" : "x27";
    /// <summary>
    /// Emit the selected binary or ternary mnemonic spelling and its operands.
    /// </summary>
    /// <param name="op">Base instruction mnemonic without target suffix.</param>
    /// <param name="args">Formatted assembly operands.</param>
    private void Op(string op,string args)=>line($"{op}{S} {args}");
    /// <summary>
    /// Emit an immediate load into the supplied register.
    /// </summary>
    /// <param name="r">Destination register name.</param>
    /// <param name="n">Integer immediate to materialize.</param>
    private void Li(string r,BigInteger n)=>Op("li",$"{r}, {n}");
    /// <summary>
    /// Emit a register copy via addition of zero.
    /// </summary>
    /// <param name="d">Destination register name.</param>
    /// <param name="s">Source register name.</param>
    private void Move(string d,string s)=>Op("addi",$"{d}, {s}, 0");
    /// <summary>
    /// Emit register addition in the selected instruction dialect.
    /// </summary>
    /// <param name="d">Destination register name.</param>
    /// <param name="a">Left operand register name.</param>
    /// <param name="b">Right operand register name.</param>
    private void Add(string d,string a,string b)=>Op("add",$"{d}, {a}, {b}");
    /// <summary>
    /// Emit register subtraction in the selected instruction dialect.
    /// </summary>
    /// <param name="d">Destination register name.</param>
    /// <param name="a">Minuend register name.</param>
    /// <param name="b">Subtrahend register name.</param>
    private void Sub(string d,string a,string b)=>Op("sub",$"{d}, {a}, {b}");
    /// <summary>
    /// Emit in-place addition of a signed immediate.
    /// </summary>
    /// <param name="r">Register updated in place.</param>
    /// <param name="n">Signed immediate delta.</param>
    private void Inc(string r,int n)=>Op("addi",$"{r}, {r}, {n}");
    /// <summary>
    /// Emit a signed less-than branch.
    /// </summary>
    /// <param name="a">Left signed operand register.</param>
    /// <param name="b">Right signed operand register.</param>
    /// <param name="label">Branch target taken when left is less than right.</param>
    private void Lt(string a,string b,string label)=>Op("blt",$"{a}, {b}, {label}");
    /// <summary>
    /// Emit an equality branch.
    /// </summary>
    /// <param name="a">Left operand register.</param>
    /// <param name="b">Right operand register.</param>
    /// <param name="label">Branch target taken when both are equal.</param>
    private void Eq(string a,string b,string label)=>Op("beq",$"{a}, {b}, {label}");
    /// <summary>
    /// Emit an unconditional jump without a link result.
    /// </summary>
    /// <param name="label">Assembly target label.</param>
    private void Jump(string label)=>Op("jal",$"zero, {label}");
    /// <summary>
    /// Define a fresh or shared control-flow label.
    /// </summary>
    /// <param name="label">Label name to define in the output.</param>
    private void Label(string label)=>line(label+":");
    /// <summary>
    /// Multiply a register by three using two additions and a temporary.
    /// </summary>
    /// <param name="r">Register multiplied by three in place.</param>
    /// <param name="temporary">Distinct scratch register for the doubled value.</param>
    private void Triple(string r,string temporary){Add(temporary,r,r);Add(r,temporary,r);}

    /// <summary>
    /// Return the result type for operations covered by the shared software scalar lowering.
    /// </summary>
    /// <param name="op">Candidate scalar instruction.</param>
    /// <returns>Its TIR result type when the shared lowering implements it, otherwise null.</returns>
    internal static TirType? ResultType(TirInstruction op)=>op switch
    {
        CmpBandOp or RangeOp or TritExtractOp=>TirType.Trit,
        MulOp a=>a.ResultType, DivOp a=>a.ResultType, RemOp a=>a.ResultType,
        AbsOp a=>a.ResultType, MinOp a=>a.ResultType, MaxOp a=>a.ResultType,
        TritwiseNegOp a=>a.ResultType, TritwiseOp a=>a.ResultType,
        TritShiftOp a=>a.ResultType, TritInsertOp a=>a.ResultType,
        _=>null
    };

    // Balanced quotient/remainder: input = 3*q + digit, digit in {-1,0,1}.
    // Uses two independent output registers only. The input may alias digit.
    // This bounded software division is deliberately simple, not optimized.
    /// <summary>
    /// Emit repeated signed adjustments by three to obtain a balanced least-significant digit
    /// and exact quotient.
    /// </summary>
    /// <param name="input">Register holding the input integer; may alias digit.</param>
    /// <param name="digit">Register receiving minus one, zero or plus one remainder.</param>
    /// <param name="q">Distinct register receiving the balanced quotient.</param>
    private void Divide3(string input,string digit,string q)
    {
        Move(digit,input);Li(q,0);
        string loop=fresh(),pos=fresh(),neg=fresh(),done=fresh();Label(loop);
        Inc(digit,-1);Lt("zero",digit,pos);
        Inc(digit,2);Lt(digit,"zero",neg);
        Inc(digit,-1);Jump(done);
        Label(pos);Inc(digit,-2);Inc(q,1);Jump(loop);
        Label(neg);Inc(digit,2);Inc(q,-1);Jump(loop);Label(done);
    }
    /// <summary>
    /// Accumulate one balanced digit's weighted contribution, adding, skipping or subtracting
    /// its place value.
    /// </summary>
    /// <param name="result">Accumulator register, updated in place.</param>
    /// <param name="digit">Register holding a balanced digit.</param>
    /// <param name="place">Register holding its radix-three place weight.</param>
    private void WeightedAdd(string result,string digit,string place)
    {
        string neg=fresh(),done=fresh();Eq(digit,"zero",done);Lt(digit,"zero",neg);
        Add(result,result,place);Jump(done);Label(neg);Sub(result,result,place);Label(done);
    }
    /// <summary>
    /// Emit a three-way classification of a value relative to lower and upper endpoints.
    /// </summary>
    /// <param name="d">Result trit register.</param>
    /// <param name="v">Value register to classify.</param>
    /// <param name="lo">Inclusive lower endpoint register.</param>
    /// <param name="hi">Inclusive upper endpoint register.</param>
    private void Range(string d,string v,string lo,string hi)
    {
        string neg=fresh(),pos=fresh(),done=fresh();
        Lt(v,lo,neg);Lt(hi,v,pos);Li(d,0);Jump(done);
        Label(neg);Li(d,-1);Jump(done);Label(pos);Li(d,1);Label(done);
    }
    /// <summary>
    /// Emit signed result range checks for the target TIR type.
    /// </summary>
    /// <param name="d">Register containing a candidate result.</param>
    /// <param name="t">TIR type supplying inclusive minimum and maximum; runtime overflow branches to the shared trap label.</param>
    private void Bound(string d,TirType t)
    {
        Li("t3",t.MinValue);Lt(d,"t3","overflow");
        Li("t3",t.MaxValue);Lt("t3",d,"overflow");
    }
    /// <summary>
    /// Reject a negative or too-large digit index before field access.
    /// </summary>
    /// <param name="index">Register holding the numeric digit index.</param>
    /// <param name="width">Number of trits addressable, using zero-based indexing.</param>
    private void Index(string index,int width)
    {
        Lt(index,"zero","digit_index");Li("t6",width);
        string valid=fresh();Lt(index,"t6",valid);Jump("digit_index");Label(valid);
    }
    /// <summary>
    /// Dispatch a supported scalar software operation and return whether it was lowered.
    /// </summary>
    /// <param name="op">Validated TIR instruction in the scalar subset.</param>
    /// <param name="d">Destination register assigned by the caller, with scratch nonaliasing requirements.</param>
    /// <returns>True if code was appended for the instruction; false for an unhandled instruction.</returns>
    internal bool Emit(TirInstruction op,string d)
    {
        // Resolve a TIR operand name through the caller's register-home callback.
        string R(string name)=>register(name);
        switch(op)
        {
            case MulOp a: Multiply(d,R(a.Left),R(a.Right),a.ResultType);return true;
            case DivOp a: Divide(d,R(a.Left),R(a.Right),false);return true;
            case RemOp a: Divide(d,R(a.Left),R(a.Right),true);return true;
            case CmpBandOp a:
                Lt(R(a.Tolerance),"zero","invalid_tolerance");
                // |left-right| <= 531440 for supported 12-trit operands. Both
                // target register formats have headroom; no ti<12> check here.
                Sub("t4",R(a.Left),R(a.Right));Sub("t5","zero",R(a.Tolerance));
                Range(d,"t4","t5",R(a.Tolerance));return true;
            case RangeOp a:
                Lt(R(a.Maximum),R(a.Minimum),"invalid_range");
                Range(d,R(a.Value),R(a.Minimum),R(a.Maximum));return true;
            case AbsOp a:
                Move(d,R(a.Operand));string done=fresh();Lt("zero",d,done);
                Sub(d,"zero",d);Label(done);return true;
            case MinOp a: MinMax(d,R(a.Left),R(a.Right),false);return true;
            case MaxOp a: MinMax(d,R(a.Left),R(a.Right),true);return true;
            case TritwiseNegOp a: Sub(d,"zero",R(a.Operand));return true;
            case TritwiseOp a:
                Move("t3",R(a.Left));Move("t4",R(a.Right));Li("t5",1);Li(d,0);
                string loop=fresh();Label(loop);
                Divide3("t3",A,"t6");Move("t3","t6");
                Divide3("t4",B,"t6");Move("t4","t6");
                DigitOperation(a.Operation);WeightedAdd(d,A,"t5");
                Triple("t5","t6");Li("t6",BigInteger.Pow(3,a.ResultType.Width));Lt("t5","t6",loop);return true;
            case TritExtractOp a:
                Index(R(a.Index),type(a.Value).Width);
                Move("t5",R(a.Index));Move(d,R(a.Value));
                string extract=fresh(),extracted=fresh();Label(extract);
                Divide3(d,"t3","t4");Eq("t5","zero",extracted);
                Move(d,"t4");Inc("t5",-1);Jump(extract);
                Label(extracted);Move(d,"t3");return true;
            case TritInsertOp a:
                Index(R(a.Index),a.ResultType.Width);
                Move("t5",R(a.Index));Move(d,R(a.Value));Li("t6",1);
                string insert=fresh(),inserted=fresh();Label(insert);
                Divide3(d,"t3","t4");Eq("t5","zero",inserted);
                Move(d,"t4");Triple("t6","t3");Inc("t5",-1);Jump(insert);
                Label(inserted);Sub("t3",R(a.Digit),"t3");Move(d,R(a.Value));
                // Difference is -2..2; add/subtract one place until exhausted.
                string adjust=fresh(),negative=fresh(),end=fresh();Label(adjust);
                Eq("t3","zero",end);Lt("t3","zero",negative);
                Add(d,d,"t6");Inc("t3",-1);Jump(adjust);
                Label(negative);Sub(d,d,"t6");Inc("t3",1);Jump(adjust);Label(end);return true;
            case TritShiftOp a: Shift(a,d);return true;
            default:return false;
        }
    }
    /// <summary>
    /// Copy the signed operand and convert it to a nonnegative magnitude for arithmetic.
    /// </summary>
    /// <param name="d">Destination register for the magnitude.</param>
    /// <param name="value">Register containing the signed source.</param>
    private void Magnitude(string d,string value)
    {
        Move(d,value);string done=fresh();
        Lt("zero",d,done);Sub(d,"zero",d);Label(done);
    }
    /// <summary>
    /// Negate the result exactly when the two source operands have opposite signs.
    /// </summary>
    /// <param name="d">Register containing the unsigned product or quotient, updated in place.</param>
    /// <param name="left">Original left signed operand register.</param>
    /// <param name="right">Original right signed operand register.</param>
    private void ProductSign(string d,string left,string right)
    {
        string leftNegative=fresh(),negate=fresh(),done=fresh();
        Lt(left,"zero",leftNegative);Lt(right,"zero",negate);Jump(done);
        Label(leftNegative);Lt(right,"zero",done);
        Label(negate);Sub(d,"zero",d);Label(done);
    }
    /// <summary>
    /// Emit checked multiplication of magnitudes with bounded partial sums and chunks, then
    /// restore the product sign.
    /// </summary>
    /// <param name="d">Destination register for the checked signed product.</param>
    /// <param name="left">Left signed source register.</param>
    /// <param name="right">Right signed source register.</param>
    /// <param name="result">TIR result type supplying the symmetric checked range.</param>
    private void Multiply(string d,string left,string right,TirType result)
    {
        // Accumulate positive chunks. Never form a full machine-width product:
        // every doubled chunk / partial sum is checked before it can exceed
        // 2*MaxValue (531440 at width 12), safely inside both target registers.
        // t4 = remaining multiplier; t5 = chunk; t6 = chunk multiplicity.
        Magnitude("t4",right);Li(d,0);Li("t3",result.MaxValue);
        string outer=fresh(),inner=fresh(),consume=fresh(),done=fresh();
        Label(outer);Eq("t4","zero",done);
        Magnitude("t5",left);Li("t6",1);
        Label(inner);Sub("t4","t4","t6");Lt("t4","t6",consume);
        Add("t4","t4","t6");Add("t6","t6","t6");Add("t5","t5","t5");
        Lt("t3","t5","overflow");Jump(inner);
        Label(consume);Add(d,d,"t5");Lt("t3",d,"overflow");Jump(outer);
        Label(done);ProductSign(d,left,right);
    }
    /// <summary>
    /// Emit magnitude division with zero-divisor checking and restore quotient or remainder
    /// sign according to truncation toward zero.
    /// </summary>
    /// <param name="d">Destination register for quotient or remainder.</param>
    /// <param name="left">Dividend register.</param>
    /// <param name="right">Divisor register; zero branches to division_by_zero.</param>
    /// <param name="remainder">True for a dividend-signed remainder, false for quotient.</param>
    private void Divide(string d,string left,string right,bool remainder)
    {
        Eq(right,"zero","division_by_zero");
        // Truncation toward zero: divide magnitudes, then restore signs.
        // t3 = residual magnitude; t4 = divisor; t5/t6 = doubled chunk/weight.
        // A chunk doubles only when twice it is <= the residual, so every
        // intermediate and quotient fits the symmetric source integer range.
        Magnitude("t3",left);Magnitude("t4",right);Li(d,0);
        string outer=fresh(),inner=fresh(),consume=fresh(),done=fresh();
        Label(outer);Lt("t3","t4",done);Move("t5","t4");Li("t6",1);
        Label(inner);Sub("t3","t3","t5");Lt("t3","t5",consume);
        Add("t3","t3","t5");Add("t5","t5","t5");Add("t6","t6","t6");Jump(inner);
        Label(consume);Add(d,d,"t6");Jump(outer);Label(done);
        if(remainder)
        {
            Move(d,"t3");string positive=fresh();
            Lt("zero",left,positive);Sub(d,"zero",d);Label(positive);
        }
        else ProductSign(d,left,right);
    }
    /// <summary>
    /// Select the signed minimum or maximum without changing the input values.
    /// </summary>
    /// <param name="d">Destination register for the selected value.</param>
    /// <param name="a">First candidate register.</param>
    /// <param name="b">Second candidate register.</param>
    /// <param name="maximum">True to select maximum; false to select minimum.</param>
    private void MinMax(string d,string a,string b,bool maximum)
    {
        string takeA=fresh(),done=fresh();
        Lt(maximum?b:a,maximum?a:b,takeA);Move(d,b);Jump(done);Label(takeA);Move(d,a);Label(done);
    }
    /// <summary>
    /// Apply the selected balanced-trit operation to the extracted digit operands.
    /// </summary>
    /// <param name="kind">Balanced digit operation applied to A and B, with result replacing A.</param>
    /// <exception cref="NotSupportedException">Operation has no supported digit table lowering.</exception>
    private void DigitOperation(TritwiseKind kind)
    {
        string done=fresh(),other=fresh();
        switch(kind)
        {
            case TritwiseKind.Min: MinMax(A,A,B,false);break;
            case TritwiseKind.Max: MinMax(A,A,B,true);break;
            case TritwiseKind.Implication: Sub(A,"zero",A);MinMax(A,A,B,true);break;
            case TritwiseKind.Consensus:
                Eq(A,B,done);Li(A,0);Label(done);break;
            case TritwiseKind.Multiply:
            case TritwiseKind.Xor:
                Eq(A,"zero",done);Lt(A,"zero",other);Move(A,B);Jump(done);
                Label(other);Sub(A,"zero",B);Label(done);
                if(kind==TritwiseKind.Xor)Sub(A,"zero",A);break;
            case TritwiseKind.Sum:
                Add(A,A,B);Li("t6",2);Eq(A,"t6",other);Li("t6",-2);
                string minus=fresh();Eq(A,"t6",minus);Jump(done);
                Label(other);Li(A,-1);Jump(done);Label(minus);Li(A,1);Label(done);break;
            default:throw new NotSupportedException($"Unsupported tritwise operation {kind}.");
        }
    }
    /// <summary>
    /// Emit checked left shifts, digit-discarding right shifts or width-normalized rotations,
    /// rejecting negative counts.
    /// </summary>
    /// <param name="a">Shift or rotation with typed operand, count and result width.</param>
    /// <param name="d">Destination register containing the shifted/rotated integer; invalid count or overflow branches to a runtime trap.</param>
    private void Shift(TritShiftOp a,string d)
    {
        string count=register(a.Count),value=register(a.Value);
        int width=a.ResultType.Width;
        Lt(count,"zero","digit_count");Move("t5",count);Move(d,value);
        string loop=fresh(),done=fresh(),small=fresh();Li("t6",width);
        if(a.Operation is TritShiftKind.RotateLeft or TritShiftKind.RotateRight)
        {
            string reduce=fresh();Label(reduce);Lt("t5","t6",small);
            Sub("t5","t5","t6");Jump(reduce);Label(small);
        }
        else
        {
            Lt("t5","t6",small);
            if(a.Operation==TritShiftKind.LeftChecked){Eq(d,"zero",done);Jump("overflow");}
            else {Li(d,0);Jump(done);}
            Label(small);
        }
        Label(loop);Eq("t5","zero",done);
        if(a.Operation==TritShiftKind.LeftChecked)
        {
            Triple(d,"t4");Bound(d,a.ResultType);
        }
        else if(a.Operation is TritShiftKind.Right or TritShiftKind.RotateRight)
        {
            Divide3(d,"t3","t4");Move(d,"t4");
            if(a.Operation==TritShiftKind.RotateRight)
            {
                Li("t6",BigInteger.Pow(3,width-1));WeightedAdd(d,"t3","t6");
            }
        }
        else
        {
            // Remove the high balanced digit, triple the remainder, append it.
            BigInteger place=BigInteger.Pow(3,width-1),half=(place-1)/2;
            string positive=fresh(),negative=fresh(),join=fresh();
            Li("t6",half);Lt("t6",d,positive);Li("t6",-half);Lt(d,"t6",negative);
            Li("t3",0);Jump(join);
            Label(positive);Li("t6",place);Sub(d,d,"t6");Li("t3",1);Jump(join);
            Label(negative);Li("t6",place);Add(d,d,"t6");Li("t3",-1);
            Label(join);Triple(d,"t4");Add(d,d,"t3");
        }
        Inc("t5",-1);Jump(loop);Label(done);
    }
}
