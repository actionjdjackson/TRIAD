using System.Text;
using Triad.Float;

namespace Triad.Tir;

/// <summary>Opt-in standalone Float27 lowering for the experimental direct driver.</summary>
public static partial class Rebel6Float27
{
    /// <summary>
    /// Validate the parameterless program and generate experimental direct Float27 assembly,
    /// optionally enabling dynamic arrays and optimized arithmetic.
    /// </summary>
    /// <param name="validated">Validated TIR module in the supported direct Float27 subset.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions.</param>
    /// <param name="dynamicArrays">True to enable the dynamic array variant.</param>
    /// <param name="optimize">True to select optimized arithmetic emission.</param>
    /// <returns>Direct REBEL-6 assembly with two-word floating-point values.</returns>
    public static string Emit(ValidatedProgram validated, int maxInstructions=100_000, bool dynamicArrays=false, bool optimize=false)
    {
        ArgumentNullException.ThrowIfNull(validated);
        validated.RequireParameterlessEntry("REBEL6",allowComplex:true);
        if(maxInstructions is <1 or >1_000_000) throw new ArgumentOutOfRangeException(nameof(maxInstructions));
        return new Code(validated.Program,dynamicArrays,optimize).Generate(maxInstructions);
    }

    /// <summary>
    /// Maintains typed SSA stack homes, assembly labels, memory integration and software
    /// floating-point and complex lowering.
    /// </summary>
    /// <param name="program">TIR module to lower.</param>
    /// <param name="arrays">Whether dynamic array operations are enabled.</param>
    /// <param name="optimize">Whether optimized arithmetic emission is selected.</param>
    private sealed partial class Code(TirProgram program,bool arrays,bool optimize)
    {
        private Func<TirInstruction,string>? emitMemory;
        /// <summary>
        /// Recognize the wide index types accepted by the dynamic-array lowering.
        /// </summary>
        /// <param name="t">Candidate TIR integer type.</param>
        /// <returns>True for a 40- or 27-trit index type.</returns>
        private static bool Index(TirType t)=>t==TirType.Ti(40)||t==TirType.Ti(27);
        /// <summary>
        /// Recognize the bounded scalar types, range-oriented Float27 and complex type
        /// accepted by this emitter.
        /// </summary>
        /// <param name="t">Candidate TIR type.</param>
        /// <returns>True for complex, Float27 or a supported narrow scalar.</returns>
        private static bool Supported(TirType t)=>t==TirType.Complex || t==TirType.Tf(18,9) || (t.IsScalar && t.Width<=12);
        private readonly StringBuilder text=new();
        private readonly Dictionary<string,int> slots=new();
        private readonly Dictionary<string,TirType> types=new();
        private readonly Dictionary<string,string> blocks=new();
        private int serial,frame;
        /// <summary>
        /// Allocate a unique internal label for generated control flow.
        /// </summary>
        /// <returns>Unique internal assembly label.</returns>
        private string Label()=>"F"+serial++;
        /// <summary>
        /// Append a line of native assembly.
        /// </summary>
        /// <param name="line">Assembly line to append.</param>
        private void Op(string line)=>text.AppendLine(line);
        /// <summary>
        /// Define an assembly label at the current output position.
        /// </summary>
        /// <param name="label">Assembly label to define.</param>
        private void Mark(string label)=>Op(label+":");
        /// <summary>
        /// Emit an unconditional jump without a guest link register.
        /// </summary>
        /// <param name="label">Assembly label to jump to.</param>
        private void Go(string label)=>Op($"jal.t zero, {label}");
        /// <summary>
        /// Emit a signed less-than branch between two native registers.
        /// </summary>
        /// <param name="a">Left register number.</param>
        /// <param name="b">Right register number.</param>
        /// <param name="label">Label reached if the signed left value is less than the right.</param>
        private void Lt(int a,int b,string label)=>Op($"blt.t x{a}, x{b}, {label}");
        /// <summary>
        /// Emit an equality branch between two native registers.
        /// </summary>
        /// <param name="a">Left register number.</param>
        /// <param name="b">Right register number.</param>
        /// <param name="label">Label reached if the values are equal.</param>
        private void Eq(int a,int b,string label)=>Op($"beq.t x{a}, x{b}, {label}");
        /// <summary>
        /// Copy a native register by adding zero.
        /// </summary>
        /// <param name="d">Destination register number.</param>
        /// <param name="a">Source register number.</param>
        private void Move(int d,int a)=>Op($"addi.t x{d}, x{a}, 0");
        /// <summary>
        /// Materialize a signed integer constant in a native register.
        /// </summary>
        /// <param name="d">Destination register number.</param>
        /// <param name="n">Integer immediate.</param>
        private void Set(int d,int n)=>Op($"li.t x{d}, {n}");
        /// <summary>
        /// Add a signed immediate to a register in place.
        /// </summary>
        /// <param name="d">Register number updated in place.</param>
        /// <param name="n">Signed immediate to add.</param>
        private void Inc(int d,int n)=>Op($"addi.t x{d}, x{d}, {n}");
        /// <summary>
        /// Emit ternary addition of two integer registers into the destination.
        /// </summary>
        /// <param name="d">Destination register number.</param>
        /// <param name="a">Left operand register number.</param>
        /// <param name="b">Right operand register number.</param>
        private void Add(int d,int a,int b)=>Op($"add.t x{d}, x{a}, x{b}");
        /// <summary>
        /// Emit ternary subtraction of two integer registers into the destination.
        /// </summary>
        /// <param name="d">Destination register number.</param>
        /// <param name="a">Minuend register number.</param>
        /// <param name="b">Subtrahend register number.</param>
        private void Sub(int d,int a,int b)=>Op($"sub.t x{d}, x{a}, x{b}");
        /// <summary>
        /// Emit the ternary sign-inversion instruction for a register.
        /// </summary>
        /// <param name="d">Register number negated in place.</param>
        private void Neg(int d)=>Op($"sti.t x{d}, x{d}");
        /// <summary>
        /// Compute the stack-home address span, using four address units per scalar word,
        /// eight per Float27 and sixteen per complex value.
        /// </summary>
        /// <param name="type">TIR value type.</param>
        /// <returns>Storage size in target address units (4 scalar, 8 Float27, 16 complex).</returns>
        private static int Size(TirType type)=>type.IsComplex?16:type.IsFloat?8:4;
        /// <summary>
        /// Load every consecutive word of the SSA value's stack home into consecutive
        /// registers.
        /// </summary>
        /// <param name="d">First destination register number, followed by consecutive registers for multiword values.</param>
        /// <param name="name">SSA value name whose stored representation is loaded.</param>
        private void Read(int d,string name)
        {
            for(int i=0;i<Size(types[name]);i+=4)
                Op($"lw.t x{d+i/4}, sp, {slots[name]+i}");
        }
        /// <summary>
        /// Validate an SSA type against enabled scalar and array features and assign its
        /// stack home.
        /// </summary>
        /// <param name="name">SSA result name.</param>
        /// <param name="type">TIR type controlling the size of its storage home.</param>
        private void Define(string name,TirType type)
        {
            if(!Supported(type) && !(arrays && (Index(type) || (type.Kind=="buf" && Supported(type.ElementType!)))))
                throw new NotSupportedException($"REBEL6 Float27 does not support {type}.");
            types.Add(name,type); slots.Add(name,frame); frame+=Size(type);
        }
        /// <summary>
        /// Construct word-level parallel edge copies, including all words of float and
        /// complex values, before the branch.
        /// </summary>
        /// <param name="target">Target block and arguments transferred in parallel, including multiword values.</param>
        private void Edge(BranchTarget target)
        {
            var moves=new List<(string,string)>();
            var parameters=program.Blocks[target.Block].Parameters;
            for(int i=0;i<parameters.Count;i++)
            {
                string name=parameters[i].Name;
                for(int k=0;k<Size(types[name]);k+=4)
                    moves.Add(((slots[name]+k).ToString(),(slots[target.Arguments[i]]+k).ToString()));
            }
            ParallelCopies.Emit(moves,"tmp",(to,from)=>{
                if(from!="tmp") Op($"lw.t x46, sp, {from}");
                if(to=="tmp") Move(47,46);
                else Op($"sw.t sp, x{(from=="tmp"?47:46)}, {to}");
            });
            Go(blocks[target.Block]);
        }
        /// <summary>
        /// Materialize a Float27 significand and exponent pair, including the reserved
        /// exponent and significand encodings for specials.
        /// </summary>
        /// <param name="value">Float27 constant whose encoded coefficient and exponent are emitted.</param>
        private void Literal(TernaryFloat value)
        {
            Set(36,value.Kind switch {
                FloatKind.PositiveInfinity=>H, FloatKind.NegativeInfinity=>-H,
                FloatKind.NaN=>0, _=>(int)value.Significand });
            Set(37,value.Kind==FloatKind.Finite?value.Exponent:Special);
        }

