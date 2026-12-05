using System.Numerics;
using System.Text;

namespace Triad.Tir;

/// <summary>Direct emission for the pinned Workbench REBEL-6 ISA; assembly validation is not execution validation.</summary>
public static class NativeRebel6Backend
{
    public static string Emit(TirProgram program, int maxInstructions = 100_000) =>
        Emit(TirValidator.Validate(program), maxInstructions);

    public static string Emit(ValidatedProgram validated, int maxInstructions = 100_000)
    {
        ArgumentNullException.ThrowIfNull(validated);
        if (maxInstructions is < 1 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(maxInstructions));
        return new Emitter(validated.Program, maxInstructions).Emit();
    }

    private sealed class Emitter(TirProgram program, int budget)
    {
        // t0 holds the TIR budget, a2 holds status, a1 holds the result.
        // a0/a7 are reserved for native exit semihosting; t3 is bounds scratch.
        private static readonly int[] Registers = [32,33,34,35,36,37,38,39,40,41,42,43,44,45,46,47,48,49,50,51,52];
        private readonly Dictionary<string,string> registers = new(StringComparer.Ordinal);
        private readonly Dictionary<string,string> labels = new(StringComparer.Ordinal);
        private readonly StringBuilder text = new();
        private readonly Dictionary<string,TirType> types = new(StringComparer.Ordinal);
        private int Capacity => Registers.Length;
        private int serial;
        private string Fresh() => $"L{serial++}";
        private string R(string value) => registers[value];
        private void Line(string line) => text.AppendLine(line);
        private void Move(string to, string from) => Line($"addi.t {to}, {from}, 0");
        private void Li(string to, BigInteger value) => Line($"li.t {to}, {value.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        private void Jump(string label) => Line($"jal.t zero, {label}");
        private void Step()
        {
            Line("beq.t t0, zero, limit");
            Line("addi.t t0, t0, -1");
        }
        private static void Type(TirType type)
        {
            if (!type.IsScalar || type.Width > 12)
                throw new NotSupportedException($"Native REBEL-6 backend supports only bool, numerical trit and ti<1..12>, not {type}.");
        }
        private static TirType ResultType(TirInstruction op) => op switch
        {
            ConstOp c => c.Value.Type,
            AddOp a => a.ResultType, SubOp a => a.ResultType,
            NegOp a => a.ResultType, ConvertOp a => a.ResultType, EnumCheckOp a => a.ResultType,
            Cmp3Op => TirType.Trit,
            Select3Op a => a.ResultType,
            _ => TernaryScalarLowering.ResultType(op) ?? throw new NotSupportedException($"Native REBEL-6 backend does not support {op.GetType().Name}.")
        };
        private void Define(string name, TirType type)
        {
            Type(type);
            if (registers.Count == Capacity) throw new NotSupportedException("Native REBEL-6 register capacity exceeded (SSA definitions plus branch-copy temporaries must fit 21 registers).");
            types.Add(name,type);
            registers.Add(name, $"x{Registers[registers.Count]}");
        }
        private void Check(string register, TirType type)
        {
            Li("t3", type.MinValue);
            Line($"blt.t {register}, t3, overflow");
            Li("t3", type.MaxValue);
            Line($"blt.t t3, {register}, overflow");
        }
        private void Edge(BranchTarget target)
        {
            // Capture every source before replacing any destination (including swaps).
            int start = registers.Count;
            for (int i=0; i<target.Arguments.Count; i++) Move($"x{Registers[start+i]}", R(target.Arguments[i]));
            for (int i=0; i<target.Arguments.Count; i++) Move(R(program.Blocks[target.Block].Parameters[i].Name), $"x{Registers[start+i]}");
            Jump(labels[target.Block]);
        }
        public string Emit()
        {
            var scalar = new TernaryScalarLowering(true,Line,Fresh,R,name=>types[name]);
            if(program.ReturnType!=TirType.Void)Type(program.ReturnType);
            foreach (var (name, block) in program.Blocks)
            {
                labels.Add(name, Fresh());
                foreach (var p in block.Parameters) Define(p.Name, p.Type);
                foreach (var op in block.Instructions) Define(op.Dest!, ResultType(op));
            }
            if (registers.Count + program.Blocks.Values.Max(b => b.Parameters.Count) > Capacity)
                throw new NotSupportedException("Native REBEL-6 register capacity exceeded by simultaneous block-argument copies.");
            Line(".text"); Line("_start:"); Line("main:");
            Li("t0", budget); Li("a0", 0); Li("a2", 0); Jump(labels[program.Entry]);
            foreach (var (name, block) in program.Blocks)
            {
                Line(labels[name]+":");
                foreach (var op in block.Instructions)
                {
                    Step();
                    string d = R(op.Dest!);
                    if(scalar.Emit(op,d))continue;
                    switch (op)
                    {
                        case ConstOp c: Li(d, c.Value.Number); break;
                        case AddOp a: Line($"add.t {d}, {R(a.Left)}, {R(a.Right)}"); Check(d,a.ResultType); break;
                        case SubOp a: Line($"sub.t {d}, {R(a.Left)}, {R(a.Right)}"); Check(d,a.ResultType); break;
                        case NegOp a: Line($"sti.t {d}, {R(a.Operand)}"); Check(d,a.ResultType); break;
                        case ConvertOp a: Move(d,R(a.Operand)); Check(d,a.ResultType); break;
                        case EnumCheckOp a:
                            string verified=Fresh();
                            foreach(var value in a.AllowedValues){Li("t3",value);Line($"beq.t {R(a.Operand)}, t3, {verified}");}
                            Jump("invalid_enum");Line(verified+":");Move(d,R(a.Operand));break;
                        case Cmp3Op a:
                            Line($"cmp.t {d}, {R(a.Left)}, {R(a.Right)}"); break;
                        case Select3Op a:
                            string negative=Fresh(), zero=Fresh(), done=Fresh();
                            Line($"blt.t {R(a.Condition)}, zero, {negative}");
                            Line($"beq.t {R(a.Condition)}, zero, {zero}");
                            Move(d,R(a.Positive)); Jump(done);
                            Line(negative+":"); Move(d,R(a.Negative)); Jump(done);
                            Line(zero+":"); Move(d,R(a.Zero)); Line(done+":"); break;
                    }
                }
                Step();
                switch(block.Terminator)
                {
                    case ReturnVoid: Li("a1",0); Jump("finish"); break;
                    case Return r: Move("a1",R(r.Value)); Jump("finish"); break;
                    case Branch b: Edge(b.Target); break;
                    case Switch3 s:
                        string less=Fresh(), equal=Fresh();
                        Line($"blt.t {R(s.Condition)}, zero, {less}");
                        Line($"beq.t {R(s.Condition)}, zero, {equal}");
                        Edge(s.Greater); Line(less+":"); Edge(s.Less); Line(equal+":"); Edge(s.Equal); break;
                }
            }
            foreach(var (label,status) in new[]{("invalid_tolerance",3),("invalid_range",4),("digit_count",5),("digit_index",6),("division_by_zero",7),("invalid_enum",13)})
            {
                Line(label+":");Li("a2",status);Li("a1",0);Jump("finish");
            }
            Line("overflow:"); Li("a2",1); Li("a1",0); Jump("finish");
            Line("limit:"); Li("a2",2); Li("a1",0);
            Line("finish:"); Move("a0", "a2"); Li("a7",93); Line("ecall.t");
            // Keep the first native subset small and well within 12-trit branch reach.
            // Every emitted instruction occupies one native instruction slot.
            if (text.ToString().Split('\n').Length > 400)
                throw new NotSupportedException("Native REBEL-6 experiment is limited to 400 assembly lines (bounded branch reach).");
            return text.ToString();
        }
    }
}
