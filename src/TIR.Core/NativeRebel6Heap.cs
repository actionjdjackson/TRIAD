namespace Triad.Tir;

/// <summary>
/// Adds opt-in dynamic-array allocation and collection to the direct REBEL-6 backend.
/// </summary>
public static partial class NativeRebel6Backend
{
    /// <summary>
    /// Emit the bounded parameterless dynamic-memory variant of the direct native backend.
    /// </summary>
    /// <param name="validated">Validated module with parameterless entry.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions, from 1 through 1000000.</param>
    /// <returns>Direct REBEL-6 assembly with guest-managed dynamic storage.</returns>
    public static string EmitDynamic(ValidatedProgram validated, int maxInstructions = 100_000)
    {
        ArgumentNullException.ThrowIfNull(validated);
        validated.RequireParameterlessEntry("REBEL6");
        if (maxInstructions is < 1 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(maxInstructions));
        return new Emitter(validated.Program, maxInstructions, false, true).Emit();
    }

    /// <summary>
    /// Maintains the dynamic heap's stable descriptor and moving payload conventions, and
    /// emits its guest allocation and mutation routines.
    /// </summary>
    private sealed partial class Emitter
    {
        // A descriptor never moves. Its five words hold length, capacity, policy,
        // payload address and mark. Only the scalar payload moves between banks.
        private const int Table = 5120, Bank = 6384 * 4;
        private readonly Dictionary<TirInstruction,string[]> roots = new(ReferenceEqualityComparer.Instance);
        /// <summary>
        /// Record the live buffer roots at an instruction for use by the emitted collector.
        /// </summary>
        /// <param name="op">Allocation or growth instruction identifying the collection site.</param>
        /// <param name="live">SSA names live at that site, filtered to buffers.</param>
        private void RecordRoots(TirInstruction op, IEnumerable<string> live) =>
            roots[op] = live.Where(n => types[n].Kind == "buf").Order(StringComparer.Ordinal).ToArray();

        /// <summary>
        /// Determine the result type of a dynamic heap instruction.
        /// </summary>
        /// <param name="op">Dynamic heap instruction defining a result.</param>
        /// <returns>Declared result type, including capacity and buffer operations.</returns>
        private static TirType HeapType(TirInstruction op) => op switch
        {
            CapacityAllocOp a => a.ResultType, CapacityOp a => a.ResultType,
            PopOp a => a.ResultType, PopManyOp a => a.ResultType,
            BufferSnapshotOp a => a.ResultType, BufferConcatOp a => a.ResultType,
            BufferSliceOp a => a.ResultType, _ => ResultType(op)
        };

        /// <summary>
        /// Initialize the descriptor high-water position and current payload bank base.
        /// </summary>
        private void InitHeap()
        {
            Move("x66","x60"); // descriptor high water
            Line($"addi.t x67, x60, {Table}"); // current bank
        }

        /// <summary>
        /// Emit word-offset address computation using the target's four-address stride,
        /// scaling by the element width when appropriate.
        /// </summary>
        /// <param name="dest">Destination address register.</param>
        /// <param name="pointer">Register containing the payload base.</param>
        /// <param name="index">Register containing the index or word offset.</param>
        /// <param name="words">True if the offset is already measured in words rather than elements.</param>
        private void Address(string dest, string pointer, string index, bool words=false)
        {
            Line($"add.t {dest}, {index}, {index}");
            Line($"add.t {dest}, {dest}, {dest}");
            if(!words) Scale(dest);
            Line($"add.t {dest}, {pointer}, {dest}");
        }

        // x76..79 are private to this loop. Source and target may be adjacent.
        /// <summary>
        /// Emit forward payload copying or initialization of default elements using the current
        /// element width.
        /// </summary>
        /// <param name="target">Destination address register.</param>
        /// <param name="source">Source address register, or null to write default values.</param>
        /// <param name="count">Register containing the element or word count.</param>
        /// <param name="words">True for a word-count copy rather than element-count copy.</param>
        private void Transfer(string target, string? source, string count, bool words=false)
        {
            string loop=Fresh(), done=Fresh();
            Move("x76",target);
            if (source != null) Move("x77",source);
            Move("x78",count);
            if(!words && source!=null) Scale("x78");
            if(source==null && width>1) Li("x79",-9841);
            Line(loop+":");
            Line($"beq.t x78, zero, {done}");
            if (source != null)
            {
                Line("lw.t x79, x77, 0");
                Line("addi.t x77, x77, 4");
            }
            if(source!=null) Line("sw.t x76, x79, 0");
            else for(int i=0;i<width;i++)
                Line($"sw.t x76, {(i%2==0?"zero":"x79")}, {4*i}");
            Line($"addi.t x76, x76, {(source==null?4*width:4)}");
            Line("addi.t x78, x78, -1");
            Jump(loop);
            Line(done+":");
        }