        /// <summary>
        /// Emit float comparison with explicit unordered, ordered and equality cases.
        /// </summary>
        /// <param name="predicate">Floating comparison predicate applied to the input register pairs; result in x36.</param>
        private void Compare(FloatPredicate predicate)
        {
            string unordered=Label(), less=Label(), greater=Label(), equal=Label(), done=Label();
            Set(40,Special);
            foreach(var (m,e) in new[]{(32,33),(34,35)})
            {
                string valid=Label(); Lt(e,40,valid); Eq(m,0,unordered); Mark(valid);
            }
            string neg=Label(), same=Label();
            Lt(32,0,neg); Lt(34,0,greater); Lt(33,35,less); Lt(35,33,greater); Go(same);
            Mark(neg); Lt(0,34,less); Eq(34,0,less); Lt(33,35,greater); Lt(35,33,less);
            Mark(same); Lt(32,34,less); Lt(34,32,greater); Go(equal);
            // Emit a comparison branch's Boolean result and jump to the merge label.
            void Result(string label,bool yes){Mark(label); Set(36,yes?1:0); Go(done);}
            Result(unordered,predicate is FloatPredicate.Unordered or FloatPredicate.NotEqual);
            Result(less,predicate is FloatPredicate.Ordered or FloatPredicate.NotEqual or FloatPredicate.Less or FloatPredicate.LessEqual);
            Result(greater,predicate is FloatPredicate.Ordered or FloatPredicate.NotEqual or FloatPredicate.Greater or FloatPredicate.GreaterEqual);
            Result(equal,predicate is FloatPredicate.Ordered or FloatPredicate.Equal or FloatPredicate.LessEqual or FloatPredicate.GreaterEqual);
            Mark(done);
        }

