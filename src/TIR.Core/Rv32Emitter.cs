using System.Globalization;
using System.Numerics;
using System.Text;
namespace Triad.Tir;

internal static class Rv32Emitter
{
    private const int SpillBytes=2032;
    private const int BufferControlOffset=2032;
    private const int BufferArenaOffset=2048;
    private const int BufferArenaBytes=65_536;
    private const int ReservedFrameBytes=BufferArenaOffset+BufferArenaBytes;
    private const int BufferArenaWords=BufferArenaBytes/4;

    internal static string Emit(ValidatedProgram validated,int maxInstructions,Rebel6CompatArtifact? oracle=null,
        long maxCells=6_384,long maxAllocations=10_000)
    {
        ArgumentNullException.ThrowIfNull(validated);
        if(maxInstructions is <1 or >1_000_000)throw new ArgumentOutOfRangeException(nameof(maxInstructions));
        var program=validated.Program;
        bool hasMemory=program.Blocks.Values.SelectMany(block=>block.Instructions)
            .Any(instruction=>instruction is AllocOp or LengthOp or LoadOp or StoreOp);
        ArgumentOutOfRangeException.ThrowIfNegative(maxCells);
        ArgumentOutOfRangeException.ThrowIfNegative(maxAllocations);
        if(maxAllocations>BufferArenaWords)
            throw new ArgumentOutOfRangeException(nameof(maxAllocations),"RV32I memory budgets require maxCells + maxAllocations <= 16,384.");
        if(maxCells>BufferArenaWords-maxAllocations)
            throw new ArgumentOutOfRangeException(nameof(maxCells),"RV32I memory budgets require maxCells + maxAllocations <= 16,384.");
        void Type(TirType type)
        {
            if(type.Kind=="buf")
            {
                TirType? element=type.ElementType;
                if(element==TirType.Bool||element==TirType.Trit||element is {Kind:"ti",Width:>=1 and <=19})
                    return;
                throw new NotSupportedException($"RV32I buffers support bool, trit, and ti<1..19> elements, not {type}.");
            }
            if(!type.IsScalar || type.Width>19)
                throw new NotSupportedException($"RV32I backend requires bool, trit or ti<1..19>, not {type}.");
        }
        if(program.ReturnType!=TirType.Void)Type(program.ReturnType);
        if(program.Blocks.Count>64)throw new NotSupportedException("RV32I backend supports at most 64 blocks.");
        foreach(var block in program.Blocks.Values)
            if(block.Terminator is not (Return or ReturnVoid or Branch or Switch3))throw new NotSupportedException("RV32I backend requires scalar value returns.");
        int[] available=[5,6,7,8,9,12,13,15,16,17,18,19,20,21,22,23,24,25,26,27];
        var definitions=new List<string>();
        var types=new Dictionary<string,TirType>();
        var labels=program.Blocks.Keys.Select((name,index)=>(name,label:"block"+index)).ToDictionary(p=>p.name,p=>p.label,StringComparer.Ordinal);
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
        if(program.Blocks.Values.SelectMany(b=>b.Instructions).Any(i=>i is TritwiseOp))available=available.Where(r=>r is not (26 or 27)).ToArray();
        Dictionary<string,string> registers;
        try { registers=ScalarRegisterAllocator.Allocate(program,definitions,available); }
        catch(NotSupportedException)
        { registers=ScalarRegisterAllocator.Allocate(program,definitions,available.Where(r=>r<5||r>9).ToArray(),spill:true); }
        var slots=registers.Where(p=>p.Value.StartsWith("spill",StringComparison.Ordinal))
            .Select((p,i)=>(p.Key,Offset:i*4)).ToDictionary(p=>p.Key,p=>p.Offset);
        int frame=((slots.Count*4+15)/16)*16;
        if(frame>SpillBytes)throw new NotSupportedException($"RV32I spill frame exceeds {SpillBytes} bytes.");
        foreach(var (name,offset) in slots)registers[name]=$"{offset}(sp)";
        var reloads=new Dictionary<string,string>();
        var text=new StringBuilder();
        int branchSerial=0;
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
        void Li(string r,BigInteger n)=>Line($"    li {r}, {n.ToString(CultureInfo.InvariantCulture)}");
        string R(string name)=>reloads.TryGetValue(name,out var r)?r:registers[name];
        void LoadUses(IEnumerable<string> names)
        {
            reloads.Clear();
            foreach(string name in names.Distinct())
                if(slots.ContainsKey(name))
                {
                    string r="x"+(5+reloads.Count);
                    reloads.Add(name,r);Line($"    lw {r}, {registers[name]}");
                }
        }
        void Jump(string label)=>Line($"    jal zero, {label}");
        void Move(string to,string from)
        {
            if(from.EndsWith("(sp)",StringComparison.Ordinal))
            { Line($"    lw t6, {from}");from="t6"; }
            if(to.EndsWith("(sp)",StringComparison.Ordinal))Line($"    sw {from}, {to}");
            else Line($"    addi {to}, {from}, 0");
        }
        int serial=0;string Fresh()=>"edge"+serial++;
        void Step()
        {
            string next=Fresh();
            Line($"    bne tp, zero, {next}");Jump("limit");Line(next+":");
            Line("    addi tp, tp, -1");
        }
        void OverflowIfLess(string left,string right)
        {
            // Conditional RV32I branches have short reach; route distant traps via jal.
            string trap=Fresh(),next=Fresh();
            Line($"    blt {left}, {right}, {trap}");Jump(next);
            Line(trap+":");Jump("overflow");Line(next+":");
        }
        void Check(string register,TirType type)
        {
            Li("t3",type.MinValue);OverflowIfLess(register,"t3");
            Li("t3",type.MaxValue);OverflowIfLess("t3",register);
        }
        void CheckBufferIndex(string handle,string index)
        {
            Line($"    addi t3, {R(index)}, 0");
            JumpIf($"blt t3, zero, out_of_bounds");
            Line($"    lw t4, 0({R(handle)})");
            JumpIf($"bge t3, t4, out_of_bounds");
            Line("    slli t4, t3, 2");
            Line($"    add t4, {R(handle)}, t4");
            Line("    addi t4, t4, 4");
        }
        void JumpIf(string instruction)=>Line("    "+instruction);
        void Edge(BranchTarget edge)
        {
            ParallelCopies.Emit(program.Blocks[edge.Block].Parameters.Select((p,i)=>(registers[p.Name],registers[edge.Arguments[i]])),"t5",Move);
            Jump(labels[edge.Block]);
        }
        var scalar=new TernaryScalarLowering(false,Line,Fresh,R,n=>types[n]);
        Line("# TRIAD shared RV32I emitter");
        Line(".text\n.align 6\n.globl main\nmain:");Li("gp",1);Li("tp",maxInstructions);
        int reservedFrame=hasMemory?ReservedFrameBytes:frame;
        if(hasMemory)
        {
            Li("t0",reservedFrame);Line("    sub sp, sp, t0");
            Line("    la t0, imageend");JumpIf("blt sp, t0, memory_limit");
            Li("t0",BufferArenaOffset);Line("    add t0, sp, t0");
            Line($"    sw t0, {BufferControlOffset}(sp)");
            Li("t0",maxCells);Line($"    sw t0, {BufferControlOffset+4}(sp)");
            Li("t0",maxAllocations);Line($"    sw t0, {BufferControlOffset+8}(sp)");
        }
        else if(frame!=0)Line($"    addi sp, sp, -{frame}");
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
                        Line($"    addi t3, {R(allocation.Count)}, 0");
                        JumpIf("blt t3, zero, invalid_allocation_size");
                        Line($"    lw t4, {BufferControlOffset+4}(sp)");
                        JumpIf("blt t4, t3, memory_limit");
                        Line($"    lw t5, {BufferControlOffset+8}(sp)");
                        JumpIf("beq t5, zero, memory_limit");
                        Line("    sub t4, t4, t3");
                        Line($"    sw t4, {BufferControlOffset+4}(sp)");
                        Line("    addi t5, t5, -1");
                        Line($"    sw t5, {BufferControlOffset+8}(sp)");
                        Line($"    lw t6, {BufferControlOffset}(sp)");
                        Move(dest,"t6");
                        Line("    sw t3, 0(t6)");
                        Line("    addi t4, t6, 4");
                        string initialize=Fresh(),initialized=Fresh();
                        Line(initialize+":");JumpIf($"beq t3, zero, {initialized}");
                        Line("    sw zero, 0(t4)");Line("    addi t4, t4, 4");
                        Line("    addi t3, t3, -1");Jump(initialize);Line(initialized+":");
                        Line($"    sw t4, {BufferControlOffset}(sp)");
                        break;
                    case LengthOp length:
                        Line($"    lw t3, 0({R(length.Buffer)})");
                        Li("t4",length.ResultType.MaxValue);
                        JumpIf("blt t4, t3, overflow");
                        Move(dest,"t3");
                        break;
                    case LoadOp load:
                        CheckBufferIndex(load.Buffer,load.Index);
                        Line($"    lw {dest}, 0(t4)");
                        break;
                    case ConstOp c:Li(dest,c.Value.Number);break;
                    case AddOp a:Line($"    add {dest}, {R(a.Left)}, {R(a.Right)}");Check(dest,a.ResultType);break;
                    case SubOp a:Line($"    sub {dest}, {R(a.Left)}, {R(a.Right)}");Check(dest,a.ResultType);break;
                    case NegOp a:Line($"    sub {dest}, zero, {R(a.Operand)}");Check(dest,a.ResultType);break;
                    case ConvertOp a:Move(dest,R(a.Operand));Check(dest,a.ResultType);break;
                    case EnumCheckOp a:
                        string verified=Fresh();
                        foreach(var value in a.AllowedValues){Li("t3",value);Line($"    beq {R(a.Operand)}, t3, {verified}");}
                        Jump("invalid_enum");Line(verified+":");Move(dest,R(a.Operand));break;
                    case Cmp3Op a:
                        Line($"    slt t3, {R(a.Left)}, {R(a.Right)}");
                        Line($"    slt t4, {R(a.Right)}, {R(a.Left)}");Line($"    sub {dest}, t4, t3");break;
                    case Select3Op a:
                        string negative=Fresh(),zero=Fresh(),done=Fresh();
                        Line($"    blt {R(a.Condition)}, zero, {negative}");Line($"    beq {R(a.Condition)}, zero, {zero}");
                        Move(dest,R(a.Positive));Jump(done);
                        Line(negative+":");Move(dest,R(a.Negative));Jump(done);
                        Line(zero+":");Move(dest,R(a.Zero));Line(done+":");break;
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
        Line("verify:");
        if(reservedFrame>2047){Li("t0",reservedFrame);Line("    add sp, sp, t0");}
        else if(reservedFrame!=0)Line($"    addi sp, sp, {reservedFrame}");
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