        // At an allocation or growth site, mark each live SSA buffer home,
        // including spilled inputs and outgoing block arguments. Multiple aliases
        // set one mark. Scan only descriptors initialized on this execution path.
        /// <summary>
        /// Emit a collection that marks live descriptors, copies retained payloads to the
        /// alternate bank, and records available descriptor and payload space.
        /// </summary>
        /// <param name="op">Allocation or growth instruction identifying its live roots.</param>
        private void Collect(TirInstruction op)
        {
            Li("x70",1);
            foreach (string name in roots[op])
            {
                if(multiword) Li("x70",Words(types[name].ElementType!));
                string home=Read(registers[name],"x71");
                Line($"sw.t {home}, x70, 16");
            }
            string ready=Fresh(), loop=Fresh(), dead=Fresh(), next=Fresh(), done=Fresh();
            Line($"addi.t x68, x60, {Table}");
            Line($"blt.t x68, x67, {ready}");
            Line($"addi.t x68, x68, {Bank}");
            Line(ready+":");
            Move("x67","x68"); // x68 advances through the new bank
            Move("x69","x66"); // free descriptor, or one past last
            Move("x70","x60");
            Li("x61",6384);
            Line(loop+":");
            Line($"beq.t x70, x66, {done}");
            Line("lw.t x71, x70, 16");
            Line($"beq.t x71, zero, {dead}");
            if(multiword) Move("x74","x71");
            Line("sw.t x70, zero, 16");
            Line("lw.t x71, x70, 12");
            Line("lw.t x72, x70, 0");
            ScaleLive(); Transfer("x68","x71","x72",words:true);
            Line("sw.t x70, x68, 12");
            Line("lw.t x72, x70, 4");
            ScaleLive(); Line("sub.t x61, x61, x72");
            Address("x73","x68","x72",words:true);
            Move("x68","x73");
            Jump(next);
            Line(dead+":");
            Move("x69","x70");
            Line(next+":");
            Line("addi.t x70, x70, 20");
            Jump(loop);
            Line(done+":");
        }

        // x80 length, x81 capacity, x82 policy (0 growing, 1 capped, 2 fixed).
        // x69 and x68 identify the new descriptor and payload until publication.
        /// <summary>
        /// Check requested length, capacity and allocation budget, collect, then allocate and
        /// initialize the stable descriptor from x80 through x82.
        /// </summary>
        /// <param name="op">Instruction identifying the new allocation and its collection roots.</param>
        private void NewBuffer(TirInstruction op)
        {
            Line("blt.t x80, zero, invalid_allocation_size");
            Line("blt.t x81, x80, invalid_allocation_size");
            Line("beq.t x62, zero, memory_limit");
            Collect(op);
            if(width>1){Move("x92","x81"); Scale("x92"); Line("blt.t x61, x92, memory_limit");}
            else Line("blt.t x61, x81, memory_limit");
            Line($"addi.t x70, x60, {Table}");
            Line("beq.t x69, x70, memory_limit");
            string reused=Fresh();
            Line($"blt.t x69, x66, {reused}");
            Line("addi.t x66, x66, 20");
            Line(reused+":");
            Line("addi.t x62, x62, -1");
            Line("sw.t x69, x80, 0");
            Line("sw.t x69, x81, 4");
            Line("sw.t x69, x82, 8");
            Line("sw.t x69, x68, 12");
            Line("sw.t x69, zero, 16");
        }

