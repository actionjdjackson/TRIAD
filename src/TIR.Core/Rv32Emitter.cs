using System.Globalization;
using System.Numerics;
using System.Text;
namespace Triad.Tir;

/// <summary>
/// Lowers a bounded TIR subset to the RV32I assembly dialect used by compatibility and R2R
/// experiments.
/// </summary>
internal static class Rv32Emitter
{
    private const int SpillBytes=2032;
    private const int BufferControlOffset=2032;
    private const int BufferArenaOffset=2048;
    private const int BufferArenaBytes=65_536;
    private const int ReservedFrameBytes=BufferArenaOffset+BufferArenaBytes;
    private const int BufferArenaWords=BufferArenaBytes/4;

    /// <summary>
    /// Validate target capabilities and entry convention, allocate scalar and paired homes,
    /// and emit the budgeted RV32I program and runtime support.
    /// </summary>
    /// <param name="validated">Validated TIR admitted by the RV32I capability check.</param>
    /// <param name="maxInstructions">Positive guest instruction/terminator limit.</param>
    /// <param name="oracle">Optional compatibility oracle artifact; ordinary emission does not execute it.</param>
    /// <param name="maxCells">Cumulative guest cell limit bounded by runtime storage.</param>
    /// <param name="maxAllocations">Cumulative allocation count limit.</param>
    /// <param name="registerEntry">True to use the experimental scalar TABI entry convention instead of parameterless wrapper.</param>
    /// <returns>Complete RV32I assembly with guest checks and runtime support.</returns>
    internal static string Emit(ValidatedProgram validated,int maxInstructions,Rebel6CompatArtifact? oracle=null,
        long maxCells=6_384,long maxAllocations=10_000,bool registerEntry=false)
    {
        ArgumentNullException.ThrowIfNull(validated);
        if(registerEntry) RegisterEntryAbi.Validate(validated,"R2R/RV32I");
        else validated.RequireParameterlessEntry("RV32I");
        if(maxInstructions is <1 or >1_000_000)throw new ArgumentOutOfRangeException(nameof(maxInstructions));
        var program=validated.Program;
        TirValidator.RejectAdaptivePush(validated);
        TirValidator.RejectBulkMutation(validated);
        if (validated.Program.Blocks.Values.Any(b => b.Instructions.Any(op => op is BufferSnapshotOp)))
            throw new NotSupportedException("mem.snapshot requires the interpreter, NativeAOT or managed expanded v5.");
        if (validated.Program.Blocks.Values.Any(b => b.Instructions.Any(op => op is BufferDeepCopyOp)))
            throw new NotSupportedException("mem.deepcopy requires the interpreter, NativeAOT or managed expanded v5.");
        if (validated.Program.Blocks.Values.Any(b => b.Instructions.Any(op => op is ReserveOp)))
            throw new NotSupportedException("mem.reserve requires the interpreter or expanded v5.");
        bool hasMemory=program.Blocks.Values.SelectMany(block=>block.Instructions)
            .Any(instruction=>instruction is AllocOp or LengthOp or LoadOp or StoreOp or BufferCopyOp or BufferConcatOp or BufferSliceOp);
        if(registerEntry && hasMemory)
            throw new NotSupportedException("UnsupportedEntryTarget: experimental R2R register entry does not yet support buffer operations.");
        ArgumentOutOfRangeException.ThrowIfNegative(maxCells);
        ArgumentOutOfRangeException.ThrowIfNegative(maxAllocations);
        if(maxAllocations>BufferArenaWords)
            throw new ArgumentOutOfRangeException(nameof(maxAllocations),"RV32I memory budgets require maxCells + maxAllocations <= 16,384.");
        if(maxCells>BufferArenaWords-maxAllocations)
            throw new ArgumentOutOfRangeException(nameof(maxCells),"RV32I memory budgets require maxCells + maxAllocations <= 16,384.");
        // Validate supported scalar and buffer types, reserving wider values for the
        // documented paired-word use cases.
        void Type(TirType type)
        {
            if(type.Kind=="buf")
            {
                TirType? element=type.ElementType;
                if(element==TirType.Bool||element==TirType.Trit||element is {Kind:"ti",Width:>=1 and <=19})
                    return;
                throw new NotSupportedException($"RV32I buffers support bool, trit, and ti<1..19> elements, not {type}.");
            }
            if(!type.IsScalar || type.Kind=="ti"&&type.Width>40)
                throw new NotSupportedException($"RV32I supports bool, trit and ti<1..40> scalar values, not {type}.");
        }
        if(program.ReturnType!=TirType.Void)Type(program.ReturnType);
        if(program.ReturnType.Kind=="ti"&&program.ReturnType.Width>19)
            throw new NotSupportedException("RV32I result values are limited to ti<1..19>; ti<20..40> are supported as internal memory counts and indices.");
        if(program.Blocks.Count>64)throw new NotSupportedException("RV32I backend supports at most 64 blocks.");
        foreach(var block in program.Blocks.Values)
            if(block.Terminator is not (Return or ReturnVoid or Branch or Switch3))throw new NotSupportedException("RV32I backend requires scalar value returns.");
        int[] available=[5,6,7,8,9,12,13,15,16,17,18,19,20,21,22,23,24,25,26,27];
        // Reserve the incoming bank until all parameter homes have been written.
        if(registerEntry)available=available.Where(r=>r is <10 or >14).ToArray();
        var definitions=new List<string>();
        var types=new Dictionary<string,TirType>();
        var labels=program.Blocks.Keys.Select((name,index)=>(name,label:"block"+index)).ToDictionary(p=>p.name,p=>p.label,StringComparer.Ordinal);
        // Record a validated SSA definition and its type for home allocation.
        void Define(string name,TirType type)
        {
            Type(type);
            definitions.Add(name);types.Add(name,type);
        }
        foreach(var block in program.Blocks.Values)
        {
            foreach(var parameter in block.Parameters)Define(parameter.Name,parameter.Type);
            foreach(var instruction in block.Instructions)
            {
                if(instruction is StoreOp)continue;
                var type=instruction switch {
                    AllocOp a=>a.ResultType,LengthOp a=>a.ResultType,LoadOp a=>a.ResultType,
                    BufferCopyOp a=>a.ResultType,BufferConcatOp a=>a.ResultType,BufferSliceOp a=>a.ResultType,
                    ConstOp c=>c.Value.Type, AddOp a=>a.ResultType, SubOp a=>a.ResultType,
                    NegOp a=>a.ResultType,ConvertOp a=>a.ResultType,EnumCheckOp a=>a.ResultType,Cmp3Op=>TirType.Trit,Select3Op a=>a.ResultType,
                    _=>TernaryScalarLowering.ResultType(instruction)??throw new NotSupportedException($"RV32I backend does not support {instruction.GetType().Name}.")
                };
                Define(instruction.Dest!,type);
            }
        }
        foreach(var instruction in program.Blocks.Values.SelectMany(b=>b.Instructions))
            if(TernaryScalarLowering.ResultType(instruction) is { } result &&
               (result.Width>12||ScalarRegisterAllocator.Uses(instruction).Any(n=>types[n].Width>12)))
                throw new NotSupportedException("Software scalar operations currently require operands/results of at most 12 trits.");
        foreach(var instruction in program.Blocks.Values.SelectMany(b=>b.Instructions))
            if(instruction is EnumCheckOp check&&(check.ResultType.Width>19||ScalarRegisterAllocator.Uses(instruction).Any(n=>types[n].Width>19)))
                throw new NotSupportedException("RV32I enum checks support operands and results through ti<19>.");
        var wideValues=types.Where(p=>p.Value.Kind=="ti"&&p.Value.Width>19).Select(p=>p.Key).ToHashSet(StringComparer.Ordinal);
        // Paired-word arithmetic and buffer-copy loops reserve t0-t2 as scratch.
        if(hasMemory||wideValues.Count>0)available=available.Where(r=>r is not (5 or 6 or 7)).ToArray();
        if(hasMemory)available=available.Where(r=>r!=15).ToArray();
        if(program.Blocks.Values.SelectMany(b=>b.Instructions).Any(i=>i is TritwiseOp))available=available.Where(r=>r is not (26 or 27)).ToArray();
        Dictionary<string,string> registers;
        try { registers=ScalarRegisterAllocator.Allocate(program,definitions,available,stackOnly:wideValues); }
        catch(NotSupportedException)
        { registers=ScalarRegisterAllocator.Allocate(program,definitions,available.Where(r=>r<5||r>9).ToArray(),spill:true,stackOnly:wideValues); }
        var slots=new Dictionary<string,int>(StringComparer.Ordinal);
        var wideSlots=new Dictionary<string,(int Low,int High)>(StringComparer.Ordinal);
        int frameBytes=0;
        foreach(string name in definitions.Where(name=>registers[name].StartsWith("spill",StringComparison.Ordinal)))
        {
            slots.Add(name,frameBytes);registers[name]=$"{frameBytes}(sp)";frameBytes+=4;
        }
        var wideColors=wideValues.ToDictionary(name=>name,name=>int.Parse(registers[name]["wide".Length..],CultureInfo.InvariantCulture),StringComparer.Ordinal);
        int wideSlotCount=wideColors.Count==0?0:wideColors.Values.Max()+1;
        foreach(var (name,color) in wideColors)
            wideSlots.Add(name,(frameBytes+color*8,frameBytes+color*8+4));
        frameBytes+=wideSlotCount*8;
        int frame=((frameBytes+15)/16)*16;
        if(frame>SpillBytes)throw new NotSupportedException($"RV32I spill frame exceeds {SpillBytes} bytes.");
        var reloads=new Dictionary<string,string>();
        var text=new StringBuilder();
        int branchSerial=0;
        // Append assembly, expanding the supported conditional branches into inverse nearby
        // branches and unconditional jumps for branch reach.
        void Line(string s)
        {
            var parts=s.Trim().Split(' ',2);
            if(parts.Length==2&&parts[0] is "blt" or "bge" or "beq" or "bne")
            {
                var args=parts[1].Split(',').Select(x=>x.Trim()).ToArray();string near="near"+branchSerial++;
                string inverse=parts[0] switch {"blt"=>"bge","bge"=>"blt","beq"=>"bne",_=>"beq"};
                text.AppendLine($"    {inverse} {args[0]}, {args[1]}, {near}");
                text.AppendLine($"    jal zero, {args[2]}");text.AppendLine(near+":");
            }
            else text.AppendLine(s);
        }
        // Emit an invariant-culture integer immediate load.
        void Li(string r,BigInteger n)=>Line($"    li {r}, {n.ToString(CultureInfo.InvariantCulture)}");
        // Resolve a narrow SSA value to its reload or assigned register, rejecting paired
        // values.
        string R(string name)
        {
            if(wideSlots.ContainsKey(name))throw new NotSupportedException($"Wide value {name} requires a paired-register lowering.");
            return reloads.TryGetValue(name,out var r)?r:registers[name];
        }
        // Reload distinct spilled narrow operands into designated scratch registers before an
        // operation.
        void LoadUses(IEnumerable<string> names)
        {
            reloads.Clear();
            foreach(string name in names.Distinct())
                if(!wideSlots.ContainsKey(name)&&slots.ContainsKey(name))
                {
                    string r="x"+(5+reloads.Count);
                    reloads.Add(name,r);Line($"    lw {r}, {registers[name]}");
                }
        }
        // Emit an unconditional RV32I jump without retaining a return address.
        void Jump(string label)=>Line($"    jal zero, {label}");
        // Copy a scalar between register and stack homes, using a scratch register for memory
        // transfers.
        void Move(string to,string from)
        {
            if(from.EndsWith("(sp)",StringComparison.Ordinal))
            { Line($"    lw t6, {from}");from="t6"; }
            if(to.EndsWith("(sp)",StringComparison.Ordinal))Line($"    sw {from}, {to}");
            else Line($"    addi {to}, {from}, 0");
        }
        int serial=0;
        // Allocate a unique label for emitted edge or helper control flow.
        string Fresh()=>"edge"+serial++;
        // Emit the per-TIR-step budget guard using the reserved budget register.
        void Step()
        {
            string next=Fresh();
            Line($"    bne tp, zero, {next}");Jump("limit");Line(next+":");
            Line("    addi tp, tp, -1");
        }
        // Emit a signed comparison that routes an out-of-range result to the overflow trap
        // via a reachable branch.
        void OverflowIfLess(string left,string right)
        {
            // Conditional RV32I branches have short reach; route distant traps via jal.
            string trap=Fresh(),next=Fresh();
            Line($"    blt {left}, {right}, {trap}");Jump(next);
            Line(trap+":");Jump("overflow");Line(next+":");
        }
        // Check a narrow register result against the exact TIR integer bounds.
        void Check(string register,TirType type)
        {
            Li("t3",type.MinValue);OverflowIfLess(register,"t3");
            Li("t3",type.MaxValue);OverflowIfLess("t3",register);
        }
        // Split a host-representable signed integer into low and high 32-bit two's-complement
        // words.
        static (int Low,int High) Words(BigInteger value)
        {
            ulong bits=unchecked((ulong)(long)value);
            return(unchecked((int)(uint)bits),unchecked((int)(uint)(bits>>32)));
        }
        // Load a paired SSA value from its two stack home offsets or extend a narrow source
        // to a pair.
        void LoadWide(string name,string low,string high)
        {
            if(wideSlots.TryGetValue(name,out var location))
            {
                Line($"    lw {low}, {location.Low}(sp)");
                Line($"    lw {high}, {location.High}(sp)");
            }
            else
            {
                Line($"    addi {low}, {R(name)}, 0");
                Line($"    srai {high}, {low}, 31");
            }
        }
        // Store both words of a wide result to its designated paired stack home.
        void StoreWide(string name,string low,string high)
        {
            var location=wideSlots[name];
            Line($"    sw {low}, {location.Low}(sp)");
            Line($"    sw {high}, {location.High}(sp)");
        }
        // Emit a signed 64-bit bounds check, comparing high words first and unsigned low
        // words on ties.
        void CheckWideRegisters(string low,string high,TirType type)
        {
            var minimum=Words(type.MinValue);var maximum=Words(type.MaxValue);
            string lowerOk=Fresh(),done=Fresh();
            Li("t5",minimum.High);JumpIf($"blt {high}, t5, overflow");
            JumpIf($"blt t5, {high}, {lowerOk}");
            Li("t5",minimum.Low);Line($"    sltu t6, {low}, t5");JumpIf("bne t6, zero, overflow");
            Line(lowerOk+":");
            Li("t5",maximum.High);JumpIf($"blt t5, {high}, overflow");
            JumpIf($"blt {high}, t5, {done}");
            Li("t5",maximum.Low);Line($"    sltu t6, t5, {low}");JumpIf("bne t6, zero, overflow");
            Line(done+":");
        }
        // Load a wide value and check it against its TIR type range.
        void CheckWide(string name,TirType type)
        {
            LoadWide(name,"t3","t4");
            CheckWideRegisters("t3","t4",type);
        }
        // Emit paired addition or subtraction with unsigned carry or borrow and check the
        // result bounds.
        void AddWide(string destination,string left,string right,TirType type,bool subtract)
        {
            LoadWide(left,"t3","t4");LoadWide(right,"t5","t6");
            if(subtract)
            {
                Line("    sub t0, t3, t5");Line("    sltu t1, t3, t5");
                Line("    sub t2, t4, t6");Line("    sub t2, t2, t1");
            }
            else
            {
                Line("    add t0, t3, t5");Line("    sltu t1, t0, t3");
                Line("    add t2, t4, t6");Line("    add t2, t2, t1");
            }
            string safe=Fresh();
            Line("    xor t1, t4, t6");
            JumpIf(subtract?$"bge t1, zero, {safe}":$"blt t1, zero, {safe}");
            Line("    xor t1, t4, t2");
            JumpIf($"bge t1, zero, {safe}");
            Jump("overflow");Line(safe+":");
            StoreWide(destination,"t0","t2");
            CheckWide(destination,type);
        }
        // Compare two wide values lexicographically by signed high word and unsigned low
        // word, producing a three-way result.
        void CompareWide(string left,string right,string destination)
        {
            LoadWide(left,"t3","t4");LoadWide(right,"t5","t6");
            string less=Fresh(),greater=Fresh(),done=Fresh();
            Line("    slt t1, t4, t6");JumpIf($"bne t1, zero, {less}");
            Line("    slt t1, t6, t4");JumpIf($"bne t1, zero, {greater}");
            Line("    sltu t1, t3, t5");JumpIf($"bne t1, zero, {less}");
            Line("    sltu t1, t5, t3");JumpIf($"bne t1, zero, {greater}");
            Li(destination,0);Jump(done);
            Line(less+":");Li(destination,-1);Jump(done);
            Line(greater+":");Li(destination,1);Line(done+":");
        }
        // Copy the two words of a paired value between its stack homes.
        void CopyWide(string destination,string source)
        {
            var to=wideSlots[destination];var from=wideSlots[source];
            Move($"{to.Low}(sp)",$"{from.Low}(sp)");
            Move($"{to.High}(sp)",$"{from.High}(sp)");
        }
        // Emit parallel block-argument assignments for narrow and wide homes before branching
        // to the target.
        void Edge(BranchTarget edge)
        {
            var copies=program.Blocks[edge.Block].Parameters.Select((p,i)=>(p.Name,edge.Arguments[i])).ToArray();
            ParallelCopies.Emit(copies.Where(p=>!wideSlots.ContainsKey(p.Name))
                .Select(p=>(registers[p.Name],registers[p.Item2])),"t5",Move);
            foreach(int half in new[]{0,4})
                ParallelCopies.Emit(copies.Where(p=>wideSlots.ContainsKey(p.Name))
                    .Select(p=>(wideSlots[p.Name].Low+half+"(sp)",wideSlots[p.Item2].Low+half+"(sp)")),"t5",Move);
            Jump(labels[edge.Block]);
        }
        // Validate a wide array index against zero and the buffer length before using its low
        // word.
        void CheckBufferIndex(string handle,string index)
        {
            LoadWide(index,"t3","t4");
            JumpIf("blt t4, zero, out_of_bounds");
            JumpIf("bne t4, zero, out_of_bounds");
            Line($"    lw t5, 0({R(handle)})");
            Line("    sltu t6, t3, t5");
            JumpIf("beq t6, zero, out_of_bounds");
            Line("    slli t4, t3, 2");
            Line($"    add t4, {R(handle)}, t4");
            Line("    addi t4, t4, 4");
        }
        // Check the wide allocation count and remaining arena and allocation budgets before
        // emitting a buffer allocation.
        void AllocateBuffer(string destination)
        {
            JumpIf("blt t4, zero, invalid_allocation_size");
            JumpIf("bne t4, zero, memory_limit");
            Line($"    lw t5, {BufferControlOffset+4}(sp)");
            Line("    sltu t6, t5, t3");
            JumpIf("bne t6, zero, memory_limit");
            Line($"    lw t5, {BufferControlOffset+8}(sp)");
            JumpIf("beq t5, zero, memory_limit");
            Line($"    lw t6, {BufferControlOffset+4}(sp)");
            Line("    sub t6, t6, t3");
            Line($"    sw t6, {BufferControlOffset+4}(sp)");
            Line("    addi t5, t5, -1");
            Line($"    sw t5, {BufferControlOffset+8}(sp)");
            Line($"    lw t6, {BufferControlOffset}(sp)");
            Move(destination,"t6");
            Line("    sw t3, 0(t6)");
            Line("    addi t4, t6, 4");
            string initialize=Fresh(),initialized=Fresh();
            Line(initialize+":");JumpIf($"beq t3, zero, {initialized}");
            Line("    sw zero, 0(t4)");Line("    addi t4, t4, 4");
            Line("    addi t3, t3, -1");Jump(initialize);Line(initialized+":");
            Line($"    sw t4, {BufferControlOffset}(sp)");
        }
        // Emit an element-by-element loop copying a checked range between scalar buffer
        // payloads.
        void CopyCells(string source,string destination,string count,string sourceOffset,string destinationOffset)
        {
            string loop=Fresh(),done=Fresh();
            Li("t2",0);Line(loop+":");JumpIf($"beq t2, {count}, {done}");
            Line($"    add t3, t2, {sourceOffset}");
            Line("    slli t3, t3, 2");Line($"    add t3, {source}, t3");Line("    addi t3, t3, 4");
            Line("    lw t4, 0(t3)");
            Line($"    add t5, t2, {destinationOffset}");
            Line("    slli t5, t5, 2");Line($"    add t5, {destination}, t5");Line("    addi t5, t5, 4");
            Line("    sw t4, 0(t5)");Line("    addi t2, t2, 1");Jump(loop);Line(done+":");
        }
        // Append a conditional instruction through the branch-expanding line emitter.
        void JumpIf(string instruction)=>Line("    "+instruction);
        var scalar=new TernaryScalarLowering(false,Line,Fresh,R,n=>types[n]);
        Line("# TRIAD shared RV32I emitter");
        Line(".text\n.align 6\n.globl main\nmain:");Li("gp",1);Li("tp",maxInstructions);
        int reservedFrame=hasMemory?ReservedFrameBytes:frame;
        if(hasMemory)
        {
            Move("a5","a0");
            Li("t0",reservedFrame);Line("    sub sp, sp, t0");
            Line("    la t0, imageend");JumpIf("blt sp, t0, memory_limit");
            Li("t0",BufferArenaOffset);Line("    add t0, sp, t0");
            Line($"    sw t0, {BufferControlOffset}(sp)");
            Li("t0",maxCells);Line($"    sw t0, {BufferControlOffset+4}(sp)");
            Li("t0",maxAllocations);Line($"    sw t0, {BufferControlOffset+8}(sp)");
        }
        else if(frame!=0)Line($"    addi sp, sp, -{frame}");
        if(registerEntry)
        {
            var parameters=validated.EntryParameters;
            Li("t3",parameters.Count);Line("    bne a4, t3, entry_count");
            for(int i=0;i<parameters.Count;i++)
            {
                var p=parameters[i];string source=$"a{i}";
                Li("t3",p.Type.MinValue);Line($"    blt {source}, t3, entry_range");
                Li("t3",p.Type.MaxValue);Line($"    blt t3, {source}, entry_range");
                Move(registers[p.Name],source);
            }
        }
        Jump(labels[program.Entry]);
        foreach(var (name,block) in program.Blocks)
        {
            Line(labels[name]+":");
            foreach(var instruction in block.Instructions)
            {
                Step();LoadUses(ScalarRegisterAllocator.Uses(instruction));
                if(instruction is StoreOp store)
                {
                    CheckBufferIndex(store.Buffer,store.Index);
                    Line($"    sw {R(store.Value)}, 0(t4)");
                    continue;
                }
                string dest=slots.ContainsKey(instruction.Dest!)?"x9":registers[instruction.Dest!];
                if(!scalar.Emit(instruction,dest))
                switch(instruction)
                {
                    case AllocOp allocation:
                        LoadWide(allocation.Count,"t3","t4");AllocateBuffer(dest);
                        break;
                    case LengthOp length:
                        Line($"    lw t3, 0({R(length.Buffer)})");
                        if(wideSlots.ContainsKey(length.Dest!))
                        {
                            Li("t4",0);StoreWide(length.Dest!,"t3","t4");
                        }
                        else
                        {
                            Li("t4",length.ResultType.MaxValue);
                            JumpIf("blt t4, t3, overflow");
                            Move(dest,"t3");
                        }
                        break;
                    case BufferCopyOp copy:
                        Move("t0",R(copy.Buffer));
                        Line("    lw t3, 0(t0)");Li("t4",0);AllocateBuffer(dest);
                        Line($"    lw a0, 0({dest})");
                        CopyCells("t0",dest,"a0","zero","zero");
                        break;
                    case BufferConcatOp concat:
                        Move("t0",R(concat.Left));Move("t1",R(concat.Right));
                        Line("    lw t3, 0(t0)");Line("    lw t4, 0(t1)");
                        Line("    add t3, t3, t4");Li("t4",0);AllocateBuffer(dest);
                        Line("    lw a0, 0(t0)");Line("    lw a1, 0(t1)");
                        CopyCells("t0",dest,"a0","zero","zero");
                        CopyCells("t1",dest,"a1","zero","a0");
                        break;
                    case BufferSliceOp slice:
                        Move("t0",R(slice.Buffer));LoadWide(slice.Start,"t3","t4");
                        JumpIf("blt t4, zero, out_of_bounds");
                        JumpIf("bne t4, zero, out_of_bounds");
                        Line("    lw t5, 0(t0)");Line("    sltu t6, t5, t3");
                        JumpIf("bne t6, zero, out_of_bounds");
                        Line("    sub t1, t5, t3");Move("a0","t3");
                        LoadWide(slice.Count,"t3","t4");
                        JumpIf("blt t4, zero, out_of_bounds");
                        JumpIf("bne t4, zero, out_of_bounds");
                        Line("    sltu t6, t1, t3");JumpIf("bne t6, zero, out_of_bounds");
                        Move("a1","t3");Move("t3","a1");Li("t4",0);AllocateBuffer(dest);
                        CopyCells("t0",dest,"a1","a0","zero");
                        break;
                    case LoadOp load:
                        CheckBufferIndex(load.Buffer,load.Index);
                        Line($"    lw {dest}, 0(t4)");
                        break;
                    case ConstOp c:
                        if(wideSlots.ContainsKey(c.Dest!))
                        {
                            var words=Words(c.Value.Number);Li("t3",words.Low);Li("t4",words.High);StoreWide(c.Dest!,"t3","t4");
                        }
                        else Li(dest,c.Value.Number);
                        break;
                    case AddOp a:
                        if(wideSlots.ContainsKey(a.Dest!))AddWide(a.Dest!,a.Left,a.Right,a.ResultType,false);
                        else {Line($"    add {dest}, {R(a.Left)}, {R(a.Right)}");Check(dest,a.ResultType);}
                        break;
                    case SubOp a:
                        if(wideSlots.ContainsKey(a.Dest!))AddWide(a.Dest!,a.Left,a.Right,a.ResultType,true);
                        else {Line($"    sub {dest}, {R(a.Left)}, {R(a.Right)}");Check(dest,a.ResultType);}
                        break;
                    case NegOp a:
                        if(wideSlots.ContainsKey(a.Dest!))
                        {
                            LoadWide(a.Operand,"t3","t4");Line("    sub t0, zero, t3");
                            Line("    sltu t1, zero, t3");Line("    sub t2, zero, t4");Line("    sub t2, t2, t1");
                            StoreWide(a.Dest!,"t0","t2");CheckWide(a.Dest!,a.ResultType);
                        }
                        else {Line($"    sub {dest}, zero, {R(a.Operand)}");Check(dest,a.ResultType);}
                        break;
                    case ConvertOp a:
                        if(wideSlots.ContainsKey(a.Dest!)||wideSlots.ContainsKey(a.Operand))
                        {
                            LoadWide(a.Operand,"t3","t4");CheckWideRegisters("t3","t4",a.ResultType);
                            if(wideSlots.ContainsKey(a.Dest!))StoreWide(a.Dest!,"t3","t4");
                            else Move(dest,"t3");
                        }
                        else {Move(dest,R(a.Operand));Check(dest,a.ResultType);}
                        break;
                    case EnumCheckOp a:
                        string verified=Fresh();
                        foreach(var value in a.AllowedValues){Li("t3",value);Line($"    beq {R(a.Operand)}, t3, {verified}");}
                        Jump("invalid_enum");Line(verified+":");Move(dest,R(a.Operand));break;
                    case Cmp3Op a:
                        if(wideSlots.ContainsKey(a.Left))CompareWide(a.Left,a.Right,dest);
                        else
                        {
                            Line($"    slt t3, {R(a.Left)}, {R(a.Right)}");
                            Line($"    slt t4, {R(a.Right)}, {R(a.Left)}");Line($"    sub {dest}, t4, t3");
                        }
                        break;
                    case Select3Op a:
                        string negative=Fresh(),zero=Fresh(),done=Fresh();
                        Line($"    blt {R(a.Condition)}, zero, {negative}");Line($"    beq {R(a.Condition)}, zero, {zero}");
                        if(wideSlots.ContainsKey(a.Dest!))CopyWide(a.Dest!,a.Positive);else Move(dest,R(a.Positive));Jump(done);
                        Line(negative+":");if(wideSlots.ContainsKey(a.Dest!))CopyWide(a.Dest!,a.Negative);else Move(dest,R(a.Negative));Jump(done);
                        Line(zero+":");if(wideSlots.ContainsKey(a.Dest!))CopyWide(a.Dest!,a.Zero);else Move(dest,R(a.Zero));Line(done+":");break;
                }
                if(slots.ContainsKey(instruction.Dest!))Move(registers[instruction.Dest!],dest);
            }
            Step();
            LoadUses(block.Terminator switch {Return r=>[r.Value],Switch3 s=>[s.Condition],_=>Array.Empty<string>()});
            switch(block.Terminator)
            {
                case ReturnVoid:Li("a4",0);Li("a1",0);Jump("verify");break;
                case Return r:Move("a4",R(r.Value));Li("a1",0);Jump("verify");break;
                case Branch b:Edge(b.Target);break;
                case Switch3 s:
                    string less=Fresh(),equal=Fresh();
                    Line($"    blt {R(s.Condition)}, zero, {less}");Line($"    beq {R(s.Condition)}, zero, {equal}");
                    Edge(s.Greater);Line(less+":");Edge(s.Less);Line(equal+":");Edge(s.Equal);break;
            }
        }
        foreach(var (label,status) in new[]{("overflow",1),("limit",2),("invalid_tolerance",3),("invalid_range",4),("digit_count",5),("digit_index",6),("division_by_zero",7),("invalid_allocation_size",8),("memory_limit",9),("out_of_bounds",10),("invalid_enum",13)})
        {Line(label+":");Li("a1",status);Li("a4",0);Jump("verify");}
        if(registerEntry)
        {
            Line("entry_count:");Li("a1",RegisterEntryAbi.ArgumentCountStatus);Li("a4",0);Jump("verify");
            Line("entry_range:");Li("a1",RegisterEntryAbi.ArgumentRangeStatus);Li("a4",0);Jump("verify");
        }
        Line("verify:");
        if(reservedFrame>2047){Li("t0",reservedFrame);Line("    add sp, sp, t0");}
        else if(reservedFrame!=0)Line($"    addi sp, sp, {reservedFrame}");
        if(hasMemory)Move("a0","a5");
        if(oracle is null)
        {
            // Preserve the existing R2R program ABI: gp=status, a1=result.
            Move("gp","a1");Move("a1","a4");Li("a0",0);Line("finish:");Line("    ecall");Line("    jalr zero, 0(ra)");
        }
        else
        {
            Li("t4",oracle.ExpectedStatus);Line("    bne a1, t4, fail");
            if(oracle.ExpectedValue is { } value && value.Type!=TirType.Void){Li("t5",value.Number);Line("    bne a4, t5, fail");}
            Jump("pass");
            Line("fail:");Li("a0",1);Line("    ecall\npass:");Li("a0",0);Line("    ecall");
        }
        if(hasMemory){Line(".data");Line("    .word 0");Line("imageend:");}
        else Line(".data");
        if(text.ToString().Split('\n').Length>40000)throw new NotSupportedException("RV32I image exceeds the bounded jump-reach limit.");
        return text.ToString();
    }
}