        /// <summary>
        /// Emit the selected Float27 classification predicate by testing exponent and
        /// significand fields.
        /// </summary>
        /// <param name="kind">Classification predicate applied to the operand's exponent and significand.</param>
        private void Classify(FloatClass kind)
        {
            string yes=Label(), no=Label(), done=Label();
            Set(40,Special);
            string special=Label();
            Eq(33,40,special);
            if(kind==FloatClass.Finite) Go(yes);
            Eq(32,0,kind==FloatClass.Zero?yes:no);
            Set(39,1); Magnitude(32); Set(41,L);
            Lt(32,41,kind==FloatClass.Subnormal?yes:no);
            Go(kind==FloatClass.Normal?yes:no);
            Mark(special); Eq(32,0,kind==FloatClass.NaN?yes:no);
            Go(kind==FloatClass.Infinity?yes:no);
            Mark(yes); Set(36,1); Go(done); Mark(no); Set(36,0); Mark(done);
        }

        /// <summary>
        /// Determine the TIR result type of an instruction supported by this emitter.
        /// </summary>
        /// <param name="op">Instruction defining an SSA result.</param>
        /// <returns>Declared TIR result type.</returns>
        private static TirType Result(TirInstruction op)=>op switch
        {
            CapacityAllocOp a=>a.ResultType, AllocOp a=>a.ResultType, CapacityOp a=>a.ResultType,
            LengthOp a=>a.ResultType, LoadOp a=>a.ResultType, PopOp a=>a.ResultType,
            BufferCopyOp a=>a.ResultType, BufferSnapshotOp a=>a.ResultType, PopManyOp a=>a.ResultType,
            BufferConcatOp a=>a.ResultType, BufferSliceOp a=>a.ResultType,
            ComplexOp a=>a.ResultType,
            FloatConstOp a=>a.ResultType, FloatSpecialOp a=>a.ResultType,
            FloatBinaryOp a=>a.ResultType, FloatCompareOp or FloatClassOp=>TirType.Bool,
            ConstOp a=>a.Value.Type, ConvertOp a=>a.ResultType, AddOp a=>a.ResultType, SubOp a=>a.ResultType,
            Cmp3Op=>TirType.Trit, Select3Op a=>a.ResultType,
            FloatConvertOp a when a.Conversion==FloatConversion.FromInteger=>a.ResultType,
            _=>throw new NotSupportedException($"REBEL6 Float27 does not support {op.GetType().Name}.")
        };

