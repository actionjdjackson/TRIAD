using System.Globalization;
using Triad.Architecture;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using Triad.TernaryVm.M1;
using static Triad.TernaryVm.TernaryVmOpcode;

namespace TernaryVm.Tests;
/// <summary>Contains m1 float execution behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1FloatExecutionTests
{
    /// <summary>Verifies encode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <param name="imm">The imm the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static TritNumber Encode(TernaryVmOpcode op,int d=0,int a=0,int b=0,long imm=0) =>
        TernaryVmInstructionCodec.Encode(new(op,d,a,b,imm));
    /// <summary>Verifies float word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="fn">The fn the scenario value supplied by this test or contract helper.</param>
    /// <param name="format">The format the scenario value supplied by this test or contract helper.</param>
    /// <param name="mode">The mode the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static TritNumber FloatWord(int fn,int format,int mode,int d=0,int a=1,int b=0) =>
        TernaryVmInstructionCodec.Encode(new(Float,d,a,b,FloatFunction:(TernaryVmFloatFunction)fn,Mode:mode,FloatFormatId:format));
    /// <summary>Verifies materialize behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="register">The register the scenario value supplied by this test or contract helper.</param>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // Construct the full 27-trit raw constant through real LI/MUL3/ADDI words.
    internal static IEnumerable<TritNumber> Materialize(int register,long word)
    {
        string digits=TernaryVmInteger.FromInt64(word).ToString();
        yield return Encode(LoadImmediate,register,imm:TernaryVmInteger.ToInt64(TritNumber.Parse(digits[..22])));
        foreach(char digit in digits[22..])
        {
            yield return Encode(MultiplyByThree,register,register);
            if(digit!='0') yield return Encode(AddImmediate,register,register,imm:digit=='+'?1:-1);
        }
    }
    /// <summary>Verifies image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="words">The words the scenario value supplied by this test or contract helper.</param>
    /// <param name="result">The result the scenario value supplied by this test or contract helper.</param>
    /// <param name="entry">The entry the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static string Image(IEnumerable<TritNumber> words,string? result=null,int entry=0)
    {
        var lines=words.Select(w=>w.ToString()).ToArray();
        return $"TRIADVM 5\nprofile M1\nentry {entry}\n"+(result is null?"":$"result {result}\n")+
            $"words {lines.Length}\n"+string.Join('\n',lines)+"\n";
    }
    /// <summary>Verifies load behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <param name="pid">The pid the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ContextMemory Load(M1MemoryKernel k,IEnumerable<TritNumber> code,long budget=10000,int pid=1)
    {
        Assert.AreEqual(M1MemoryStatus.Success,k.TryLoad(pid,Image(code),out var c));
        Assert.IsNotNull(c);
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRegister(c,M1ProcessorMode.User,1,budget));
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TrySchedule(c));
        return c;
    }
    /// <summary>Verifies obs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ProcessorObservation Obs(M1MemoryKernel k,M1ContextMemory c)=>M1ProcessorTests.Observe(k.Processor,c);
    /// <summary>Verifies independent scalar oracle and digit alu match actual encoded word programs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IndependentScalarOracleAndDigitAluMatchActualEncodedWordPrograms()
    {
        int rows=0;
        foreach(string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory,"m1g-b2a-vectors.tsv")))
        {
            string[] fields=line.Split('\t');
            // Executes a local helper step used by the surrounding test scenario.
                        long N(int i)=>long.Parse(fields[i],CultureInfo.InvariantCulture);
            int fmt=(int)N(0),fn=(int)N(1),mode=(int)N(2);
            long a=N(3),b=N(4),result=N(6);
            var status=Enum.Parse<M1ExecutionStatus>(fields[5]);
            bool binary=fn is 1 or 2 or 3 or 4 or 6;
            int dest=fn==10?0:rows%3;
            var initialization=new List<TritNumber>{Encode(LoadImmediate,0,imm:37)};
            initialization.AddRange(Materialize(1,a));
            initialization.AddRange(Materialize(2,b));
            TritNumber[] code=[..initialization,FloatWord(fn,fmt,mode,dest,1,binary?2:0),Encode(Halt)];
            var k=new M1MemoryKernel(729);
            var c=Load(k,code);
            var p=k.Processor;
            for(int i=0;i<initialization.Count;i++) Assert.AreEqual(M1ExecutionStatus.Success,p.TryStep());
            var before=Obs(k,c);
            string label=$"row={rows} fmt={fmt} fn={fn} mode={mode} a={a} b={b}";
            Assert.AreEqual(status,p.TryStep(),label);
            var actual=Obs(k,c);
            long[] expected=before.Registers.Select(r=>r.Word).ToArray();
            if(status==M1ExecutionStatus.Success&&fn!=10) expected[dest]=result;
            CollectionAssert.AreEqual(expected,actual.Registers.Select(r=>r.Word).ToArray(),label);
            Assert.AreEqual(before.Steps+1,actual.Steps,label);
            Assert.AreEqual(before.Sp,actual.Sp,label);
            Assert.IsTrue(actual.Registers.All(r=>!r.Tagged&&!r.Owned),label);
            Assert.AreEqual(1,k.CommittedPages,label);
            Assert.AreEqual(1,k.ResidentPages,label);
            if(status==M1ExecutionStatus.Success)
            {
                Assert.IsNull(actual.Fault,label);
                Assert.AreEqual(before.Pc+1,actual.Pc,label);
                Assert.AreEqual(M1ExecutionStatus.Success,p.TryRun(),label);
                Assert.IsTrue(Obs(k,c).Halted,label);
            }
            else
            {
                Assert.AreEqual(new M1Fault(status,before.Pc,before.Pc+1),actual.Fault,label);
                Assert.AreEqual(before.Pc,actual.Pc,label);
                Assert.AreEqual(M1ExecutionStatus.ContextStopped,p.TryRun(),label);
            }

            // The independently implemented trit-level ALU/VM is a second
            // control. Its v4 arithmetic/encoding is unchanged by this patch.
            var legacy=new TernaryVmMachine(new TernaryVmImage(code,version:4)).Run(1000);
            Assert.AreEqual(status==M1ExecutionStatus.Success?TernaryVmStopReason.Halted:TernaryVmStopReason.Trapped,
                legacy.StopReason,label);
            Assert.AreEqual(status==M1ExecutionStatus.Success?null:status.ToString(),legacy.Snapshot.Trap?.ToString(),label);
            CollectionAssert.AreEqual(expected,legacy.Snapshot.Registers.Select(TernaryVmInteger.ToInt64).ToArray(),label);
            Assert.AreEqual(Obs(k,c).Steps,legacy.Snapshot.MachineSteps,label);
            Assert.AreEqual(Obs(k,c).Pc,(long)legacy.Snapshot.ProgramCounter,label);
            k.ValidateInvariants();
            k.Exit(1,c);
            Assert.AreEqual(0,k.CommittedPages,label);
            rows++;
        }
        Assert.AreEqual(2270,rows);
    }
    /// <summary>Verifies replace behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <param name="start">The start the scenario value supplied by this test or contract helper.</param>
    /// <param name="field">The field the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Replace(TritNumber word,int start,string field)
    {
        string text=word.ToString();
        return TritNumber.Parse(text[..start]+field+text[(start+field.Length)..]);
    }
    /// <summary>Verifies decode rejects reserved functions formats modes and unused fields before operands behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DecodeRejectsReservedFunctionsFormatsModesAndUnusedFieldsBeforeOperands()
    {
        var add=FloatWord(1,0,0,0,1,2);
        var check=FloatWord(10,0,0);
        var negate=FloatWord(5,0,0);
        var classify=FloatWord(7,1,5);
        (TritNumber Word,M1ExecutionStatus Status)[] cases=[
            (Replace(add,3,"000"),M1ExecutionStatus.InvalidOpcode), // function 13
            (Replace(add,3,"00+"),M1ExecutionStatus.InvalidOpcode), // complex 14
            (Replace(add,3,"---"),M1ExecutionStatus.InvalidOpcode), // function 0
            (Replace(add,14,"-"),M1ExecutionStatus.InvalidEncoding),
            (Replace(add,26,"+"),M1ExecutionStatus.InvalidEncoding),
            (Replace(add,12,"++"),M1ExecutionStatus.InvalidEncoding), // mode 8
            (Replace(negate,10,"0+"),M1ExecutionStatus.InvalidEncoding),
            (Replace(negate,12,"-0"),M1ExecutionStatus.InvalidEncoding), // mode 1
            (Replace(check,6,"0-"),M1ExecutionStatus.InvalidEncoding),
            (Replace(classify,12,"+-"),M1ExecutionStatus.InvalidEncoding) // mode 6
        ];
        var k=new M1MemoryKernel();
        var c=Load(k,[..cases.Select(x=>x.Word),Encode(Halt)]);
        foreach(var (word,status) in cases)
        {
            var before=Obs(k,c);
            Assert.AreEqual(status,k.Processor.TryStep(),word.ToString());
            var after=Obs(k,c);
            CollectionAssert.AreEqual(before.Registers.ToArray(),after.Registers.ToArray());
            Assert.AreEqual(before.Steps+1,after.Steps);
            Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRecover(c,M1Recovery.Continue));
        }
        Assert.AreEqual(M1ExecutionStatus.Success,k.Processor.TryRun());
        k.ValidateInvariants();
    }
    /// <summary>Verifies float operations preserve owner authority and source first failure behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FloatOperationsPreserveOwnerAuthorityAndSourceFirstFailure()
    {
        var k=new M1MemoryKernel();
        long one=3_486_784_401L; // 3^20, canonical precision-format one
        TritNumber[] setup=[..Materialize(1,one)];
        var c=Load(k,[..setup,FloatWord(1,0,0,3,0,2),FloatWord(1,0,0,3,1,2),
            FloatWord(5,0,0,2,1),FloatWord(8,0,0,0,2),FloatWord(10,0,0,0,2),
            Encode(Move,4,2),FloatWord(8,0,0,4,4),Encode(Halt)]);
        var p=k.Processor;
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryInstall(new(25,729,1,1),out var owner));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryMoveOwnerIn(2,ref owner));
        for(int i=0;i<setup.Length;i++) Assert.AreEqual(M1ExecutionStatus.Success,p.TryStep());
        var original=Obs(k,c).Registers[2];
        foreach(var status in new[]{M1ExecutionStatus.InvalidFloatEncoding,M1ExecutionStatus.AccessDenied,
            M1ExecutionStatus.OwnershipViolation,M1ExecutionStatus.AccessDenied,M1ExecutionStatus.AccessDenied})
        {
            var before=Obs(k,c);
            Assert.AreEqual(status,p.TryStep());
            CollectionAssert.AreEqual(before.Registers.ToArray(),Obs(k,c).Registers.ToArray());
            Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(c,M1Recovery.Continue));
        }
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryStep());
        Assert.IsTrue(Obs(k,c).Registers[4].Tagged);
        Assert.IsFalse(Obs(k,c).Registers[4].Owned);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryStep());
        Assert.IsFalse(Obs(k,c).Registers[4].Tagged);
        Assert.AreEqual(original,Obs(k,c).Registers[2]);
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRun());
        k.Exit(1,c);
        k.ValidateInvariants();
        Assert.AreEqual(0,k.CommittedPages);
    }
    /// <summary>Verifies demand zero is not float zero and stack spills preserve canonical word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DemandZeroIsNotFloatZeroAndStackSpillsPreserveCanonicalWord()
    {
        var k=new M1MemoryKernel(2*729);
        long zero=-364L*10_460_353_203L;
        var words=new List<TritNumber>{Encode(AdjustStack,imm:-1),Encode(LoadStack,1),FloatWord(10,0,0,0,1)};
        words.AddRange(Materialize(1,zero));
        words.AddRange([Encode(StoreStack,1),Encode(LoadStack,2),FloatWord(10,0,0,0,2),
            FloatWord(7,0,3,0,2),Encode(AdjustStack,imm:1),Encode(Halt)]);
        var c=Load(k,words);
        var p=k.Processor;
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryStep());
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryStep());
        Assert.AreEqual(1,k.ResidentPages); // stack demand-zero read
        Assert.AreEqual(M1ExecutionStatus.InvalidFloatEncoding,p.TryStep());
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRecover(c,M1Recovery.Continue));
        Assert.AreEqual(M1ExecutionStatus.Success,p.TryRun());
        var o=Obs(k,c);
        Assert.AreEqual(zero,o.Registers[2].Word);
        Assert.AreEqual(1L,o.Registers[0].Word);
        Assert.AreEqual(ExpandedMemoryGeometry.LogicalWords,o.Sp);
        Assert.AreEqual(1,k.CommittedPages);
        Assert.AreEqual(1,k.ResidentPages);
        k.ValidateInvariants();
    }
}