        // x83 receiver, x84 required length or exact reserve minimum.
        /// <summary>
        /// Ensure the receiver in x83 has capacity for the request in x84, preserving its
        /// descriptor and enforcing fixed/capped policy.
        /// </summary>
        /// <param name="op">Growth or reserve instruction used to identify roots and exact reserve behavior.</param>
        /// <param name="policy">Growth strategy; minus one selects adaptive fallback, zero forbids growth, positive values select a factor or the half-growth case.</param>
        private void Ensure(TirInstruction op, int policy)
        {
            string done=Fresh(), fit=Fresh();
            Line("lw.t x85, x83, 4");
            Line($"blt.t x84, x85, {done}");
            Line($"beq.t x84, x85, {done}");
            Line("lw.t x86, x83, 8");
            Line("blt.t zero, x86, out_of_bounds");
            if (policy == 0) Jump("out_of_bounds");
            else
            {
                Collect(op);
                if(width>1){Move("x92","x84"); Scale("x92"); Line("blt.t x61, x92, memory_limit");}
                else Line("blt.t x61, x84, memory_limit");
                Move("x86","x84");
                if (op is not ReserveOp)
                {
                    foreach (int factor in policy == -1 ? new[] { 3, 2, 1 } : new[] { policy })
                    {
                        if (factor == 1)
                        {
                            // ceil(old/2) using only the verified instruction subset.
                            string loop=Fresh(), end=Fresh();
                            Move("x86","x85"); Move("x87","x85");
                            Line(loop+":");
                            Line($"blt.t x87, zero, {end}");
                            Line($"beq.t x87, zero, {end}");
                            Line("addi.t x86, x86, 1");
                            Line("addi.t x87, x87, -2");
                            Jump(loop);
                            Line(end+":");
                        }
                        else
                        {
                            Line("add.t x86, x85, x85");
                            if (factor == 3) Line("add.t x86, x86, x85");
                        }
                        string enough=Fresh();
                        Line($"blt.t x84, x86, {enough}");
                        Move("x86","x84");
                        Line(enough+":");
                        if(width>1){Move("x92","x86"); Scale("x92");}
                        string cost=width>1?"x92":"x86";
                        Line($"blt.t {cost}, x61, {fit}");
                        Line($"beq.t {cost}, x61, {fit}");
                    }
                    Jump("memory_limit");
                }
                Line(fit+":");
                Line("lw.t x87, x83, 12");
                Line("lw.t x88, x83, 0");
                Transfer("x68","x87","x88");
                Line("sw.t x83, x68, 12");
                Line("sw.t x83, x86, 4");
            }
            Line(done+":");
        }

        /// <summary>
        /// Emit an index range check against a dynamic descriptor's length, branching to the
        /// shared bounds trap.
        /// </summary>
        /// <param name="buffer">Register containing the buffer descriptor address.</param>
        /// <param name="index">Register containing the index checked against the descriptor's length; x72 receives the payload address.</param>
        private void Range(string buffer, string index)
        {
            string ok=Fresh();
            Line($"blt.t {index}, zero, out_of_bounds");
            Line($"lw.t x70, {buffer}, 0");
            Line($"blt.t {index}, x70, {ok}");
            Jump("out_of_bounds");
            Line(ok+":");
            Line($"lw.t x71, {buffer}, 12");
            Address("x72","x71",index);
        }