        /// <summary>
        /// Lower a scalar, float, complex or enabled memory instruction into assembly using
        /// the established stack and result conventions.
        /// </summary>
        /// <param name="op">Validated instruction to lower, including its checked arithmetic or memory operations.</param>
        private void Instruction(TirInstruction op)
        {
            switch(op)
            {
                case ComplexOp a:
                    // Complex helpers clobber the heap cursor registers.
                    if(arrays) SaveHeap(true);
                    ComplexInstruction(a);
                    if(arrays) SaveHeap(false);
                    break;
                case FloatConstOp a: Literal(FloatExecution.Constant(a).Float!); break;
                case FloatSpecialOp a: Literal(FloatExecution.Special(a).Float!); break;
                case FloatBinaryOp a: Read(32,a.Left); Read(34,a.Right); Binary(a); break;
                case FloatCompareOp a: Read(32,a.Left); Read(34,a.Right); Compare(a.Predicate); break;
                case FloatClassOp a: Read(32,a.Operand); Classify(a.Class); break;
                case FloatConvertOp a:
                    Read(36,a.Operand); Set(37,Min);
                    string end=Label(), loop=Label(), sign=Label();
                    Eq(36,0,end); Set(39,1); Magnitude(36); Set(37,17); Set(40,L-1);
                    Mark(loop); Lt(40,36,sign); Triple(36); Inc(37,-1); Go(loop);
                    Mark(sign); Lt(0,39,end); Neg(36); Mark(end); break;
                case ConstOp a: Set(36,(int)a.Value.Number); break;
                case ConvertOp a:
                    Read(36,a.Operand);
                    if(Index(a.ResultType)) break;
                    Set(40,(int)a.ResultType.MinValue); Lt(36,40,"overflow");
                    Set(40,(int)a.ResultType.MaxValue); Lt(40,36,"overflow");
                    break;
                case AddOp or SubOp or Cmp3Op:
                    var uses=ScalarRegisterAllocator.Uses(op).ToArray();
                    Read(32,uses[0]); Read(34,uses[1]);
                    if(op is Cmp3Op) Op("cmp.t x36, x32, x34");
                    else
                    {
                        if(op is AddOp) Add(36,32,34); else Sub(36,32,34);
                        if(Index(types[op.Dest!])) break;
                        Set(40,(int)types[op.Dest!].MinValue); Lt(36,40,"overflow");
                        Set(40,(int)types[op.Dest!].MaxValue); Lt(40,36,"overflow");
                    }
                    break;
                case Select3Op a:
                    Read(32,a.Condition);
                    string minus=Label(), zero=Label(), finish=Label();
                    Lt(32,0,minus); Eq(32,0,zero); Read(36,a.Positive); Go(finish);
                    Mark(minus); Read(36,a.Negative); Go(finish);
                    Mark(zero); Read(36,a.Zero); Mark(finish); break;
                default:
                    if(emitMemory==null) throw new NotSupportedException(op.GetType().Name);
                    text.Append(emitMemory(op));
                    if(op.Dest==null) return;
                    break;
            }
            string name=op.Dest!;
            for(int i=0;i<Size(types[name]);i+=4)
                Op($"sw.t sp, x{36+i/4}, {slots[name]+i}");
        }
        /// <summary>
        /// Save or restore dynamic heap cursor registers around helpers that reuse those
        /// registers.
        /// </summary>
        /// <param name="save">True to save the heap registers around arithmetic emission; false to restore them.</param>
        private void SaveHeap(bool save)
        {
            foreach(int r in new[]{60,61,62,66,67})
                if(save) Move(r+100,r); else Move(r,r+100);
        }

