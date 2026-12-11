using System.Numerics;
using Triad.Float;
using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;

[TestClass]
public sealed class TernaryVmFloatExecutionTests
{
    private static readonly FloatFormat Format = new(21,6);
    private static BigInteger Number(TritNumber n)
    {
        BigInteger value = 0;
        for (int i=n.Width-1;i>=0;i--) value=value*3+n.GetDigit(i);
        return value;
    }
    private static BigInteger Packed(TernaryFloat f)=>f.Exponent*BigInteger.Pow(3,21)+f.Significand;
    private static TernaryFloat F(long n,long d=1)=>FloatRounder.Round(new(n,d),Format,TieMode.EvenRank);
    private static TernaryFloat[] Values()=>[
        F(0),F(1),F(-1),F(2),F(1,3),F(-1,3),
        TernaryFloat.Finite(Format,1,Format.Emin),
        TernaryFloat.Finite(Format,-1,Format.Emin),
        TernaryFloat.Finite(Format,Format.L,Format.Emin),
        TernaryFloat.Finite(Format,Format.H,Format.Emax),
        TernaryFloat.PositiveInfinity(Format),TernaryFloat.NegativeInfinity(Format),TernaryFloat.NaN(Format)
    ];

    private static TernaryVmRunResult Execute(string instruction,BigInteger a,BigInteger b=default,int dest=0)
    {
        var image=new TernaryVmAssembler().Assemble($"""
            LI r1, {a}
            LI r2, {b}
            {instruction}
            MOV r0, r{dest}
            HALT
            """,2);
        var loaded=TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(image));
        return new TernaryVmMachine(loaded).Run(1000);
    }

    [TestMethod]
    public void ArithmeticMatchesExactReferenceForBothTiePoliciesAndSpecialValues()
    {
        int count=0;
        foreach(var a in Values()) foreach(var b in Values())
        foreach(var mode in Enum.GetValues<TieMode>())
        foreach(string op in new[]{"FADD","FSUB","FMUL","FDIV"})
        {
            var expected=op switch {
                "FADD"=>FloatArithmetic.Add(a,b,mode),"FSUB"=>FloatArithmetic.Subtract(a,b,mode),
                "FMUL"=>FloatArithmetic.Multiply(a,b,mode),_=>FloatArithmetic.Divide(a,b,mode)};
            var result=Execute($"{op} r1, r1, r2, {mode}",Packed(a),Packed(b),1);
            Assert.AreEqual(TernaryVmStopReason.Halted,result.StopReason,$"{op} {a.Kind}/{b.Kind}");
            Assert.AreEqual(Packed(expected),Number(result.Result),$"{op} {mode}");
            count++;
        }
        Console.WriteLine($"Passed {count} F27 arithmetic differential cases.");
    }

    [TestMethod]
    public void ExactOverflowUnderflowAndExponentMidpointsFollowTiePolicy()
    {
        var max=TernaryFloat.Finite(Format,Format.H,Format.Emax);
        var overflowHalfGap=TernaryFloat.Finite(Format,BigInteger.Pow(3,20),343);
        var normalEdge=TernaryFloat.Finite(Format,Format.H,0);
        var normalHalfGap=TernaryFloat.Finite(Format,BigInteger.Pow(3,20),-20);
        var tiny=TernaryFloat.Finite(Format,1,Format.Emin);
        foreach(var mode in Enum.GetValues<TieMode>())
        {
            foreach(var (a,b) in new[]{(max,overflowHalfGap),(normalEdge,normalHalfGap)})
            {
                var expected=FloatArithmetic.Add(a,b,mode);
                var result=Execute($"FADD r0, r1, r2, {mode}",Packed(a),Packed(b));
                Assert.AreEqual(TernaryVmStopReason.Halted,result.StopReason);
                Assert.AreEqual(Packed(expected),Number(result.Result));
            }
            var expectedTiny=FloatArithmetic.Divide(tiny,F(2),mode);
            var underflow=Execute($"FDIV r0, r1, r2, {mode}",Packed(tiny),Packed(F(2)));
            Assert.AreEqual(Packed(expectedTiny),Number(underflow.Result));
        }
        // Use an interior midpoint whose lower encoding has odd rank.
        // At the overflow midpoint the two policies can legitimately agree.
        var tie=TernaryFloat.Finite(Format,2*Format.L+1,0);
        foreach(var mode in Enum.GetValues<TieMode>())
        {
            var result=Execute($"FDIV r0, r1, r2, {mode}",Packed(tie),Packed(F(2)));
            Assert.AreEqual(Packed(FloatArithmetic.Divide(tie,F(2),mode)),Number(result.Result));
        }
        Assert.AreNotEqual(Packed(FloatArithmetic.Divide(tie,F(2),TieMode.EvenRank)),
            Packed(FloatArithmetic.Divide(tie,F(2),TieMode.TowardZero)));
    }

    [TestMethod]
    public void ComparePredicatesAndClassificationMatchReference()
    {
        string[] predicates=["equal","notEqual","less","lessEqual","greater","greaterEqual","ordered","unordered"];
        foreach(var a in Values()) foreach(var b in Values())
        {
            bool unordered=a.Kind==FloatKind.NaN||b.Kind==FloatKind.NaN;
            int c=0;
            if(!unordered)
            {
                if(a.Kind==b.Kind && a.Kind!=FloatKind.Finite)c=0;
                else if(a.Kind==FloatKind.NegativeInfinity||b.Kind==FloatKind.PositiveInfinity)c=-1;
                else if(a.Kind==FloatKind.PositiveInfinity||b.Kind==FloatKind.NegativeInfinity)c=1;
                else c=a.ToExactRational().CompareTo(b.ToExactRational());
            }
            bool[] expected=[!unordered&&c==0,unordered||c!=0,!unordered&&c<0,!unordered&&c<=0,
                !unordered&&c>0,!unordered&&c>=0,!unordered,unordered];
            for(int i=0;i<predicates.Length;i++)
            {
                var result=Execute($"FCMP r2, r1, r2, {predicates[i]}",Packed(a),Packed(b),2);
                Assert.AreEqual(TernaryVmStopReason.Halted,result.StopReason);
                Assert.AreEqual(new BigInteger(expected[i]?1:0),Number(result.Result));
            }
        }
        foreach(var a in Values())
        {
            string[] categories=["nan","infinity","finite","zero","normal","subnormal"];
            bool[] expected=[a.Kind==FloatKind.NaN,a.Kind is FloatKind.PositiveInfinity or FloatKind.NegativeInfinity,
                a.Kind==FloatKind.Finite,a.IsZero,a.IsNormal,a.IsSubnormal];
            for(int i=0;i<categories.Length;i++)
            {
                var result=Execute($"FCLASS r1, r1, {categories[i]}",Packed(a),dest:1);
                Assert.AreEqual(TernaryVmStopReason.Halted,result.StopReason);
                Assert.AreEqual(new BigInteger(expected[i]?1:0),Number(result.Result));
            }
        }
    }

    [TestMethod]
    public void ConversionsAndNegationMatchReferenceIncludingOverflowAndSpecials()
    {
        long max=TernaryVmBackend.MaximumTirBudget;
        foreach(long n in new[]{-max,-10460353203L,-7,0,1,7,10460353203L,max})
        foreach(var mode in Enum.GetValues<TieMode>())
        {
            var expected=FloatRounder.Round(Rational.FromInteger(n),Format,mode);
            var result=Execute($"ITOF r1, r1, {mode}",n,dest:1);
            Assert.AreEqual(TernaryVmStopReason.Halted,result.StopReason);
            Assert.AreEqual(Packed(expected),Number(result.Result));
        }
        foreach(var a in Values().Concat(new[]{F(5,2),F(-5,2),F(max),F(-max)}))
        {
            var converted=Execute("FTOI r1, r1",Packed(a),dest:1);
            if(a.Kind!=FloatKind.Finite)
                Assert.AreEqual(TernaryVmTrap.InvalidFloatConversion,converted.Snapshot.Trap);
            else
            {
                var q=a.ToExactRational();
                var integer=q.Numerator/q.Denominator;
                if(BigInteger.Abs(integer)>max)
                    Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow,converted.Snapshot.Trap);
                else
                {
                    Assert.AreEqual(TernaryVmStopReason.Halted,converted.StopReason);
                    Assert.AreEqual(integer,Number(converted.Result));
                }
            }
            var negated=Execute("FNEG r1, r1",Packed(a),dest:1);
            var expected=a.Kind switch {
                FloatKind.NaN=>TernaryFloat.NaN(Format),
                FloatKind.PositiveInfinity=>TernaryFloat.NegativeInfinity(Format),
                FloatKind.NegativeInfinity=>TernaryFloat.PositiveInfinity(Format),
                _=>TernaryFloat.Finite(Format,-a.Significand,a.Exponent)};
            Assert.AreEqual(Packed(expected),Number(negated.Result));
        }
    }

    [TestMethod]
    public void MalformedOperandsAndConversionTrapsPreserveDestinationAndFaultingPc()
    {
        foreach(string op in new[]{"FADD r0, r1, r2, EvenRank","FCHK r1","FCLASS r0, r1, nan","FTOI r0, r1"})
        {
            var image=new TernaryVmAssembler().Assemble($"LI r0, 17\nLI r1, 0\nFLI r2, nan\n{op}\nHALT");
            int fault=image.Words.Select((w,i)=>(w,i)).Single(p=>TernaryVmInstructionCodec.Decode(p.w,2).Opcode==TernaryVmOpcode.Float).i;
            var machine=new TernaryVmMachine(image);
            var result=machine.Run(200);
            Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding,result.Snapshot.Trap);
            Assert.AreEqual(new BigInteger(17),Number(result.Result));
            Assert.AreEqual(fault,result.Snapshot.ProgramCounter);
            Assert.AreEqual(result.Snapshot.MachineSteps,machine.Step().MachineSteps);
        }
        var rightInvalid=Execute("FADD r2, r1, r2, EvenRank",Packed(TernaryFloat.NaN(Format)),0,2);
        Assert.AreEqual(TernaryVmTrap.InvalidFloatEncoding,rightInvalid.Snapshot.Trap);
        Assert.AreEqual(BigInteger.Zero,Number(rightInvalid.Snapshot.Registers[2]));
        foreach(var a in new[]{TernaryFloat.NaN(Format),TernaryFloat.PositiveInfinity(Format),
            TernaryFloat.Finite(Format,Format.H,Format.Emax)})
        {
            var result=Execute("FTOI r1, r1",Packed(a),dest:1);
            Assert.AreEqual(Packed(a),Number(result.Snapshot.Registers[1]));
        }
    }

    [TestMethod]
    public void AssemblyLiteralsLabelsMetricsAndBudgetResumeWorkTogether()
    {
        var image=new TernaryVmAssembler().Assemble("""
            BR start
            FLI r0, 1e-400, EvenRank
            start:
            FLI r1, 1, EvenRank
            FLI r2, 3, EvenRank
            FDIV r0, r1, r2, EvenRank
            FADD r0, r0, r0, EvenRank
            FDIV r1, r1, r2, EvenRank
            FADD r0, r0, r1, EvenRank
            FCHK r0
            HALT
            """);
        Assert.AreEqual(2,image.Version);
        var machine=new TernaryVmMachine(image);
        var stopped=machine.Run(1);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit,stopped.StopReason);
        Assert.IsNull(stopped.Snapshot.Trap);
        var result=machine.Run(1000);
        Assert.AreEqual(TernaryVmStopReason.Halted,result.StopReason);
        Assert.AreEqual(Packed(F(1)),Number(result.Result));
        Assert.IsGreaterThan(0L,result.FloatMetrics.DivisionSubtractions);
        foreach(string text in new[]{"FLI r0, 1","FLI r0, nan, EvenRank","FADD r0, r1, r2","FLI r0, 1e99999, EvenRank",
            "FLI r0, 1.2.3, EvenRank","ITOF r0, r1, 7","FCMP r0, r1, r2, unknown"})
            Assert.ThrowsExactly<FormatException>(()=>new TernaryVmAssembler().Assemble(text));
        Assert.ThrowsExactly<FormatException>(()=>new TernaryVmAssembler().Assemble("FLI r0, 0, EvenRank\nHALT",1));
        Assert.AreEqual(1,new TernaryVmAssembler().Assemble("HALT").Version);
        Assert.AreEqual(2,new TernaryVmAssembler().Assemble("FLI r0, nan\nHALT").Version);
    }
}
