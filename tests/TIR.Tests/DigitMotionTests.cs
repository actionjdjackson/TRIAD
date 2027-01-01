using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains digit motion behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class DigitMotionTests
{
    /// <summary>Verifies program behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="inputType">The input type the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="resultType">The result type the scenario value supplied by this test or contract helper.</param>
    /// <param name="digit">The digit the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirProgram Program(TirType inputType, BigInteger value, BigInteger count, TirInstruction op, TirType? resultType = null, int digit = 0) =>
        new("entry", resultType ?? inputType, new Dictionary<string,TirBlock>
        {
            ["entry"] = new([], [new ConstOp("%v",new(inputType,value)),new ConstOp("%count",new(TirType.Ti(256),count)),
                new ConstOp("%digit",new(TirType.Trit,digit)),op],new Return("%r"))
        });
    /// <summary>Verifies shift behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    /// <param name="kind">The kind the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue Shift(TirType type, BigInteger value, BigInteger count, TritShiftKind kind) =>
        new TirInterpreter().Run(Program(type,value,count,new TritShiftOp("%r",type,kind,"%v","%count")));
    /// <summary>Verifies encode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="digits">The digits the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static BigInteger Encode(IEnumerable<int> digits)
    {
        BigInteger result=0, place=1;
        foreach(int digit in digits) { result+=digit*place; place*=3; }
        return result;
    }
    /// <summary>Verifies extract behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="index">The index the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue Extract(TirType type, BigInteger value, BigInteger index) =>
        new TirInterpreter().Run(Program(type,value,index,new TritExtractOp("%r","%v","%count"),TirType.Trit));
    /// <summary>Verifies insert behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="index">The index the scenario value supplied by this test or contract helper.</param>
    /// <param name="digit">The digit the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue Insert(TirType type, BigInteger value, BigInteger index, int digit) =>
        new TirInterpreter().Run(Program(type,value,index,new TritInsertOp("%r",type,"%v","%count","%digit"),digit:digit));
    /// <summary>Verifies motion matches independent digit arrays for every width behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MotionMatchesIndependentDigitArraysForEveryWidth()
    {
        var random=new CorrectnessSupport.Generator(0x4449474D);
        TirType[] types=[TirType.Trit,..Enumerable.Range(1,256).Select(TirType.Ti)];
        foreach(var type in types)
        {
            int width=type.Width;
            int[] digits=Enumerable.Range(0,width).Select(_=>(int)(random.Next()%3)-1).ToArray();
            var value=Encode(digits);
            BigInteger[] counts=[0,1,width-1,width,width+1,BigInteger.Pow(3,200)];
            foreach(var count in counts)
            {
                int rotate=(int)(count%width);
                var left=Enumerable.Range(0,width).Select(i=>digits[(i-rotate+width)%width]);
                var right=Enumerable.Range(0,width).Select(i=>digits[(i+rotate)%width]);
                Assert.AreEqual(Encode(left),Shift(type,value,count,TritShiftKind.RotateLeft).Number,$"left width={width}, count={count}");
                Assert.AreEqual(Encode(right),Shift(type,value,count,TritShiftKind.RotateRight).Number,$"right width={width}, count={count}");
                var roundTrip=Shift(type,Shift(type,value,count,TritShiftKind.RotateLeft).Number,count,TritShiftKind.RotateRight);
                Assert.AreEqual(new TirValue(type,value),roundTrip);
                int shift=(int)BigInteger.Min(count,width);
                Assert.AreEqual(Encode(digits.Skip(shift)),Shift(type,value,count,TritShiftKind.Right).Number);
                if(digits.Skip(width-shift).Any(d=>d!=0))
                    Assert.ThrowsExactly<OverflowException>(()=>Shift(type,value,count,TritShiftKind.LeftChecked));
                else
                    Assert.AreEqual(Encode(Enumerable.Repeat(0,shift).Concat(digits.Take(width-shift))),Shift(type,value,count,TritShiftKind.LeftChecked).Number);
            }
        }
    }
    /// <summary>Verifies extraction insertion match digits and round trip at every position behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExtractionInsertionMatchDigitsAndRoundTripAtEveryPosition()
    {
        var random=new CorrectnessSupport.Generator(0x494E5345);
        TirType[] types=[TirType.Trit,..Enumerable.Range(1,256).Select(TirType.Ti)];
        foreach(var type in types)
        {
            int[] digits=Enumerable.Range(0,type.Width).Select(_=>(int)(random.Next()%3)-1).ToArray();
            var value=Encode(digits);
            for(int index=0;index<type.Width;index++)
            {
                Assert.AreEqual(new TirValue(TirType.Trit,digits[index]),Extract(type,value,index));
                int replacement=(index%3)-1;
                int[] changed=(int[])digits.Clone(); changed[index]=replacement;
                var inserted=Insert(type,value,index,replacement);
                Assert.AreEqual(new TirValue(type,Encode(changed)),inserted);
                Assert.AreEqual(new TirValue(TirType.Trit,replacement),Extract(type,inserted.Number,index));
                Assert.AreEqual(new TirValue(type,value),Insert(type,inserted.Number,index,digits[index]));
            }
        }
    }
    /// <summary>Verifies digit ordering and right shift are not truncating division behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DigitOrderingAndRightShiftAreNotTruncatingDivision()
    {
        var type=TirType.Ti(3); // 7 = (+,-,+), high to low.
        Assert.AreEqual(BigInteger.One,Extract(type,7,0).Number);
        Assert.AreEqual(-BigInteger.One,Extract(type,7,1).Number);
        Assert.AreEqual(BigInteger.One,Extract(type,7,2).Number);
        Assert.AreEqual(new BigInteger(7),Insert(type,7,1,-1).Number); // same digit preserves 7
        Assert.AreEqual(BigInteger.One,Shift(type,2,1,TritShiftKind.Right).Number);
        Assert.AreEqual(-BigInteger.One,Shift(type,-2,1,TritShiftKind.Right).Number);
        Assert.AreEqual(new BigInteger(-5),Shift(type,7,1,TritShiftKind.RotateLeft).Number);
        Assert.AreEqual(new BigInteger(11),Shift(type,7,1,TritShiftKind.RotateRight).Number);
    }
    /// <summary>Verifies negative counts and bad indices trap without narrowing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NegativeCountsAndBadIndicesTrapWithoutNarrowing()
    {
        var type=TirType.Ti(3);
        foreach(var kind in Enum.GetValues<TritShiftKind>())
        {
            var p=Program(type,1,-1,new TritShiftOp("%r",type,kind,"%v","%count"));
            TirValidator.Validate(p);
            Assert.AreEqual("InvalidDigitCount",Assert.ThrowsExactly<DigitTrapException>(()=>new TirInterpreter().Run(p)).Code);
        }
        foreach(var index in new BigInteger[]{-1,3,BigInteger.Pow(3,200)})
        {
            Assert.AreEqual("DigitIndexOutOfBounds",Assert.ThrowsExactly<DigitTrapException>(()=>Extract(type,0,index)).Code);
            Assert.AreEqual("DigitIndexOutOfBounds",Assert.ThrowsExactly<DigitTrapException>(()=>Insert(type,0,index,1)).Code);
        }
        Assert.AreEqual(BigInteger.Zero,Shift(type,0,BigInteger.Pow(3,200),TritShiftKind.LeftChecked).Number);
        Assert.ThrowsExactly<OverflowException>(()=>Shift(type,1,BigInteger.Pow(3,200),TritShiftKind.LeftChecked));
    }
    /// <summary>Verifies parser understands motion behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("tshl.checked",21)] [DataRow("tshr",2)] [DataRow("trol",-5)] [DataRow("tror",11)]
    public void ParserUnderstandsMotion(string op,int expected)
    {
        string type=op=="tshl.checked"?"ti<4>":"ti<3>";
        var text=$"func @f() -> {type} {{entry: %v: {type} = const 7 %n: ti<3> = const 1 %r: {type} = {op} %v, %n ret %r}}";
        Assert.AreEqual(new BigInteger(expected),new TirInterpreter().Run(TirParser.ParseAndValidate(text)).Number);
    }
    /// <summary>Verifies parser extract and insert behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ParserExtractAndInsert()
    {
        const string text="func @f() -> ti<3> {entry: %v: ti<3> = const 7 %i: ti<3> = const 1 %d: trit = trit.extract %v, %i %r: ti<3> = trit.insert %v, %i, %d ret %r}";
        Assert.AreEqual(new BigInteger(7),new TirInterpreter().Run(TirParser.ParseAndValidate(text)).Number);
        Assert.ThrowsExactly<TirParseException>(()=>TirParser.Parse(text.Replace("%d: trit", "%d: ti<1>")));
        Assert.ThrowsExactly<TirParseException>(()=>TirParser.Parse(text.Replace("%v, %i, %d", "%v, %i")));
    }
    /// <summary>Verifies invalid signatures and names are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidSignaturesAndNamesAreRejected()
    {
        var type=TirType.Ti(3);
        (TirInstruction Op,string Code)[] cases=[
            (new TritShiftOp("%r",type,(TritShiftKind)99,"%v","%count"),"UnknownOperation"),
            (new TritShiftOp("%r",type,TritShiftKind.Right,"%v","%digit"),"TypeMismatch"),
            (new TritShiftOp("%r",TirType.Ti(4),TritShiftKind.Right,"%v","%count"),"TypeMismatch"),
            (new TritShiftOp("%r",type,TritShiftKind.Right,"%missing","%count"),"UndefinedValue"),
            (new TritShiftOp("%r",type,TritShiftKind.Right,"%v","%missing"),"UndefinedValue"),
            (new TritExtractOp("%r","%v","%digit"),"TypeMismatch"),
            (new TritExtractOp("%r","%missing","%count"),"UndefinedValue"),
            (new TritExtractOp("%r","%v","%missing"),"UndefinedValue"),
            (new TritInsertOp("%r",type,"%v","%count","%v"),"TypeMismatch"),
            (new TritInsertOp("%r",type,"%v","%digit","%digit"),"TypeMismatch"),
            (new TritInsertOp("%r",TirType.Ti(4),"%v","%count","%digit"),"TypeMismatch"),
            (new TritInsertOp("%r",type,"%v","%count","%missing"),"UndefinedValue"),
            (new TritInsertOp("%r",type,"%r","%count","%digit"),"UseBeforeDefinition"),
            (new TritInsertOp("%v",type,"%v","%count","%digit"),"DuplicateDefinition")];
        foreach(var (op,code) in cases)
            Assert.AreEqual(code,Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(Program(type,0,0,op))).Code);
    }
    /// <summary>Verifies insert and extract refresh on loop visits behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InsertAndExtractRefreshOnLoopVisits()
    {
        const string text = """
            func @digits() -> ti<3> {
            entry:
              %zero: ti<3> = const 0
              %one: ti<3> = const 1
              %width: ti<3> = const 3
              %digit: trit = const 1
              br loop(%zero, %zero)
            loop(%value: ti<3>, %index: ti<3>):
              %updated: ti<3> = trit.insert %value, %index, %digit
              %read: trit = trit.extract %updated, %index
              %step: ti<3> = tconvert.checked %read
              %next: ti<3> = tadd.checked %index, %step
              %c: trit = tcmp3 %next, %width
              switch3 %c, loop(%updated, %next), exit(%updated), exit(%updated)
            exit(%answer: ti<3>):
              ret %answer
            }
            """;
        Assert.AreEqual(new BigInteger(13),new TirInterpreter().Run(TirParser.ParseAndValidate(text)).Number);
    }
    /// <summary>Verifies each instruction consumes one step behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EachInstructionConsumesOneStep()
    {
        var type=TirType.Ti(3);
        foreach(var op in new TirInstruction[]{new TritShiftOp("%r",type,TritShiftKind.Right,"%v","%count"),
            new TritInsertOp("%r",type,"%v","%count","%digit"),new TritExtractOp("%r","%v","%count")})
        {
            var p=Program(type,0,0,op,op is TritExtractOp?TirType.Trit:type);
            new TirInterpreter().Run(p,5);
            Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>new TirInterpreter().Run(p,4));
        }
    }
}
