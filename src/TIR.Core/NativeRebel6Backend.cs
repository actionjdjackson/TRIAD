using System.Numerics;
using System.Text;

namespace Triad.Tir;

/// <summary>Direct emission for the pinned Workbench REBEL-6 ISA; assembly validation is not execution validation.</summary>
public static partial class NativeRebel6Backend
{
    /// <summary>
    /// Validate a TIR program before direct REBEL-6 assembly emission.
    /// </summary>
    /// <param name="program">TIR module to validate and lower.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions, from 1 through 1000000.</param>
    /// <returns>Direct REBEL-6 assembly for the supported parameterless subset.</returns>
    public static string Emit(TirProgram program, int maxInstructions = 100_000) =>
        Emit(TirValidator.Validate(program), maxInstructions);

    /// <summary>
    /// Emit the default parameterless direct REBEL-6 subset from validated TIR.
    /// </summary>
    /// <param name="validated">Validated TIR module with parameterless entry.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions, from 1 through 1000000.</param>
    /// <returns>Direct REBEL-6 assembly.</returns>
    public static string Emit(ValidatedProgram validated, int maxInstructions = 100_000)
        => EmitCore(validated, maxInstructions, false);

    /// <summary>Experimental register entry. Requires a loader that initializes a0..a3 and a4 (count) at main.</summary>
    /// <param name="validated">Validated module with supported typed entry parameters.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions, from 1 through 1000000.</param>
    /// <returns>Assembly using the experimental register-entry convention.</returns>
    public static string EmitRegisterEntry(ValidatedProgram validated, int maxInstructions = 100_000) =>
        EmitCore(validated, maxInstructions, true);

    /// <summary>
    /// Reject unsupported operations and enforce the bounded direct-assembly entry and
    /// instruction-budget constraints.
    /// </summary>
    /// <param name="validated">Validated TIR module.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions.</param>
    /// <param name="registerEntry">True to select the experimental register-entry convention.</param>
    /// <returns>Generated assembly for the selected mode.</returns>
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

