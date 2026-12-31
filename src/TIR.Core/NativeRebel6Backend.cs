using System.Numerics;
using System.Text;

namespace Triad.Tir;

/// <summary>Direct emission for the pinned Workbench REBEL-6 ISA; assembly validation is not execution validation.</summary>
public static class NativeRebel6Backend
{
    public static string Emit(TirProgram program, int maxInstructions = 100_000) =>
        Emit(TirValidator.Validate(program), maxInstructions);

    public static string Emit(ValidatedProgram validated, int maxInstructions = 100_000)
        => EmitCore(validated, maxInstructions, false);

    /// <summary>Experimental register entry. Requires a loader that initializes a0..a3 and a4 (count) at main.</summary>
    public static string EmitRegisterEntry(ValidatedProgram validated, int maxInstructions = 100_000) =>
        EmitCore(validated, maxInstructions, true);

    private static string EmitCore(ValidatedProgram validated, int maxInstructions, bool registerEntry)
    {
        ArgumentNullException.ThrowIfNull(validated);
        TirValidator.RejectAdaptivePush(validated);
        TirValidator.RejectBulkMutation(validated);
        if (validated.Program.Blocks.Values.Any(b => b.Instructions.Any(op => op is BufferSnapshotOp)))
            throw new NotSupportedException("mem.snapshot requires the interpreter, NativeAOT or managed expanded v5.");
        if (validated.Program.Blocks.Values.Any(b => b.Instructions.Any(op => op is BufferDeepCopyOp)))
            throw new NotSupportedException("mem.deepcopy requires the interpreter, NativeAOT or managed expanded v5.");
        if (validated.Program.Blocks.Values.Any(b => b.Instructions.Any(op => op is ReserveOp)))
            throw new NotSupportedException("mem.reserve requires the interpreter or expanded v5.");
        if (registerEntry) RegisterEntryAbi.Validate(validated, "REBEL6");
        else validated.RequireParameterlessEntry("REBEL6");
        if (maxInstructions is < 1 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(maxInstructions));
        return new Emitter(validated.Program, maxInstructions, registerEntry).Emit();
    }

