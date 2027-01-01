using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;
namespace Tir.Tests;
/// <summary>Contains tritwise behavior and validates the documented test or verification contract.</summary>
[TestClass]
public sealed class TritwiseTests
{
    // Rows are left=-1,0,+1; columns are right=-1,0,+1.
    private static readonly int[][] Tables = [
        [-1,-1,-1, -1,0,0, -1,0,1], [ -1,0,1, 0,0,1, 1,1,1],
        [-1,0,1, 0,0,0, 1,0,-1], [-1,0,0, 0,0,0, 0,0,1],
        [1,-1,0, -1,0,1, 0,1,-1], [1,0,-1, 0,0,0, -1,0,1],
        [1,1,1, 0,0,1, -1,0,1]];
    private static readonly string[] Names = ["min","max","xor","cons","sum","mul","imp"];
    /// <summary>Verifies p behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="kind">The kind the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirProgram P(TirType type,TritwiseKind kind,BigInteger a,BigInteger b) => new("entry",type,new Dictionary<string,TirBlock>
    {
        ["entry"] = new([], [new ConstOp("%a",new(type,a)),new ConstOp("%b",new(type,b)),new TritwiseOp("%r",type,kind,"%a","%b")],new Return("%r"))
    });
    /// <summary>Verifies all single digit truth tables match text and object paths behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void AllSingleDigitTruthTablesMatchTextAndObjectPaths()
    {
        for(int kind=0;kind<Tables.Length;kind++) for(int a=-1;a<=1;a++) for(int b=-1;b<=1;b++)
        {
            var expected=new TirValue(TirType.Trit,Tables[kind][(a+1)*3+b+1]);
            Assert.AreEqual(expected,new TirInterpreter().Run(P(TirType.Trit,(TritwiseKind)kind,a,b)));
            var text=$"func @f() -> trit {{entry: %a: trit = const {a} %b: trit = const {b} %r: trit = trit.{Names[kind]} %a, %b ret %r}}";
            Assert.AreEqual(expected,new TirInterpreter().Run(TirParser.ParseAndValidate(text)));
        }
    }
    /// <summary>Verifies generated digit vectors match independent tables at every width behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void GeneratedDigitVectorsMatchIndependentTablesAtEveryWidth()
    {
        var random=new CorrectnessSupport.Generator(0x54524954);
        for(int width=1;width<=256;width++) for(int kind=0;kind<Tables.Length;kind++)
        {
            BigInteger a=0,b=0,expected=0;
            for(int i=0;i<width;i++)
            {
                int x=(int)(random.Next()%3)-1,y=(int)(random.Next()%3)-1;
                a=a*3+x;b=b*3+y;expected=expected*3+Tables[kind][(x+1)*3+y+1];
            }
            Assert.AreEqual(expected,new TirInterpreter().Run(P(TirType.Ti(width),(TritwiseKind)kind,a,b)).Number,$"width={width}, kind={kind}, a={a}, b={b}");
        }
    }
    /// <summary>Verifies carry free sum and numerical min are distinct behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void CarryFreeSumAndNumericalMinAreDistinct()
    {
        Assert.AreEqual(-BigInteger.One,new TirInterpreter().Run(P(TirType.Ti(2),TritwiseKind.Sum,1,1)).Number);
        // 2=(+,-), 1=(0,+): digitwise minimum=(0,-)=-1, numerical minimum=1.
        Assert.AreEqual(-BigInteger.One,new TirInterpreter().Run(P(TirType.Ti(2),TritwiseKind.Min,2,1)).Number);
    }
    /// <summary>Verifies negation for trit and wide integers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NegationForTritAndWideIntegers()
    {
        foreach(var type in new[]{TirType.Trit,TirType.Ti(1),TirType.Ti(256)})
        {
            var p=P(type,TritwiseKind.Sum,type.MaxValue,0);
            var block=p.Blocks["entry"];
            p=p with {Blocks=new Dictionary<string,TirBlock>{["entry"]=block with {Instructions=[..block.Instructions.Take(2),new TritwiseNegOp("%r",type,"%a")]}}};
            Assert.AreEqual(-type.MaxValue,new TirInterpreter().Run(p).Number);
        }
    }
    /// <summary>Verifies invalid types names and operation are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void InvalidTypesNamesAndOperationAreRejected()
    {
        foreach(var kind in Enum.GetValues<TritwiseKind>())
        {
            var p=P(TirType.Trit,kind,0,0);var block=p.Blocks["entry"];
            var bad=p with {Blocks=new Dictionary<string,TirBlock>{["entry"]=block with {Instructions=[block.Instructions[0],new ConstOp("%b",new(TirType.Ti(1),0)),block.Instructions[2]]}}};
            Assert.AreEqual("TypeMismatch",Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(bad)).Code);
        }
        Assert.AreEqual("UnknownOperation",Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(P(TirType.Trit,(TritwiseKind)999,0,0))).Code);
        var text="func @f() -> trit {entry: %a: trit = const 0 %r: trit = trit.sum %a, %missing ret %r}";
        Assert.AreEqual("UndefinedValue",Assert.ThrowsExactly<TirValidationException>(()=>TirParser.ParseAndValidate(text)).Code);
        Assert.ThrowsExactly<TirParseException>(()=>TirParser.Parse(text.Replace("%a, %missing","%a")));
    }
}
