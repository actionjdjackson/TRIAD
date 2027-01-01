using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains entry argument behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class EntryArgumentTests
{
    private static readonly TirType I = TirType.Ti(2);
    /// <summary>Verifies arg behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static EntryArgument Arg(TirType type, BigInteger n) => EntryArgument.FromValue(TirValue.Create(type, n));
    /// <summary>Verifies text behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="s">The s the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static EntryArgument Text(TirType type, string s) => EntryArgument.FromValue(TirValue.FromText(type, s));
    /// <summary>Verifies identity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Identity(string type) => TirParser.ParseAndValidate($"func @f(%x: {type}) -> {type} {{ entry: ret %x }}");
    /// <summary>Verifies add behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Add() => TirParser.ParseAndValidate("""
        func @add(%a: ti<2>, %b: ti<2>) -> ti<2> {
        entry:
            print %a
            %sum: ti<2> = tadd.checked %a, %b
            ret %sum
        }
        """);
    /// <summary>Verifies repeated invocation uses fixed signature and fresh frame behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatedInvocationUsesFixedSignatureAndFreshFrame()
    {
        var p = Add(); var vm = new TirInterpreter();
        Assert.HasCount(2, p.EntryParameters);
        Assert.AreEqual(new BlockParameter("%a", I), p.EntryParameters[0]);
        Assert.AreEqual(new BlockParameter("%b", I), p.EntryParameters[1]);
        using var output = new StringWriter();
        Assert.AreEqual(TirValue.Create(I,4), vm.RunWithArguments(p,[Arg(I,3),Arg(I,1)],output:output));
        Assert.AreEqual(TirValue.Create(I,0), vm.RunWithArguments(p,[Arg(I,-4),Arg(I,4)],output:output));
        Assert.ThrowsExactly<OverflowException>(()=>vm.RunWithArguments(p,[Arg(I,3),Arg(I,2)],output:output));
        Assert.AreEqual(TirValue.Create(I,-3), vm.RunWithArguments(p,[Arg(I,-4),Arg(I,1)],output:output));
        Assert.AreEqual(string.Join(Environment.NewLine,new[]{"3","-4","3","-4",""}), output.ToString());
        Assert.HasCount(2, p.EntryParameters);
    }
    /// <summary>Verifies invalid unused argument is rejected before print behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidUnusedArgumentIsRejectedBeforePrint()
    {
        var p = TirParser.ParseAndValidate("func @f(%a: ti<2>, %b: ti<2>) -> ti<2> { entry: print %a ret %a }");
        using var output = new StringWriter();
        var error = Assert.ThrowsExactly<EntryArgumentException>(()=>new TirInterpreter().RunWithArguments(p,
            [Arg(I,0),EntryArgument.FromValue(new TirValue(I,5))],output:output));
        Assert.AreEqual("ArgumentRange",error.Code);
        Assert.AreEqual("construction",error.Stage);
        Assert.AreEqual((int?)1,error.ArgumentIndex);
        Assert.IsNull(error.ElementIndex);
        Assert.AreEqual("",output.ToString());
    }
    /// <summary>Verifies wrong arity and legacy run reject before body behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void WrongArityAndLegacyRunRejectBeforeBody()
    {
        var p=Add(); var vm=new TirInterpreter(); using var output=new StringWriter();
        foreach(var args in new EntryArgument[][] { [], [Arg(I,1)], [Arg(I,1),Arg(I,2),Arg(I,3)] })
        {
            var error=Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(p,args,output:output));
            Assert.AreEqual("ArgumentCount",error.Code);
            Assert.IsNull(error.ArgumentIndex);
        }
        Assert.AreEqual("ArgumentCount",Assert.ThrowsExactly<EntryArgumentException>(()=>vm.Run(p,output:output)).Code);
        Assert.AreEqual("",output.ToString());
        var old=TirParser.ParseAndValidate("func @f() -> ti<2> { entry(): %x: ti<2> = const 3 ret %x }");
        Assert.AreEqual(vm.Run(old),vm.RunWithArguments(old,[]));
    }
    /// <summary>Verifies scalar types are exact and malformed payloads rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ScalarTypesAreExactAndMalformedPayloadsRejected()
    {
        var vm=new TirInterpreter();
        foreach(var (type,n) in new[]{(TirType.Trit,-1),(TirType.Ti(1),1),(TirType.Bool,0),(TirType.Bool,1),(I,4)})
            Assert.AreEqual(TirValue.Create(type,n),vm.RunWithArguments(Identity(type.ToString()),[Arg(type,n)]));
        var cases=new (TirType Type,EntryArgument Arg,string Code)[]{
            (TirType.Trit,Arg(TirType.Ti(1),1),"ArgumentType"),
            (TirType.Bool,Arg(TirType.Ti(1),1),"ArgumentType"),
            (TirType.Ti(1),Arg(TirType.Bool,1),"ArgumentType"),
            (TirType.Bool,EntryArgument.FromValue(new(TirType.Bool,-1)),"ArgumentRange"),
            (TirType.Trit,EntryArgument.FromValue(new(TirType.Trit,2)),"ArgumentRange"),
            (I,EntryArgument.FromValue(default),"ArgumentType"),
            (I,EntryArgument.FromValue(TirValue.Void),"ArgumentType"),
            (I,EntryArgument.FromValue(TirValue.FromText(TirType.String,"x") with {Type=I}),"ArgumentType"),
            (I,null!,"ArgumentType")};
        foreach(var item in cases)
        {
            var error=Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(Identity(item.Type.ToString()),[item.Arg]));
            Assert.AreEqual(item.Code,error.Code);
            Assert.AreEqual((int?)0,error.ArgumentIndex);
        }
    }
    /// <summary>Verifies wide integer input does not narrow to machine word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void WideIntegerInputDoesNotNarrowToMachineWord()
    {
        var type=TirType.Ti(256); var p=Identity(type.ToString()); var vm=new TirInterpreter();
        var max=(BigInteger.Pow(3,256)-1)/2;
        foreach(var n in new[]{-max,max}) Assert.AreEqual(n,vm.RunWithArguments(p,[Arg(type,n)]).Number);
        foreach(var n in new[]{-max-1,max+1})
            Assert.AreEqual("ArgumentRange",Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(p,[EntryArgument.FromValue(new(type,n))])).Code);
    }
    /// <summary>Verifies float payloads preserved including specials and wide formats behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FloatPayloadsPreservedIncludingSpecialsAndWideFormats()
    {
        var vm=new TirInterpreter();
        foreach(var type in new[]{TirType.Tf(2,2),TirType.Tf(18,9),TirType.Tf(256,9)})
        {
            var f=type.FloatFormat; var p=Identity(type.ToString());
            foreach(var x in new[]{TernaryFloat.Finite(f,0,f.Emin),TernaryFloat.Finite(f,1,f.Emin),
                TernaryFloat.Finite(f,f.H,f.Emax),TernaryFloat.Finite(f,-f.H,f.Emax),
                TernaryFloat.NaN(f),TernaryFloat.PositiveInfinity(f),TernaryFloat.NegativeInfinity(f)})
            {
                var value=TirValue.FromFloat(type,x);
                var result=vm.RunWithArguments(p,[EntryArgument.FromValue(value)]);
                Assert.AreEqual(value,result);
                Assert.IsTrue(ReferenceEquals(x,result.Float)); // no conversion or re-rounding
            }
        }
        var small=TirType.Tf(2,2); var id=Identity(small.ToString());
        var other=TirType.Tf(3,2);
        var wrong=TirValue.FromFloat(other,TernaryFloat.NaN(other.FloatFormat));
        foreach(var v in new[]{wrong,wrong with {Type=small},new TirValue(small,0),TirValue.Create(I,1),TirValue.Create(TirType.Bool,1)})
            Assert.AreEqual("ArgumentType",Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(id,[EntryArgument.FromValue(v)])).Code);
    }
    /// <summary>Verifies typed float arithmetic and mixed entry parameters use existing operations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TypedFloatArithmeticAndMixedEntryParametersUseExistingOperations()
    {
        var type=TirType.Tf(2,2); var fmt=type.FloatFormat; var vm=new TirInterpreter();
        var p=TirParser.ParseAndValidate("""
            func @f(%a: tf<2,2>, %b: tf<2,2>, %s: trit) -> tf<2,2> {
            entry: switch3 %s, product, identity, product
            product: %r: tf<2,2> = fmul %a, %b, evenrank ret %r
            identity: ret %a
            }
            """);
        var third=TirValue.FromFloat(type,TernaryFloat.Finite(fmt,3,-1));
        var three=TirValue.FromFloat(type,TernaryFloat.Finite(fmt,3,1));
        Assert.AreEqual(0,vm.RunWithArguments(p,[EntryArgument.FromValue(third),EntryArgument.FromValue(three),Arg(TirType.Trit,1)]).Float!.ToExactRational().CompareTo(Rational.FromInteger(1)));
        Assert.AreEqual(third,vm.RunWithArguments(p,[EntryArgument.FromValue(third),EntryArgument.FromValue(three),Arg(TirType.Trit,0)]));
        var max=EntryArgument.FromValue(TirValue.FromFloat(type,TernaryFloat.Finite(fmt,fmt.H,fmt.Emax)));
        Assert.AreEqual(FloatKind.PositiveInfinity,vm.RunWithArguments(p,[max,max,Arg(TirType.Trit,-1)]).Float!.Kind);
    }
    /// <summary>Verifies unicode and embedded nul preserved behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnicodeAndEmbeddedNulPreserved()
    {
        var vm=new TirInterpreter();
        foreach(var s in new[]{"A","λ","😀","\0","\U0010FFFF"})
            Assert.AreEqual(s,vm.RunWithArguments(Identity("char"),[Text(TirType.Char,s)]).Text);
        foreach(var s in new[]{""," \t\n","e\u0301","😀","a\0b","\\\""})
            Assert.AreEqual(s,vm.RunWithArguments(Identity("string"),[Text(TirType.String,s)]).Text);
        foreach(var s in new[]{"","AB","e\u0301","👩‍💻"})
        {
            var v=TirValue.FromText(TirType.String,s) with {Type=TirType.Char};
            Assert.AreEqual("ArgumentRange",Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(Identity("char"),[EntryArgument.FromValue(v)])).Code);
        }
        Assert.ThrowsExactly<ArgumentException>(()=>TirValue.FromText(TirType.String,"\uD800"));
        Assert.AreEqual("ArgumentType",Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(Identity("string"),[EntryArgument.FromValue(new(TirType.String,0))])).Code);
        Assert.AreEqual("ArgumentType",Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(Identity("char"),[Text(TirType.String,"A")])).Code);
    }
    /// <summary>Verifies combined text budget counts scalars rather than utf16 units behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CombinedTextBudgetCountsScalarsRatherThanUtf16Units()
    {
        var p=TirParser.ParseAndValidate("func @f(%a: char, %b: string) -> string {entry: print %a ret %b}");
        var vm=new TirInterpreter(); using var output=new StringWriter();
        EntryArgument[] args=[Text(TirType.Char,"😀"),Text(TirType.String,"e\u0301")];
        var error=Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(p,args,output:output,maxInputTextScalars:2));
        Assert.AreEqual("ArgumentLimit",error.Code);
        Assert.AreEqual((int?)1,error.ArgumentIndex);
        Assert.AreEqual("",output.ToString());
        Assert.AreEqual("e\u0301",vm.RunWithArguments(p,args,output:output,maxInputTextScalars:3).Text);
        Assert.AreEqual("😀"+Environment.NewLine,output.ToString());
        Assert.AreEqual("",vm.RunWithArguments(Identity("string"),[Text(TirType.String,"")],maxInputTextScalars:0).Text);
    }
    /// <summary>Verifies mixed text and integer parameters use existing unicode operations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MixedTextAndIntegerParametersUseExistingUnicodeOperations()
    {
        var raw=TirParser.Parse("func @f(%s: string, %index: ti<2>) -> char {entry: %c: char = text.at %s, %index ret %c}");
        var vm=new TirInterpreter();
        Assert.AreEqual("😀",vm.RunWithArguments(raw,[Text(TirType.String,"a😀λ"),Arg(I,1)]).Text);
        Assert.AreEqual("λ",vm.RunWithArguments(raw,[Text(TirType.String,"a😀λ"),Arg(I,2)]).Text);
        Assert.ThrowsExactly<MemoryTrapException>(()=>vm.RunWithArguments(raw,[Text(TirType.String,"a😀λ"),Arg(I,3)]));
    }
    /// <summary>Verifies signature snapshot cannot be changed by caller behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SignatureSnapshotCannotBeChangedByCaller()
    {
        BlockParameter[] list=[new("%x",I)];
        var raw=new TirProgram("entry",I,new Dictionary<string,TirBlock>{["entry"]=new(list,[],new Return("%x"))});
        var p=TirValidator.Validate(raw);
        list[0]=new("%changed",TirType.Bool);
        Assert.AreEqual(new BlockParameter("%x",I),p.EntryParameters[0]);
        Assert.ThrowsExactly<NotSupportedException>(()=>((IList<BlockParameter>)p.EntryParameters)[0]=new("%other",I));
        Assert.AreEqual(TirValue.Create(I,2),new TirInterpreter().RunWithArguments(p,[Arg(I,2)]));
    }
    /// <summary>Verifies entry definitions dominate other blocks and loop parameters still work behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EntryDefinitionsDominateOtherBlocksAndLoopParametersStillWork()
    {
        var p=TirParser.ParseAndValidate("""
            func @f(%n: ti<2>) -> ti<2> {
            entry: %zero: ti<2> = const 0 %one: ti<2> = const 1 br loop(%zero)
            loop(%i: ti<2>): %cmp: trit = tcmp3 %i, %n switch3 %cmp, step, done, done
            step: %j: ti<2> = tadd.checked %i, %one br loop(%j)
            done: ret %i
            }
            """);
        Assert.AreEqual(new BigInteger(4),new TirInterpreter().RunWithArguments(p,[Arg(I,4)]).Number);
        Assert.AreEqual(BigInteger.Zero,new TirInterpreter().RunWithArguments(p,[Arg(I,0)]).Number);
    }
    /// <summary>Verifies invalid signature or entry edges behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("func @f(%x: trit, %x: trit) -> trit {entry: ret %x}","DuplicateDefinition")]
    [DataRow("func @f(%x: trit) -> trit {entry: %x: trit = const 0 ret %x}","DuplicateDefinition")]
    [DataRow("func @f(%x: trit) -> trit {entry: br entry(%x)}","EntryPredecessor")]
    [DataRow("func @f(%x: buf<ti<2>>) -> ti<2> {entry: ret %x}","ReturnTypeMismatch")]
    public void InvalidSignatureOrEntryEdges(string text,string code) =>
        Assert.AreEqual(code,Assert.ThrowsExactly<TirValidationException>(()=>TirParser.ParseAndValidate(text)).Code);
    /// <summary>Verifies native backends explicitly reject parameterized programs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("trit")][DataRow("bool")][DataRow("ti<2>")][DataRow("tf<2,2>")][DataRow("char")][DataRow("string")]
    [DataRow("buf<trit>")][DataRow("buf<tf<18,9>>")][DataRow("buf<string>")]
    public void NativeBackendsExplicitlyRejectParameterizedPrograms(string type)
    {
        var p=type.StartsWith("buf<", StringComparison.Ordinal)
            ? TirParser.ParseAndValidate($"func @f(%x: {type}) -> void {{entry: ret}}")
            : Identity(type);
        Action[] routes=[()=>NativeRebel6Backend.Emit(p),()=>R2RBackend.Emit(p),()=>Rebel6Rv32CompatBackend.Compile(p),
            ()=>MacOSArm64Backend.EmitC(p),()=>MacOSArm64Backend.EmitLlvm(p),()=>MacOSArm64Backend.EmitAssembly(p),
            ()=>NativeAotBackend.EmitCSharp(p),()=>NativeAotBackend.Build(p,"unused"),()=>MacOSArm64Backend.Build(p,"unused")];
        foreach(var route in routes)
        {
            var error=Assert.ThrowsExactly<NotSupportedException>(route);
            StringAssert.Contains(error.Message,"UnsupportedEntryTarget");
        }
    }
}
