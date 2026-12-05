using System.Numerics;
using System.Text;

namespace Triad.Tir;

/// <summary>A deliberately bounded RV32I input dialect for the thesis R2R translator.</summary>
public static class R2RBackend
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
        // ra is the simulator's return sentinel; tp is the TIR budget; gp is status;
        // a0 is the upstream test convention, a1 is our result. t3..t6 are scratch.
        private static readonly int[] Registers = [5,6,7,8,9,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27];
        private readonly Dictionary<string,string> registers = new(StringComparer.Ordinal);
        private readonly Dictionary<string,string> labels = new(StringComparer.Ordinal);
        private readonly StringBuilder text = new();
        private readonly Dictionary<string,TirType> types = new(StringComparer.Ordinal);
        private int Capacity => program.Blocks.Values.SelectMany(b=>b.Instructions).Any(op=>op is TritwiseOp) ? Registers.Length-2 : Registers.Length;
        private int serial;
        private string Fresh() => $"L{serial++}";
        private string R(string value) => registers[value];
        private void Line(string line) => text.AppendLine(line);
        private void Move(string to, string from) => Line($"addi {to}, {from}, 0");
        private void Li(string to, BigInteger value) => Line($"li {to}, {value.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        private void Jump(string label) => Line($"jal zero, {label}");
        private void Step()
        {
            Line("beq tp, zero, limit");
            Line("addi tp, tp, -1");
        }
        private static void Type(TirType type)
        {
            if (!type.IsScalar || type.Width > 12)
                throw new NotSupportedException($"R2R backend supports only bool, numerical trit and ti<1..12>, not {type}.");
        }
        private static TirType ResultType(TirInstruction op) => op switch
        {
            ConstOp c => c.Value.Type,
            AddOp a => a.ResultType, SubOp a => a.ResultType,
            NegOp a => a.ResultType, ConvertOp a => a.ResultType, EnumCheckOp a => a.ResultType,
            Cmp3Op => TirType.Trit,
            Select3Op a => a.ResultType,
            _ => TernaryScalarLowering.ResultType(op) ?? throw new NotSupportedException($"R2R backend does not support {op.GetType().Name}.")
        };
        private void Define(string name, TirType type)
        {
            Type(type);
            if (registers.Count == Capacity) throw new NotSupportedException($"R2R register capacity exceeded (SSA definitions plus branch-copy temporaries must fit {Capacity} registers).");
            types.Add(name,type);
            registers.Add(name, $"x{Registers[registers.Count]}");
        }
        private void Check(string register, TirType type)
        {
            Li("t3", type.MinValue);
            Line($"blt {register}, t3, overflow");
            Li("t3", type.MaxValue);
            Line($"blt t3, {register}, overflow");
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
            var scalar = new TernaryScalarLowering(false,Line,Fresh,R,name=>types[name]);
            if(program.ReturnType!=TirType.Void)Type(program.ReturnType);
            foreach (var (name, block) in program.Blocks)
            {
                labels.Add(name, Fresh());
                foreach (var p in block.Parameters) Define(p.Name, p.Type);
                foreach (var op in block.Instructions) Define(op.Dest!, ResultType(op));
            }
            if (registers.Count + program.Blocks.Values.Max(b => b.Parameters.Count) > Capacity)
                throw new NotSupportedException("R2R register capacity exceeded by simultaneous block-argument copies.");
            Line(".text"); Line(".globl main"); Line("main:");
            Li("tp", budget); Li("a0", 0); Li("gp", 0); Jump(labels[program.Entry]);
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
                        case AddOp a: Line($"add {d}, {R(a.Left)}, {R(a.Right)}"); Check(d,a.ResultType); break;
                        case SubOp a: Line($"sub {d}, {R(a.Left)}, {R(a.Right)}"); Check(d,a.ResultType); break;
                        case NegOp a: Line($"sub {d}, zero, {R(a.Operand)}"); Check(d,a.ResultType); break;
                        case ConvertOp a: Move(d,R(a.Operand)); Check(d,a.ResultType); break;
                        case EnumCheckOp a:
                            string verified=Fresh();
                            foreach(var value in a.AllowedValues){Li("t3",value);Line($"beq {R(a.Operand)}, t3, {verified}");}
                            Jump("invalid_enum");Line(verified+":");Move(d,R(a.Operand));break;
                        case Cmp3Op a:
                            Line($"slt t4, {R(a.Left)}, {R(a.Right)}");
                            Line($"slt t5, {R(a.Right)}, {R(a.Left)}");
                            Line($"sub {d}, t5, t4"); break;
                        case Select3Op a:
                            string negative=Fresh(), zero=Fresh(), done=Fresh();
                            Line($"blt {R(a.Condition)}, zero, {negative}");
                            Line($"beq {R(a.Condition)}, zero, {zero}");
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
                        Line($"blt {R(s.Condition)}, zero, {less}");
                        Line($"beq {R(s.Condition)}, zero, {equal}");
                        Edge(s.Greater); Line(less+":"); Edge(s.Less); Line(equal+":"); Edge(s.Equal); break;
                }
            }
            foreach(var (label,status) in new[]{("invalid_tolerance",3),("invalid_range",4),("digit_count",5),("digit_index",6),("division_by_zero",7),("invalid_enum",13)})
            {
                Line(label+":");Li("gp",status);Li("a1",0);Jump("finish");
            }
            Line("overflow:"); Li("gp",1); Li("a1",0); Jump("finish");
            Line("limit:"); Li("gp",2); Li("a1",0);
            Line("finish:"); Line("ecall"); Line("jalr zero, 0(ra)");
            // The old assembler narrows branch displacements to int16, and RV32I
            // branches have a 4 KiB span. Cap the entire expanded image conservatively.
            if (text.ToString().Split('\n').Length > 400)
                throw new NotSupportedException("R2R experiment is limited to 400 assembly lines (bounded branch reach).");
            return text.ToString();
        }
    }
}