    private sealed class Emitter(TirProgram program, int budget, bool registerEntry)
    {
        // t0 holds the TIR budget, a2 holds status, a1 holds the result.
        // a0/a7 are reserved for native exit semihosting; t3 is bounds scratch.
        private static readonly int[] Registers = [32,33,34,35,36,37,38,39,40,41,42,43,44,45,46,47,48,49,50,51,52];
        private Dictionary<string,string> registers = new(StringComparer.Ordinal);
        private readonly Dictionary<string,string> labels = new(StringComparer.Ordinal);
        private readonly StringBuilder text = new();
        private readonly Dictionary<string,TirType> types = new(StringComparer.Ordinal);
        private int serial;
        private string Fresh() => $"L{serial++}";
        // X53/X54 belong to TernaryScalarLowering. Four input temporaries
        // cover select3, with a separate destination even for destructive lowerings.
        private readonly Dictionary<string,int> slots = new(StringComparer.Ordinal);
        private readonly Dictionary<string,string> inputs = new(StringComparer.Ordinal);
        private string R(string value) => inputs.TryGetValue(value, out var temp) ? temp : registers[value];
        private string Read(string home, string temp)
        {
            if (!slots.TryGetValue(home, out int offset)) return home;
            Line($"lw.t {temp}, sp, {offset}");
            return temp;
        }
        private void Copy(string to, string from)
        {
            if (to == from) return;
            var source = Read(from, "x55");
            if (slots.TryGetValue(to, out int offset)) Line($"sw.t sp, {source}, {offset}");
            else Move(to, source);
        }
        private string Prepare(TirInstruction op)
        {
            inputs.Clear();
            foreach (var value in ScalarRegisterAllocator.Uses(op))
            {
                var home = registers[value];
                if (!slots.ContainsKey(home) || inputs.ContainsKey(value)) continue;
                if (inputs.Count == 4) throw new NotSupportedException("Too many native spill operands.");
                inputs.Add(value, Read(home, $"x{55 + inputs.Count}"));
            }
            var dest = registers[op.Dest!];
            return slots.ContainsKey(dest) ? "x59" : dest;
        }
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
            types.Add(name,type);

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
            ParallelCopies.Emit(program.Blocks[target.Block].Parameters.Select((p,i)=>(registers[p.Name],registers[target.Arguments[i]])),"t5",Copy);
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
            registers=ScalarRegisterAllocator.Allocate(program,types.Keys.ToList(),Registers,spill:true);
            foreach (var home in registers.Values)
                if (home.StartsWith("spill", StringComparison.Ordinal))
                    slots.TryAdd(home, 4 * slots.Count);
            int frame = slots.Count * 4;
            if (frame > 1024) throw new NotSupportedException("Native spill frame exceeds 1024 trytes.");
            Line(".text"); Line("_start:"); Line("main:");
            if (frame != 0) Line($"addi.t sp, sp, -{frame}");
            if (registerEntry)
            {
                var parameters = program.Blocks[program.Entry].Parameters;
                Li("t3", parameters.Count);
                string countOk = Fresh();
                Line($"beq.t a4, t3, {countOk}"); Jump("entry_count"); Line(countOk + ":");
                // Register homes are X32 and higher, disjoint from the incoming ABI bank.
                for (int i = 0; i < parameters.Count; i++)
                {
                    var p = parameters[i]; string source = $"a{i}";
                    Li("t3", p.Type.MinValue); Line($"blt.t {source}, t3, entry_range");
                    Li("t3", p.Type.MaxValue); Line($"blt.t t3, {source}, entry_range");
                    Copy(registers[p.Name], source);
                }
            }
            Li("t0", budget); Li("a0", 0); Li("a2", 0); Jump(labels[program.Entry]);
            foreach (var (name, block) in program.Blocks)
            {
                Line(labels[name]+":");
                foreach (var op in block.Instructions)
                {
                    Step();
                    string d = Prepare(op);
                    if (!scalar.Emit(op,d))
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
                    Copy(registers[op.Dest!], d);
                    inputs.Clear();
                }
                Step();
                switch(block.Terminator)
                {
                    case ReturnVoid: Li("a1",0); Jump("finish"); break;
                    case Return r: Copy("a1",registers[r.Value]); Jump("finish"); break;
                    case Branch b: Edge(b.Target); break;
                    case Switch3 s:
                        string less=Fresh(), equal=Fresh();
                        var condition = Read(registers[s.Condition], "x55");
                        Line($"blt.t {condition}, zero, {less}");
                        Line($"beq.t {condition}, zero, {equal}");
                        Edge(s.Greater); Line(less+":"); Edge(s.Less); Line(equal+":"); Edge(s.Equal); break;
                }
            }
            foreach(var (label,status) in new[]{("invalid_tolerance",3),("invalid_range",4),("digit_count",5),("digit_index",6),("division_by_zero",7),("invalid_enum",13)})
            {
                Line(label+":");Li("a2",status);Li("a1",0);Jump("finish");
            }
            if (registerEntry)
            {
                Line("entry_count:"); Li("a2", RegisterEntryAbi.ArgumentCountStatus); Li("a1", 0); Jump("finish");
                Line("entry_range:"); Li("a2", RegisterEntryAbi.ArgumentRangeStatus); Li("a1", 0); Jump("finish");
            }
            Line("overflow:"); Li("a2",1); Li("a1",0); Jump("finish");
            Line("limit:"); Li("a2",2); Li("a1",0);
            Line("finish:");
            if (frame != 0) Line($"addi.t sp, sp, {frame}");
            Move("a0", "a2"); Li("a7",93); Line("ecall.t");
            // Keep the first native subset small and well within 12-trit branch reach.
            // Every emitted instruction occupies one native instruction slot.
            if (text.ToString().Split('\n').Length > 400)
                throw new NotSupportedException("Native REBEL-6 experiment is limited to 400 assembly lines (bounded branch reach).");
            return text.ToString();
        }
    }
}
