using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class TernaryBackendTests
{
    // A small independent instruction-semantics check, NOT a native ISA simulator.
    // Pinned upstream simulator/assembler checks live in check_ternary.py.
    private static (long Status,long Value) Execute(string assembly,bool native)
    {
        string[] lines=assembly.Split('\n',StringSplitOptions.RemoveEmptyEntries);
        var labels=lines.Select((s,i)=>(s,i)).Where(x=>x.s.EndsWith(':')).ToDictionary(x=>x.s[..^1],x=>x.i);
        string[] abi=["zero","ra","sp","gp","tp","t0","t1","t2","s0","s1","a0","a1","a2","a3","a4","a5","a6","a7","s2","s3","s4","s5","s6","s7","s8","s9","s10","s11","t3","t4","t5","t6"];
        var regs=new long[100];
        int Index(string r)=>r.StartsWith('x')?int.Parse(r[1..]):Array.IndexOf(abi,r);
        long R(string r)=>regs[Index(r)];
        void Set(string r,long value){if(Index(r)!=0)regs[Index(r)]=native?value:checked((int)value);}
        for(int pc=0,steps=0;pc<lines.Length;pc++)
        {
            Assert.IsLessThan(10_000_000,++steps,"Lowering failed to terminate within bounded software loop allowance.");
            string s=lines[pc];if(s.StartsWith('.')||s.EndsWith(':'))continue;
            var p=s.Replace(",","").Split(' ',StringSplitOptions.RemoveEmptyEntries);
            string op=p[0].Replace(".t","");
            switch(op)
            {
                case "li":Set(p[1],long.Parse(p[2],CultureInfo.InvariantCulture));break;
                case "addi":Set(p[1],R(p[2])+long.Parse(p[3],CultureInfo.InvariantCulture));break;
                case "add":Set(p[1],R(p[2])+R(p[3]));break;
                case "sub":Set(p[1],R(p[2])-R(p[3]));break;
                case "sti":Set(p[1],-R(p[2]));break;
                case "cmp":Set(p[1],R(p[2]).CompareTo(R(p[3])));break;
                case "slt":Set(p[1],R(p[2])<R(p[3])?1:0);break;
                case "beq":if(R(p[1])==R(p[2]))pc=labels[p[3]];break;
                case "blt":if(R(p[1])<R(p[2]))pc=labels[p[3]];break;
                case "jal":Assert.AreEqual("zero",p[1]);pc=labels[p[2]];break;
                case "ecall":return(R(native?"a2":"gp"),R("a1"));
                default:Assert.Fail($"Unknown instruction {s}");break;
            }
        }
        throw new AssertFailedException("Assembly did not exit.");
    }
    private static void Check(TirProgram program,int budget=100)
    {
        long value=0,status=0;
        try{value=(long)new TirInterpreter().Run(program,budget).Number;}
        catch(OverflowException){status=1;}
        catch(ExecutionLimitExceededException){status=2;}
        catch(InvalidToleranceException){status=3;}
        catch(InvalidRangeException){status=4;}
        catch(DigitTrapException e){status=e.Code=="InvalidDigitCount"?5:6;}
        foreach(bool native in new[]{false,true})
        {
            string assembly=native?NativeRebel6Backend.Emit(program,budget):R2RBackend.Emit(program,budget);
            Assert.AreEqual((status,value),Execute(assembly,native),$"native={native}");
        }
    }
    private static TirProgram Program(TirType result,params TirInstruction[] ops)=>new("entry",result,
        new Dictionary<string,TirBlock>{{"entry",new([],ops,new Return(ops[^1].Dest!))}});
    private static ConstOp C(string name,TirType t,int n)=>new(name,TirValue.Create(t,n));

    [TestMethod]
    public void BandAndRangeIncludeEndpointsAndTrapOnlyAtExecution()
    {
        var t=TirType.Ti(2);
        for(int a=-4;a<=4;a++)for(int b=-4;b<=4;b++)for(int e=-1;e<=4;e++)
            Check(Program(TirType.Trit,C("a",t,a),C("b",t,b),C("e",t,e),new CmpBandOp("r","a","b","e")));
        for(int v=-4;v<=4;v++)for(int lo=-4;lo<=4;lo++)for(int hi=-4;hi<=4;hi++)
            Check(Program(TirType.Trit,C("v",t,v),C("lo",t,lo),C("hi",t,hi),new RangeOp("r","v","lo","hi")));
        var wide=TirType.Ti(12);
        foreach(int a in new[]{-265720,265720})
            Check(Program(TirType.Trit,C("a",wide,a),C("b",wide,-a),C("e",wide,265720),new CmpBandOp("r","a","b","e")));
    }

    [TestMethod]
    public void EveryTritwiseTableAndMultiDigitCombinationMatchesInterpreter()
    {
        foreach(var kind in Enum.GetValues<TritwiseKind>())
        foreach(var t in new[]{TirType.Trit,TirType.Ti(1),TirType.Ti(2)})
        for(int a=(int)t.MinValue;a<=t.MaxValue;a++)for(int b=(int)t.MinValue;b<=t.MaxValue;b++)
            Check(Program(t,C("a",t,a),C("b",t,b),new TritwiseOp("r",t,kind,"a","b")));
        var wide=TirType.Ti(12);
        foreach(var kind in Enum.GetValues<TritwiseKind>())
            Check(Program(wide,C("a",wide,-265720),C("b",wide,265720),new TritwiseOp("r",wide,kind,"a","b")));
    }

    [TestMethod]
    public void ShiftRotateExtractInsertMatchBalancedDigitsAndBounds()
    {
        var t=TirType.Ti(2);var count=TirType.Ti(3);
        for(int value=-4;value<=4;value++)for(int n=-1;n<=5;n++)
        {
            foreach(var kind in Enum.GetValues<TritShiftKind>())
                Check(Program(t,C("v",t,value),C("n",count,n),new TritShiftOp("r",t,kind,"v","n")));
            Check(Program(TirType.Trit,C("v",t,value),C("n",count,n),new TritExtractOp("r","v","n")));
            for(int digit=-1;digit<=1;digit++)
                Check(Program(t,C("v",t,value),C("n",count,n),C("digit",TirType.Trit,digit),new TritInsertOp("r",t,"v","n","digit")));
        }
        var wide=TirType.Ti(12);
        foreach(int value in new[]{-265720,0,265720})foreach(int n in new[]{0,1,11,12,265720})
        {
            foreach(var kind in Enum.GetValues<TritShiftKind>())
                Check(Program(wide,C("v",wide,value),C("n",wide,n),new TritShiftOp("r",wide,kind,"v","n")));
            Check(Program(TirType.Trit,C("v",wide,value),C("n",wide,n),new TritExtractOp("r","v","n")));
            Check(Program(wide,C("v",wide,value),C("n",wide,n),C("digit",TirType.Trit,-1),new TritInsertOp("r",wide,"v","n","digit")));
        }
    }

    [TestMethod]
    public void OrderingAndNegationPreserveWholeValues()
    {
        var t=TirType.Ti(2);
        for(int a=-4;a<=4;a++)
        {
            Check(Program(t,C("a",t,a),new AbsOp("r",t,"a")));
            Check(Program(t,C("a",t,a),new TritwiseNegOp("r",t,"a")));
            for(int b=-4;b<=4;b++)
            {
                Check(Program(t,C("a",t,a),C("b",t,b),new MinOp("r",t,"a","b")));
                Check(Program(t,C("a",t,a),C("b",t,b),new MaxOp("r",t,"a","b")));
            }
        }
    }
    [TestMethod]
    public void BudgetAndUntakenTrapMatchTir()
    {
        var t=TirType.Ti(2);
        var p=Program(TirType.Trit,C("a",t,1),C("b",t,0),C("e",t,-1),new CmpBandOp("r","a","b","e"));
        for(int budget=1;budget<=6;budget++)Check(p,budget);
        Check(TirParser.Parse("""
            func @f() -> trit {
            entry: %c: trit = const -1 %a: ti<2> = const 1 %e: ti<2> = const -1
            switch3 %c, good, bad, bad
            good: ret %c
            bad: %r: trit = tcmp.band %a, %a, %e ret %r
            }
            """));
    }
    [TestMethod]
    public void TritwiseScratchReservationAndRepeatedBlockVisits()
    {
        var t=TirType.Ti(2);
        var ops=Enumerable.Range(0,19).Select(i=>(TirInstruction)C("v"+i,t,1)).ToList();
        ops.Add(new TritwiseOp("r",t,TritwiseKind.Implication,"v0","v18"));
        var p=Program(t,ops.ToArray());
        var error=Assert.ThrowsExactly<NotSupportedException>(()=>R2RBackend.Emit(p));
        StringAssert.Contains(error.Message,"19 registers");
        Assert.AreEqual((0L,1L),Execute(NativeRebel6Backend.Emit(p),true));
        Check(TirParser.Parse("""
            func @f() -> ti<2> {
            entry: %a: ti<2> = const 4 %zero: ti<2> = const 0 %one: ti<2> = const 1 %end: ti<2> = const 3
            br loop(%a, %zero)
            loop(%v: ti<2>, %i: ti<2>):
            %flipped: ti<2> = trit.xor %v, %a
            %n: ti<2> = tadd.checked %i, %one
            %c: trit = tcmp3 %n, %end
            switch3 %c, again, done, done
            again: br loop(%flipped, %n)
            done: ret %flipped
            }
            """));
    }

}
