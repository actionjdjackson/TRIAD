using System.Globalization;
using System.Numerics;
using System.Text;

namespace Triad.Tir;

public sealed record Rebel6CompatArtifact(string Assembly, TirValue? ExpectedValue, bool ExpectedOverflow, bool ExpectedExecutionLimit=false)
{
    public int ExpectedStatus=>ExpectedExecutionLimit?2:ExpectedOverflow?1:0;
}

/// <summary>Bounded scalar RV32I self-checking tests for Soppe's unmodified translator.</summary>
public static class Rebel6Rv32CompatBackend
{
    public static string Emit(TirProgram program,int maxInstructions=100_000)=>Compile(TirValidator.Validate(program),maxInstructions).Assembly;
    public static string Emit(ValidatedProgram program,int maxInstructions=100_000)=>Compile(program,maxInstructions).Assembly;
    public static Rebel6CompatArtifact Compile(ValidatedProgram validated,int maxInstructions=100_000)
    {
        ArgumentNullException.ThrowIfNull(validated);
        if(maxInstructions is <1 or >1_000_000)throw new ArgumentOutOfRangeException(nameof(maxInstructions),"Execution limit must be 1..1,000,000 TIR steps.");
        var program=validated.Program;
        void Type(TirType type)
        {
            if(!type.IsScalar || type.Width>19)
                throw new NotSupportedException($"Compatibility Phase 3 requires bool, trit or ti<1..19>, not {type}.");
        }
        Type(program.ReturnType);
        if(program.Blocks.Count>64)throw new NotSupportedException("Compatibility Phase 3 supports at most 64 blocks.");
        foreach(var block in program.Blocks.Values)
            if(block.Terminator is not (Return or Branch or Switch3))throw new NotSupportedException("Compatibility Phase 3 requires scalar value returns.");
        int[] available=[5,6,7,8,9,12,13,15,16,17,18,19,20,21,22,23,24,25,26,27];
        var definitions=new List<string>();
        var labels=program.Blocks.Keys.Select((name,index)=>(name,label:"block"+index)).ToDictionary(p=>p.name,p=>p.label,StringComparer.Ordinal);
        void Define(string name,TirType type)
        {
            Type(type);
            definitions.Add(name);
        }
        foreach(var block in program.Blocks.Values)
        {
            foreach(var parameter in block.Parameters)Define(parameter.Name,parameter.Type);
            foreach(var instruction in block.Instructions)
            {
                var type=instruction switch {
                    ConstOp c=>c.Value.Type, AddOp a=>a.ResultType, SubOp a=>a.ResultType,
                    NegOp a=>a.ResultType,ConvertOp a=>a.ResultType,Cmp3Op=>TirType.Trit,Select3Op a=>a.ResultType,
                    _=>throw new NotSupportedException($"Compatibility Phase 3 does not support {instruction.GetType().Name}.")
                };
                Define(instruction.Dest!,type);
            }
        }
        var registers=CompatRegisterAllocator.Allocate(program,definitions,available);
        TirValue? expected=null;bool overflow=false,limited=false;
        try {expected=new TirInterpreter().Run(validated,maxInstructions);}
        catch(OverflowException){overflow=true;}
        catch(ExecutionLimitExceededException){limited=true;}
        var text=new StringBuilder();
        void Line(string s)=>text.AppendLine(s);
        void Li(string r,BigInteger n)=>Line($"    li {r}, {n.ToString(CultureInfo.InvariantCulture)}");
        string R(string name)=>registers[name];
        void Jump(string label)=>Line($"    jal zero, {label}");
        void Move(string to,string from)=>Line($"    addi {to}, {from}, 0");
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
        void Edge(BranchTarget edge)
        {
            // Parallel assignment: drain acyclic copies, breaking cycles with reserved t5.
            var parameters=program.Blocks[edge.Block].Parameters;
            var moves=parameters.Select((p,i)=>(To:R(p.Name),From:R(edge.Arguments[i])))
                .Where(m=>m.To!=m.From).ToList();
            while(moves.Count>0)
            {
                int ready=moves.FindIndex(m=>!moves.Any(other=>other.From==m.To));
                if(ready>=0)
                {
                    var move=moves[ready];Move(move.To,move.From);moves.RemoveAt(ready);
                }
                else
                {
                    string saved=moves[0].To;Move("t5",saved);
                    for(int i=0;i<moves.Count;i++)
                        if(moves[i].From==saved)moves[i]=(moves[i].To,"t5");
                }
            }
            Jump(labels[edge.Block]);
        }
        Line("# TRIAD RV32I-to-REBEL6 compatibility test — Phase 3");
        Line(".text\n.align 6\n.globl main\nmain:");Li("gp",1);Li("tp",maxInstructions);Jump(labels[program.Entry]);
        foreach(var (name,block) in program.Blocks)
        {
            Line(labels[name]+":");
            foreach(var instruction in block.Instructions)
            {
                Step();string dest=R(instruction.Dest!);
                switch(instruction)
                {
                    case ConstOp c:Li(dest,c.Value.Number);break;
                    case AddOp a:Line($"    add {dest}, {R(a.Left)}, {R(a.Right)}");Check(dest,a.ResultType);break;
                    case SubOp a:Line($"    sub {dest}, {R(a.Left)}, {R(a.Right)}");Check(dest,a.ResultType);break;
                    case NegOp a:Line($"    sub {dest}, zero, {R(a.Operand)}");Check(dest,a.ResultType);break;
                    case ConvertOp a:Move(dest,R(a.Operand));Check(dest,a.ResultType);break;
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
            }
            Step();
            switch(block.Terminator)
            {
                case Return r:Move("a4",R(r.Value));Li("a1",0);Jump("verify");break;
                case Branch b:Edge(b.Target);break;
                case Switch3 s:
                    string less=Fresh(),equal=Fresh();
                    Line($"    blt {R(s.Condition)}, zero, {less}");Line($"    beq {R(s.Condition)}, zero, {equal}");
                    Edge(s.Greater);Line(less+":");Edge(s.Less);Line(equal+":");Edge(s.Equal);break;
            }
        }
        Line("overflow:");Li("a1",1);Li("a4",0);Jump("verify");
        Line("limit:");Li("a1",2);Li("a4",0);
        Line("verify:");Li("t4",limited?2:overflow?1:0);Line("    bne a1, t4, fail");
        if(expected is { } value){Li("t5",value.Number);Line("    bne a4, t5, fail");}
        Line("    beq zero, zero, pass");
        // ecall reports success but does not terminate execution: pass must be last.
        Line("fail:");Li("a0",1);Line("    ecall\npass:");Li("a0",0);Line("    ecall\n.data");
        return new(text.ToString(),expected,overflow,limited);
    }
}