        /// <summary>
        /// Lower a supported dynamic buffer instruction into guest allocation, copying,
        /// resizing or element access code, reporting whether it was handled.
        /// </summary>
        /// <param name="op">Candidate TIR instruction.</param>
        /// <returns>True if the dynamic heap lowering emitted the instruction; otherwise false.</returns>
        private bool HeapInstruction(TirInstruction op)
        {
            string d=op.Dest == null ? "" : multiword ? "x36" : Destination(op);
            switch (op)
            {
                case AllocOp a:
                    Move("x80",R(a.Count)); Move("x81","x80"); Li("x82",0);
                    NewBuffer(op); Transfer("x68",null,"x80"); break;
                case CapacityAllocOp a:
                    Move("x80",R(a.Length)); Move("x81",R(a.Capacity));
                    Li("x82",a.FixedLength ? 2 : a.FixedCapacity ? 1 : 0);
                    Line("blt.t x80, zero, invalid_allocation_size");
                    Line("blt.t x81, x80, invalid_allocation_size");
                    if (a.FixedLength) Move("x80","x81");
                    NewBuffer(op); Transfer("x68",null,"x80"); break;
                case BufferCopyOp or BufferSnapshotOp:
                    string src=R(op is BufferCopyOp c ? c.Buffer : ((BufferSnapshotOp)op).Buffer);
                    Line($"lw.t x80, {src}, 0"); Line($"lw.t x81, {src}, 4"); Line($"lw.t x82, {src}, 8");
                    NewBuffer(op);
                    Line($"lw.t x83, {src}, 12");
                    Transfer("x68","x83","x80"); break;
                case CapacityOp a:
                    Line($"lw.t {d}, {R(a.Buffer)}, 4"); Check(d,multiword ? types[a.Dest!] : a.ResultType); return true;
                case StoreOp a:
                    Range(R(a.Buffer),R(a.Index)); StoreElement("x72",R(a.Value)); return true;
                case LoadOp a:
                    Range(R(a.Buffer),R(a.Index)); LoadElement(d); return true;
                case ReserveOp a:
                    Move("x83",R(a.Buffer)); Move("x84",R(a.Minimum));
                    Line("blt.t x84, zero, invalid_allocation_size");
                    Ensure(op,-1); return true;
                case PushAdaptiveOp or PushInPlaceOp or PushManyOp:
                    var operands=ScalarRegisterAllocator.Uses(op).ToArray();
                    Move("x83",R(operands[0])); Move("x89",R(operands[1]));
                    Line("lw.t x90, x83, 0");
                    if (op is PushManyOp) Line("lw.t x91, x89, 0");
                    else Li("x91",1);
                    Line("add.t x84, x90, x91");
                    Ensure(op,op is PushManyOp many ? many.Policy : op is PushInPlaceOp ? 0 : -1);
                    Line("lw.t x70, x83, 12");
                    Address("x71","x70","x90");
                    if (op is PushManyOp)
                    {
                        Line("lw.t x72, x89, 12");
                        Transfer("x71","x72","x91");
                    }
                    else StoreElement("x71",width>1 ? R(operands[1]) : "x89");
                    Line("sw.t x83, x84, 0"); return true;
                case PopOp a:
                    Move("x83",R(a.Buffer));
                    Line("lw.t x70, x83, 8"); Li("x71",2);
                    Line("beq.t x70, x71, out_of_bounds");
                    Line("lw.t x70, x83, 0"); Line("beq.t x70, zero, out_of_bounds");
                    Line("addi.t x70, x70, -1"); Line("lw.t x71, x83, 12");
                    Address("x72","x71","x70");
                    LoadElement(d); Line("sw.t x83, x70, 0"); return true;
                case BufferSliceOp or PopManyOp:
                    if (op is BufferSliceOp slice)
                    {
                        Move("x83",R(slice.Buffer)); Move("x80",R(slice.Count)); Move("x84",R(slice.Start));
                    }
                    else
                    {
                        var pop=(PopManyOp)op;
                        Move("x83",R(pop.Buffer)); Move("x80",R(pop.Count));
                        string empty=Fresh();
                        Line($"beq.t x80, zero, {empty}");
                        Line("lw.t x70, x83, 8"); Li("x71",2);
                        Line("beq.t x70, x71, out_of_bounds");
                        Line(empty+":");
                        Line("lw.t x84, x83, 0"); Line("sub.t x84, x84, x80");
                    }
                    Line("blt.t x84, zero, out_of_bounds"); Line("blt.t x80, zero, out_of_bounds");
                    Line("lw.t x70, x83, 0"); Line("add.t x71, x84, x80");
                    Line("blt.t x70, x71, out_of_bounds");
                    Move("x81","x80"); Li("x82",0); NewBuffer(op);
                    Line("lw.t x70, x83, 12"); Address("x71","x70","x84");
                    Transfer("x68","x71","x80");
                    if (op is PopManyOp) Line("sw.t x83, x84, 0");
                    break;
                case BufferConcatOp a:
                    Line($"lw.t x83, {R(a.Left)}, 0"); Line($"lw.t x84, {R(a.Right)}, 0");
                    Line("add.t x80, x83, x84"); Move("x81","x80"); Li("x82",0);
                    NewBuffer(op);
                    Line($"lw.t x70, {R(a.Left)}, 12"); Transfer("x68","x70","x83");
                    Line($"lw.t x70, {R(a.Right)}, 12"); Address("x71","x68","x83");
                    Transfer("x71","x70","x84"); break;
                default: return false;
            }
            Move(d,"x69");
            return true;
        }
    }
}