    /// <summary>
    /// Tracks native assembly output, virtual homes, spill slots, scratch registers, branch
    /// labels and runtime conventions.
    /// </summary>
    /// <param name="program">TIR module to lower.</param>
    /// <param name="budget">Maximum executed TIR instructions.</param>
    /// <param name="registerEntry">Whether experimental register entry is enabled.</param>
    /// <param name="heap">Whether the moving dynamic heap is enabled.</param>
    private sealed partial class Emitter(TirProgram program, int budget, bool registerEntry, bool heap = false)
    {
        // t0 holds the TIR budget, a2 holds status, a1 holds the result.
        // a0/a7 are reserved for native exit semihosting; t3 is bounds scratch.
        private static readonly int[] Registers = [32,33,34,35,36,37,38,39,40,41,42,43,44,45,46,47,48,49,50,51,52];
        private Dictionary<string,string> registers = new(StringComparer.Ordinal);
        private readonly Dictionary<string,string> labels = new(StringComparer.Ordinal);
        private readonly StringBuilder text = new();
        private readonly Dictionary<string,TirType> types = new(StringComparer.Ordinal);
        private int serial;
        /// <summary>
        /// Allocate a distinct internal assembly label.
        /// </summary>
        /// <returns>Unique assembly label within this emission.</returns>
        private string Fresh() => $"L{serial++}";
        // X53/X54 belong to TernaryScalarLowering. Four input temporaries
        // cover select3, with a separate destination even for destructive lowerings.
        private readonly Dictionary<string,int> slots = new(StringComparer.Ordinal);
        private readonly Dictionary<string,string> inputs = new(StringComparer.Ordinal);
        /// <summary>
        /// Resolve a value to its prepared scratch register or assigned register/home.
        /// </summary>
        /// <param name="value">SSA operand name.</param>
        /// <returns>Prepared scratch register or assigned storage home.</returns>
        private string R(string value) => inputs.TryGetValue(value, out var temp) ? temp : registers[value];
        /// <summary>
        /// Load a spilled home into the designated temporary register or reuse a register
        /// home.
        /// </summary>
        /// <param name="home">Register or spill home.</param>
        /// <param name="temp">Scratch register for a spill reload.</param>
        /// <returns>Register containing the value after any necessary reload.</returns>
        private string Read(string home, string temp)
        {
            if (!slots.TryGetValue(home, out int offset)) return home;
            Line($"lw.t {temp}, sp, {offset}");
            return temp;
        }
        /// <summary>
        /// Copy between register and stack homes using the reserved scratch register when
        /// needed.
        /// </summary>
        /// <param name="to">Destination register or spill home.</param>
        /// <param name="from">Source register or spill home.</param>
        private void Copy(string to, string from)
        {
            if (to == from) return;
            var source = Read(from, "x55");
            if (slots.TryGetValue(to, out int offset)) Line($"sw.t sp, {source}, {offset}");
            else Move(to, source);
        }
        /// <summary>
        /// Materialize spilled instruction operands into scratch registers before lowering
        /// the instruction.
        /// </summary>
        /// <param name="op">Instruction whose operands must be available in registers; reload spilled operands into distinct scratch registers.</param>
        private void Prepare(TirInstruction op)
        {
            inputs.Clear();
            foreach (var value in ScalarRegisterAllocator.Uses(op))
            {
                var home = registers[value];
                if (!slots.ContainsKey(home) || inputs.ContainsKey(value)) continue;
                if (inputs.Count == 4) throw new NotSupportedException("Too many native spill operands.");
                inputs.Add(value, Read(home, $"x{55 + inputs.Count}"));
            }
        }
        /// <summary>
        /// Select the assigned destination register or the temporary result register used
        /// before a spill store.
        /// </summary>
        /// <param name="op">Instruction defining a result.</param>
        /// <returns>Assigned result register or temporary destination for a spilled result.</returns>
        private string Destination(TirInstruction op)
        {
            var dest = registers[op.Dest!];
            return slots.ContainsKey(dest) ? "x59" : dest;
        }
        /// <summary>
        /// Append an assembly line to the output.
        /// </summary>
        /// <param name="line">Assembly line to append.</param>
        private void Line(string line) => text.AppendLine(line);
        /// <summary>
        /// Emit a ternary register copy using addition of zero.
        /// </summary>
        /// <param name="to">Destination register.</param>
        /// <param name="from">Source register.</param>
        private void Move(string to, string from) => Line($"addi.t {to}, {from}, 0");
        /// <summary>
        /// Emit a ternary immediate load using invariant integer formatting.
        /// </summary>
        /// <param name="to">Destination register.</param>
        /// <param name="value">Exact integer immediate.</param>
        private void Li(string to, BigInteger value) => Line($"li.t {to}, {value.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        /// <summary>
        /// Emit an unconditional jump without retaining a return address.
        /// </summary>
        /// <param name="label">Destination assembly label.</param>
        private void Jump(string label) => Line($"jal.t zero, {label}");
        /// <summary>
        /// Emit a TIR instruction-budget test and decrement in the reserved budget register.
        /// </summary>
        private void Step()
        {
            Line("beq.t t0, zero, limit");
            Line("addi.t t0, t0, -1");
        }
        /// <summary>
        /// Enforce the direct native scalar width and type subset.
        /// </summary>
        /// <param name="type">TIR type to check for target compatibility.</param>
        private static void Type(TirType type)
        {
            if (!type.IsScalar || type.Width > 12)
                throw new NotSupportedException($"Native REBEL-6 backend supports only bool, numerical trit and ti<1..12>, not {type}.");
        }
        /// <summary>
        /// Obtain the result type of a supported native TIR operation for home allocation.
        /// </summary>
        /// <param name="op">Instruction defining an SSA value.</param>
        /// <returns>Declared result type.</returns>
        private static TirType ResultType(TirInstruction op) => op switch
        {
            BufferCopyOp copy => copy.ResultType,
            AllocOp a => a.ResultType, LengthOp a => a.ResultType, LoadOp a => a.ResultType,
            ConstOp c => c.Value.Type,
            AddOp a => a.ResultType, SubOp a => a.ResultType,
            NegOp a => a.ResultType, ConvertOp a => a.ResultType, EnumCheckOp a => a.ResultType,
            Cmp3Op => TirType.Trit,
            Select3Op a => a.ResultType,
            _ => TernaryScalarLowering.ResultType(op) ?? throw new NotSupportedException($"Native REBEL-6 backend does not support {op.GetType().Name}.")
        };
        /// <summary>
        /// Validate the scalar or buffer element representation and record its SSA type.
        /// </summary>
        /// <param name="name">SSA name to register.</param>
        /// <param name="type">TIR type of that value.</param>
        private void Define(string name, TirType type)
        {
            if (type.Kind == "buf") Type(type.ElementType!);
            else if (type != IndexType) Type(type);
            types.Add(name,type);

        }
        private static readonly TirType IndexType = TirType.Ti(40);

        // The source frontend uses ti<40> for loop indices. Every seed fits
        // ti<12>, including lengths (<= 6384). Each TIR step can add at most
        // one to the largest magnitude. With a million-step ceiling, even
        // cyclic block arguments stay within 1,265,720, well inside ti<24>.
        /// <summary>
        /// Validate restricted wide index values and range-loop uses before emitting the direct
        /// scalar subset.
        /// </summary>
        /// <param name="memory">Whether buffer memory operations are present.</param>
        private void ValidateIndices(bool memory)
        {
            if (!types.ContainsValue(IndexType)) return;
            if (!memory || registerEntry)
                throw new NotSupportedException("Native ti<40> indices require a standalone buffer program.");
            var ops = program.Blocks.Values.SelectMany(b => b.Instructions).ToList();
            var units = ops.OfType<ConstOp>().Where(c => BigInteger.Abs(c.Value.Number) == 1)
                .Select(c => c.Dest).ToHashSet(StringComparer.Ordinal);
            foreach (var op in ops)
            {
                bool wideResult = op.Dest is string dest && types[dest] == IndexType;
                if (!wideResult && !ScalarRegisterAllocator.Uses(op).Any(v => types[v] == IndexType)) continue;
                bool supported = op switch
                {
                    ConstOp c => BigInteger.Abs(c.Value.Number) <= TirType.Ti(12).MaxValue,
                    AddOp a => units.Contains(a.Right) || units.Contains(a.Left),
                    SubOp a => units.Contains(a.Right),
                    CapacityAllocOp or CapacityOp or ReserveOp or PopManyOp or BufferSliceOp when heap => true,
                    LengthOp or AllocOp or LoadOp or StoreOp or ConvertOp or Cmp3Op or Select3Op or NegOp => true,
                    _ => false
                };
                if (!supported)
                    throw new NotSupportedException($"Unbounded or unsupported native ti<40> index operation: {op.GetType().Name}.");
            }
        }
        /// <summary>
        /// Emit exact result-width checks, excluding index values already bounded by
        /// validation.
        /// </summary>
        /// <param name="register">Register containing a candidate result.</param>
        /// <param name="type">TIR type defining checked bounds, except verified wide indices.</param>
        private void Check(string register, TirType type)
        {
            if (type == IndexType) return; // Proven by ValidateIndices.
            Li("t3", type.MinValue);
            Line($"blt.t {register}, t3, overflow");
            Li("t3", type.MaxValue);
            Line($"blt.t t3, {register}, overflow");
        }
        // Each allocation has a one-word length header followed by zeroed words.
        // Snapshot count before writing d since the allocator may reuse its register.
        /// <summary>
        /// Reserve bump-allocated storage for a length-prefixed buffer, check cell and
        /// allocation budgets, and initialize its payload unless a copy will supply it.
        /// </summary>
        /// <param name="d">Register receiving the buffer address.</param>
        /// <param name="count">Register containing the element count.</param>
        /// <param name="copy">True to omit initial zero writes for a subsequent copy.</param>
        private void Allocate(string d, string count, bool copy = false)
        {
            string loop = Fresh(), done = Fresh();
            Move("x63", count);
            Line("blt.t x63, zero, invalid_allocation_size");
            Line("blt.t x61, x63, memory_limit");
            Line("beq.t x62, zero, memory_limit");
            Line("sub.t x61, x61, x63");
            Line("addi.t x62, x62, -1");
            Move(d, "x60");
            Line("sw.t x60, x63, 0");
            Line("addi.t x60, x60, 4");
            Line(loop + ":");
            Line($"beq.t x63, zero, {done}");
            if (copy)
            {
                Line("lw.t x65, x64, 4");
                Line("sw.t x60, x65, 0");
                Line("addi.t x64, x64, 4");
            }
            else Line("sw.t x60, zero, 0");
            Line("addi.t x60, x60, 4");
            Line("addi.t x63, x63, -1");
            Jump(loop);
            Line(done + ":");
        }
        /// <summary>
        /// Emit an array bounds check using the descriptor's logical length.
        /// </summary>
        /// <param name="buffer">Register containing the buffer base.</param>
        /// <param name="index">Register containing the index checked against the live length.</param>
        private void Index(string buffer, string index)
        {
            string valid = Fresh();
            Line($"blt.t {index}, zero, out_of_bounds");
            Line($"lw.t x63, {buffer}, 0");
            Line($"blt.t {index}, x63, {valid}");
            Jump("out_of_bounds");
            Line(valid + ":");
            Line($"add.t x63, {index}, {index}");
            Line("add.t x63, x63, x63");
            Line($"add.t x63, {buffer}, x63");
        }
        /// <summary>
        /// Resolve parallel block-parameter assignments with cycle handling before jumping to
        /// the target label.
        /// </summary>
        /// <param name="target">Target block and outgoing arguments, transferred with parallel-copy semantics.</param>
        private void Edge(BranchTarget target)
        {
            ParallelCopies.Emit(program.Blocks[target.Block].Parameters.Select((p,i)=>(registers[p.Name],registers[target.Arguments[i]])),"t5",Copy);
            Jump(labels[target.Block]);
        }
        /// <summary>
        /// Assign homes and emit the program's setup, instruction and CFG lowering, memory
        /// routines as required, and result/trap exits.
        /// </summary>
        /// <returns>Complete direct REBEL-6 assembly including the selected entry and trap paths.</returns>
        public string Emit()
        {
            var scalar = new TernaryScalarLowering(true,Line,Fresh,R,name=>types[name]);
            if(program.ReturnType!=TirType.Void && !(heap && program.ReturnType == IndexType))Type(program.ReturnType);
            bool memory = program.Blocks.Values.Any(b => b.Instructions.Any(
                op => op is CapacityAllocOp or AllocOp or LengthOp or StoreOp or LoadOp or BufferCopyOp));
            if (memory && registerEntry)
                throw new NotSupportedException("UnsupportedEntryTarget: REBEL6 buffers require standalone entry.");
            foreach (var (name, block) in program.Blocks)
            {
                labels.Add(name, Fresh());
                foreach (var p in block.Parameters) Define(p.Name, p.Type);
                foreach (var op in block.Instructions)
                    if (op.Dest is string dest) Define(dest, heap ? HeapType(op) : ResultType(op));
                    else if (!heap && op is not StoreOp) throw new NotSupportedException(op.GetType().Name);
            }
            ValidateIndices(memory);
            registers=ScalarRegisterAllocator.Allocate(program,types.Keys.ToList(),Registers,spill:true, before:heap ? RecordRoots : null);
            foreach (var home in registers.Values)
                if (home.StartsWith("spill", StringComparison.Ordinal))
                    slots.TryAdd(home, 4 * slots.Count);
            int frame = slots.Count * 4;
            if (frame > 1024) throw new NotSupportedException("Native spill frame exceeds 1024 trytes.");
            int spills = frame;
            if (memory) frame += 65536;
            Line(".text"); Line("_start:"); Line("main:");
            if (frame != 0) Line($"addi.t sp, sp, -{frame}");
            if (memory)
            {
                Line($"addi.t x60, sp, {spills}");
                Li("x61", 6384);
                Li("x62", 10000);
                if (heap) InitHeap();
            }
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
                    Prepare(op);
                    if (heap && HeapInstruction(op))
                    {
                        if (op.Dest is string dest) Copy(registers[dest], Destination(op));
                        inputs.Clear();
                        continue;
                    }
                    if (op is StoreOp store)
                    {
                        Index(R(store.Buffer), R(store.Index));
                        Line($"sw.t x63, {R(store.Value)}, 4");
                        inputs.Clear();
                        continue;
                    }
                    string d = Destination(op);
                    if (!scalar.Emit(op,d))
                    switch (op)
                    {
                        case BufferCopyOp copy:
                            // Source and result can share a register at the last use.
                            Move("x64", R(copy.Buffer));
                            Line("lw.t x65, x64, 0");
                            Allocate(d, "x65", copy: true);
                            break;
                        case AllocOp a: Allocate(d, R(a.Count)); break;
                        case LengthOp a:
                            Line($"lw.t {d}, {R(a.Buffer)}, 0");
                            Check(d, a.ResultType);
                            break;
                        case LoadOp a:
                            Index(R(a.Buffer), R(a.Index));
                            Line($"lw.t {d}, x63, 4");
                            break;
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
            if (memory)
            {
                foreach (var (label, status) in new[] { ("invalid_allocation_size", 8), ("memory_limit", 9), ("out_of_bounds", 10) })
                {
                    Line(label + ":"); Li("a2", status); Li("a1", 0); Jump("finish");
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
            if (text.ToString().Split('\n').Length > (heap ? 8192 : 400))
                throw new NotSupportedException(heap ? "R6C3 exceeds 8192 lines." : "Native REBEL-6 experiment is limited to 400 assembly lines (bounded branch reach).");
            return text.ToString();
        }
    }
}
