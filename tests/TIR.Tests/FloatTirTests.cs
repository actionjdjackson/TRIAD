using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains float tir behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class FloatTirTests
{
    /// <summary>Verifies p behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirProgram P(string body,string type="tf<2,2>")=>TirParser.Parse($"func @f() -> {type} {{entry: {body}}}");
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="steps">The steps the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue Run(string body,string type="tf<2,2>",int steps=100)=>new TirInterpreter().Run(P(body,type),steps);
    /// <summary>Verifies setup behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Setup(string a="1, 3, evenrank",string b="1, 3, evenrank")=>$"%a: tf<2,2> = fconst {a} %b: tf<2,2> = fconst {b} ";
    /// <summary>Verifies exact thirds example produces one and distinct typed value behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ExactThirdsExampleProducesOneAndDistinctTypedValue()
    {
        var text=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"examples","float-thirds.tir"));
        var p=TirParser.Parse(text);
        var result=new TirInterpreter().Run(p);
        Assert.AreEqual(TirType.Tf(18,9),result.Type);
        Assert.AreEqual(0,result.Float!.ToExactRational().CompareTo(Rational.FromInteger(1)));
        Assert.AreEqual("1",result.DisplayValue());
        Assert.ThrowsExactly<InvalidOperationException>(()=>result.Number);
        Assert.AreEqual(result,new TirInterpreter().Run(TirValidator.Validate(p)));
        Assert.AreEqual(result.GetHashCode(),new TirInterpreter().Run(p).GetHashCode());
        foreach(var emit in new Func<TirProgram,string>[] {p=>R2RBackend.Emit(p),p=>NativeRebel6Backend.Emit(p),p=>MacOSArm64Backend.EmitC(p)})
            Assert.ThrowsExactly<NotSupportedException>(()=>emit(p));
    }
    /// <summary>Verifies each arithmetic instruction matches reference and ties differ behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void EachArithmeticInstructionMatchesReferenceAndTiesDiffer()
    {
        Func<TernaryFloat,TernaryFloat,TieMode,TernaryFloat>[] funcs=[FloatArithmetic.Add,FloatArithmetic.Subtract,FloatArithmetic.Multiply,FloatArithmetic.Divide];
        string[] ops=["fadd","fsub","fmul","fdiv"];
        string[] constants=["-36, 1, evenrank","-1, 3, evenrank","0, 1, evenrank","1, 3, evenrank","36, 1, evenrank","nan","pinf","ninf"];
        for(int i=0;i<ops.Length;i++)foreach(string a in constants)foreach(string b in constants)foreach(var mode in Enum.GetValues<TieMode>())
        {
            var av=Run($"%v: tf<2,2> = fconst {a} ret %v").Float!;
            var bv=Run($"%v: tf<2,2> = fconst {b} ret %v").Float!;
            string rounding=mode==TieMode.EvenRank?"evenrank":"towardzero";
            var actual=Run(Setup(a,b)+$"%r: tf<2,2> = {ops[i]} %a, %b, {rounding} ret %r");
            Assert.AreEqual(TirValue.FromFloat(TirType.Tf(2,2),funcs[i](av,bv,mode)),actual);
        }
        Assert.AreEqual("6",Run(Setup("4, 1, evenrank","1, 1, evenrank")+"%r: tf<2,2> = fadd %a, %b, evenrank ret %r").DisplayValue());
        Assert.AreEqual("4",Run(Setup("4, 1, evenrank","1, 1, evenrank")+"%r: tf<2,2> = fadd %a, %b, towardzero ret %r").DisplayValue());
    }
    /// <summary>Verifies predicates have explicit unordered semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void PredicatesHaveExplicitUnorderedSemantics()
    {
        string[] constants=["ninf","-1, 1, evenrank","0, 1, evenrank","1, 1, evenrank","pinf","nan"];
        string[] predicates=["eq","ne","lt","le","gt","ge","ord","uno"];
        for(int a=0;a<constants.Length;a++)for(int b=0;b<constants.Length;b++)foreach(string op in predicates)
        {
            bool unordered=a==5||b==5;
            bool expected=op switch {"eq"=>!unordered&&a==b,"ne"=>unordered||a!=b,"lt"=>!unordered&&a<b,"le"=>!unordered&&a<=b,"gt"=>!unordered&&a>b,"ge"=>!unordered&&a>=b,"ord"=>!unordered,_=>unordered};
            Assert.AreEqual(new BigInteger(expected?1:0),Run(Setup(constants[a],constants[b])+$"%r: bool = fcmp.{op} %a, %b ret %r","bool").Number);
        }
    }
    /// <summary>Verifies classification and conversions preserve kinds and check ranges behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ClassificationAndConversionsPreserveKindsAndCheckRanges()
    {
        foreach(var (value,classes) in new[]{("nan","nan"),("pinf","inf"),("ninf","inf"),("0, 1, evenrank","finite zero"),("1, 243, evenrank","finite subnormal"),("1, 1, evenrank","finite normal")})
        foreach(string classification in new[]{"nan","inf","finite","zero","subnormal","normal"})
            Assert.AreEqual(new BigInteger(classes.Split(' ').Contains(classification)?1:0),Run($"%f: tf<2,2> = fconst {value} %r: bool = fis.{classification} %f ret %r","bool").Number);
        Assert.AreEqual("-2",Run("%a: tf<3,2> = fconst -7, 3, evenrank %r: ti<12> = ftoi.checked %a ret %r","ti<12>").DisplayValue());
        Assert.AreEqual("6",Run("%a: ti<12> = const 5 %r: tf<2,2> = itof %a, evenrank ret %r").DisplayValue());
        Assert.AreEqual("4",Run("%a: tf<3,2> = fconst 5, 1, evenrank %r: tf<2,2> = fconvert %a, towardzero ret %r").DisplayValue());
        Assert.AreEqual("nan",Run("%a: tf<3,2> = fconst nan %r: tf<2,2> = fconvert %a, evenrank ret %r").DisplayValue());
        Assert.ThrowsExactly<OverflowException>(()=>Run("%a: tf<2,2> = fconst 36, 1, evenrank %r: ti<1> = ftoi.checked %a ret %r","ti<1>"));
        foreach(string special in new[]{"nan","pinf","ninf"})
            Assert.ThrowsExactly<InvalidFloatConversionException>(()=>Run($"%a: tf<2,2> = fconst {special} %r: ti<12> = ftoi.checked %a ret %r","ti<12>"));
    }
    /// <summary>Verifies floating block parameters loops merges and selection work behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void FloatingBlockParametersLoopsMergesAndSelectionWork()
    {
        string body="""
            %third: tf<18,9> = fconst 1, 3, evenrank
            %zero: tf<18,9> = fconst 0, 1, evenrank
            %n: ti<12> = const 0 %inc: ti<12> = const 1 %end: ti<12> = const 3
            br loop(%zero, %n)
            loop(%sum: tf<18,9>, %i: ti<12>):
            %next: tf<18,9> = fadd %sum, %third, evenrank
            %j: ti<12> = tadd.checked %i, %inc %c: trit = tcmp3 %j, %end
            switch3 %c, loop(%next, %j), done(%next), done(%zero)
            done(%result: tf<18,9>): ret %result
            """;
        Assert.AreEqual("1",Run(body,"tf<18,9>").DisplayValue());
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>Run(body,"tf<18,9>",8));
        foreach(int c in new[]{-1,0,1})
        {
            string values="%a: tf<2,2> = fconst -1, 1, evenrank %b: tf<2,2> = fconst 0, 1, evenrank %d: tf<2,2> = fconst 1, 1, evenrank "+$"%c: trit = const {c} ";
            Assert.AreEqual(c.ToString(),Run(values+"switch3 %c, left, middle, right left: br join(%a) middle: br join(%b) right: br join(%d) join(%r: tf<2,2>): ret %r").DisplayValue());
            Assert.AreEqual(c.ToString(),Run(values+"%r: tf<2,2> = tselect3 %c, %a, %b, %d ret %r").DisplayValue());
        }
        Assert.AreEqual("1",Run("%c: trit = const -1 %a: tf<2,2> = fconst 1, 1, evenrank %nan: tf<2,2> = fconst nan switch3 %c, good, bad, bad good: ret %a bad: %i: ti<12> = ftoi.checked %nan ret %a").DisplayValue());
    }
    /// <summary>Verifies malformed typed programs fail before execution behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("%r: tf<2,2> = fconst 1, 0, evenrank ret %r")]
    [DataRow("%r: tf<2,2> = const 1 ret %r")]
    [DataRow("%r: ti<12> = fconst 1, 1, evenrank ret %a")]
    [DataRow("%r: tf<2,2> = fadd %a, %wide, evenrank ret %r")]
    [DataRow("%r: tf<2,2> = fadd %a, %missing, evenrank ret %r")]
    [DataRow("%r: tf<2,2> = fadd %a, %r, evenrank ret %r")]
    [DataRow("%a: tf<2,2> = fconst nan ret %a")]
    [DataRow("%r: tf<2,2> = tadd.checked %a, %a ret %r")]
    [DataRow("%r: ti<12> = tconvert.checked %a ret %a")]
    [DataRow("%r: bool = fcmp.eq %a, %wide ret %a")]
    [DataRow("%r: bool = fis.nan %integer ret %a")]
    [DataRow("%r: tf<2,2> = fconvert %integer, evenrank ret %r")]
    [DataRow("%r: tf<2,2> = itof %a, evenrank ret %r")]
    [DataRow("%r: bool = ftoi.checked %a ret %a")]
    [DataRow("br next(%a) next(%p: tf<3,2>): ret %a")]
    [DataRow("ret %integer")]
    [DataRow("switch3 %a, done, done, done done: ret %a")]
    public void MalformedTypedProgramsFailBeforeExecution(string body)
    {
        string prefix=Setup()+"%wide: tf<3,2> = fconst nan %integer: ti<12> = const 1 ";
        Assert.ThrowsExactly<TirValidationException>(()=>new TirInterpreter().Run(P(prefix+body)));
    }
    /// <summary>Verifies raw unknown operations rounding and malformed types are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void RawUnknownOperationsRoundingAndMalformedTypesAreRejected()
    {
        var type=TirType.Tf(2,2);
        TirInstruction[] bad=[new FloatConstOp("r",type,new(1,1),(TieMode)9),new FloatSpecialOp("r",type,FloatKind.Finite),new FloatBinaryOp("r",type,(FloatBinaryKind)9,"a","a",TieMode.EvenRank),new FloatCompareOp("r",(FloatPredicate)9,"a","a"),new FloatClassOp("r",(FloatClass)9,"a"),new FloatConvertOp("r",type,FloatConversion.Format,"a",(TieMode)9)];
        foreach(var op in bad)
        {
            var p=new TirProgram("entry",type,new Dictionary<string,TirBlock>{{"entry",new([], [new FloatSpecialOp("a",type,FloatKind.NaN),op],new Return("a"))}});
            Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(p));
        }
        Assert.IsFalse(new TirType("tf",2,null,10).IsValid);
        Assert.IsFalse(new TirType("ti",2,null,2).IsValid);
        Assert.IsTrue(new TirType("buf",0,type).IsValid);
        Assert.ThrowsExactly<TirValidationException>(()=>TirValidator.Validate(new("entry",TirType.Ti(2),new Dictionary<string,TirBlock>{{"entry",new([], [new ConstOp("v",TirValue.FromFloat(type,TernaryFloat.NaN(type.FloatFormat)) with {Type=TirType.Ti(2)})],new Return("v"))}})));
    }
    /// <summary>Verifies invalid text syntax has parse diagnostics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("%r: tf<1,2> = fconst nan ret %r")]
    [DataRow("%r: tf<2,10> = fconst nan ret %r")]
    [DataRow("%r: tf<2,2> = fconst 1, 3 ret %r")]
    [DataRow("%r: tf<2,2> = fconst 1, 3, nearest ret %r")]
    [DataRow("%r: trit = fcmp.uno %a, %b ret %a")]
    [DataRow("%r: bool = fcmp.unknown %a, %b ret %a")]
    [DataRow("%r: bool = fis.unknown %a ret %a")]
    [DataRow("%r: buf<tf<1,2>> = mem.alloc %n ret %a")]
    public void InvalidTextSyntaxHasParseDiagnostics(string body)=>Assert.ThrowsExactly<TirParseException>(()=>P(body));
    /// <summary>Verifies float validation dominance snapshots and step order behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void FloatValidationDominanceSnapshotsAndStepOrder()
    {
        Assert.ThrowsExactly<TirValidationException>(()=>Run("%c: trit = const 0 switch3 %c, left, right, right left: %a: tf<2,2> = fconst nan br join right: br join join: ret %a"));
        var type=TirType.Tf(2,2);
        var ops=new List<TirInstruction>{new FloatConstOp("r",type,new Rational(1,1),TieMode.EvenRank)};
        var p=new TirProgram("entry",type,new Dictionary<string,TirBlock>{{"entry",new([],ops,new Return("r"))}});
        var snapshot=TirValidator.Validate(p);ops[0]=new FloatSpecialOp("r",type,FloatKind.NaN);
        Assert.AreEqual("1",new TirInterpreter().Run(snapshot,2).DisplayValue());
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>new TirInterpreter().Run(snapshot,1));
        Assert.AreEqual("nan",new TirInterpreter().Run(p).DisplayValue());
        string conversion="%n: tf<2,2> = fconst nan %r: ti<12> = ftoi.checked %n ret %r";
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>Run(conversion,"ti<12>",1));
        Assert.ThrowsExactly<InvalidFloatConversionException>(()=>Run(conversion,"ti<12>",2));
    }

}