        /// <summary>
        /// Check and decrement the guest TIR execution budget.
        /// </summary>
        private void Step(){Eq(5,0,"limit"); Inc(5,-1);}
        /// <summary>
        /// Assign stack homes and block labels, emit entry setup, instructions, helper
        /// routines and final result/trap conventions.
        /// </summary>
        /// <param name="budget">Maximum executed TIR instructions.</param>
        /// <returns>Complete direct assembly with checked execution budget and return convention.</returns>
        internal string Generate(int budget)
        {
            foreach(var (name,b) in program.Blocks)
            {
                blocks.Add(name,Label());
                foreach(var p in b.Parameters) Define(p.Name,p.Type);
                foreach(var op in b.Instructions)
                    if(op.Dest is string dest) Define(dest,Result(op));
                    else if(!arrays) throw new NotSupportedException(op.GetType().Name);
            }
            if(frame>1024) throw new NotSupportedException("Float27 stack exceeds 1024 trytes.");
            int stack=frame;
            if(arrays)
            {
                emitMemory=NativeRebel6Backend.ArrayEmitter(program,types,slots);
                frame+=65536;
            }
            Op(".text"); Mark("_start"); Mark("main"); Inc(2,-frame);
            if(arrays)
            {
                Op($"addi.t x60, sp, {stack}"); Move(66,60); Op("addi.t x67, x60, 5120"); Set(62,10000);
            }
            Set(5,budget); Set(12,0); Set(13,0); Go(blocks[program.Entry]);
            foreach(var (name,b) in program.Blocks)
            {
                Mark(blocks[name]);
                foreach(var op in b.Instructions){Step(); Instruction(op);}
                Step();
                switch(b.Terminator)
                {
                    case Return r:
                        Read(36,r.Value); Move(11,36);
                        if(types[r.Value].IsFloat || types[r.Value].IsComplex) Move(13,37);
                        if(types[r.Value].IsComplex){Move(14,38); Move(15,39);}
                        Go("finish"); break;
                    case ReturnVoid: Set(11,0); Go("finish"); break;
                    case Branch br: Edge(br.Target); break;
                    case Switch3 s:
                        Read(32,s.Condition); string less=Label(), equal=Label();
                        Lt(32,0,less); Eq(32,0,equal); Edge(s.Greater);
                        Mark(less); Edge(s.Less); Mark(equal); Edge(s.Equal); break;
                    default: throw new NotSupportedException("Unsupported Float27 terminator.");
                }
            }
            Helpers();
            if(arrays)
                foreach(var (name,status) in new[]{("invalid_allocation_size",8),("memory_limit",9),("out_of_bounds",10)})
                {Mark(name); Set(12,status); Go("trap");}
            Mark("overflow"); Set(12,1); Go("trap"); Mark("limit"); Set(12,2);
            Mark("trap"); Set(11,0); Set(13,0);
            if(program.ReturnType.IsComplex){Set(14,0); Set(15,0);}
            Mark("finish"); Inc(2,frame); Move(10,12); Set(17,93); Op("ecall.t");
            string output=text.ToString();
            if(output.Count(c=>c=='\n')>8192) throw new NotSupportedException("Float27 exceeds 8192 assembly lines.");
            return output;
        }
    }
}
