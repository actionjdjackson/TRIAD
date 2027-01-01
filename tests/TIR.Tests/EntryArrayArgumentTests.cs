using System.Collections;
using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains entry array argument behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class EntryArrayArgumentTests
{
    private static readonly TirType I = TirType.Ti(2);
    /// <summary>Verifies v behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue V(int n) => TirValue.Create(I, n);
    /// <summary>Verifies p behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="signature">The signature the scenario value supplied by this test or contract helper.</param>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="result">The result the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram P(string signature, string body, string result = "ti<2>") =>
        TirParser.ParseAndValidate($"func @f({signature}) -> {result} {{ entry: {body} }}");
    /// <summary>Verifies load behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="index">The index the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Load(TirType type, int index = 0) => P($"%a: buf<{type}>",
        $"%i: ti<12> = const {index} %v: {type} = mem.load %a, %i ret %v", type.ToString());
    /// <summary>Verifies length behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static ValidatedProgram Length(TirType type) => P($"%a: buf<{type}>", "%n: ti<12> = mem.len %a ret %n", "ti<12>");
    /// <summary>Verifies arr behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="items">The items the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static EntryArgument Arr(params TirValue[] items) => EntryArgument.FromArray(I, items);
    /// <summary>Verifies loads all value families and preserves exact payloads behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void LoadsAllValueFamiliesAndPreservesExactPayloads()
    {
        var vm = new TirInterpreter();
        var wide = TirType.Ti(256);
        var values = new List<TirValue> {
            TirValue.Create(TirType.Trit,-1), TirValue.Create(TirType.Bool,1), V(-4), V(0), V(4),
            TirValue.Create(wide,wide.MaxValue),
            TirValue.FromText(TirType.Char,"😀"), TirValue.FromText(TirType.Char,"\0"),
            TirValue.FromText(TirType.String,""), TirValue.FromText(TirType.String,"e\u0301\0😀") };
        foreach (var type in new[] { TirType.Tf(2,2), TirType.Tf(18,9), TirType.Tf(256,9) })
        {
            var f = type.FloatFormat;
            foreach (var value in new[] { TernaryFloat.Finite(f,0,f.Emin), TernaryFloat.Finite(f,1,f.Emin),
                TernaryFloat.Finite(f,-f.H,f.Emax), TernaryFloat.NaN(f), TernaryFloat.PositiveInfinity(f), TernaryFloat.NegativeInfinity(f) })
                values.Add(TirValue.FromFloat(type,value));
        }
        foreach (var expected in values)
        {
            var p = Load(expected.Type,1);
            Assert.AreEqual(new BlockParameter("%a",TirType.Buffer(expected.Type)),p.EntryParameters[0]);
            var actual = vm.RunWithArguments(p,[EntryArgument.FromArray(expected.Type,[expected,expected])]);
            Assert.AreEqual(expected,actual);
            if (expected.Float is not null) Assert.IsTrue(ReferenceEquals(expected.Float,actual.Float));
        }
    }
    /// <summary>Verifies empty arrays have declared types and consume one allocation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyArraysHaveDeclaredTypesAndConsumeOneAllocation()
    {
        var vm = new TirInterpreter();
        foreach (var type in new[] { TirType.Trit,TirType.Bool,I,TirType.Tf(2,2),TirType.Tf(18,9),TirType.Char,TirType.String })
        {
            var arg = EntryArgument.FromArray(type,[]);
            Assert.AreEqual(TirType.Buffer(type),arg.Type);
            Assert.AreEqual(BigInteger.Zero,vm.RunWithArguments(Length(type),[arg],maxCells:0,maxAllocations:1).Number);
            Assert.AreEqual("ArgumentLimit",Assert.ThrowsExactly<EntryArgumentException>(()=>
                vm.RunWithArguments(Length(type),[arg],maxCells:0,maxAllocations:0)).Code);
        }
    }
    /// <summary>Verifies invalid elements and argument kinds fail before any body output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidElementsAndArgumentKindsFailBeforeAnyBodyOutput()
    {
        var p=P("%s: ti<2>, %a: buf<ti<2>>","print %s ret %s");
        var vm=new TirInterpreter(); using var output=new StringWriter();
        var cases=new (EntryArgument Arg,string Code,int? Element)[] {
            (Arr(V(1),new TirValue(I,5)),"ArgumentRange",1),
            (Arr(V(1),TirValue.Create(TirType.Trit,1)),"ArgumentType",1),
            (Arr(default(TirValue)),"ArgumentType",0),
            (Arr(TirValue.FromText(TirType.String,"x") with { Type=I }),"ArgumentType",0),
            (EntryArgument.FromArray(TirType.Ti(1),[]),"ArgumentType",null),
            (EntryArgument.FromValue(V(1)),"ArgumentType",null),
            (EntryArgument.FromValue(new TirValue(TirType.Buffer(I),0)),"ArgumentType",null),
            (null!,"ArgumentType",null) };
        foreach(var item in cases)
        {
            var error=Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(p,[EntryArgument.FromValue(V(0)),item.Arg],output:output));
            Assert.AreEqual(item.Code,error.Code);
            Assert.AreEqual("construction",error.Stage);
            Assert.AreEqual((int?)1,error.ArgumentIndex);
            Assert.AreEqual(item.Element,error.ElementIndex);
            Assert.AreEqual("",output.ToString());
        }
        Assert.AreEqual("ArgumentType",Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(
            P("%x: ti<2>","ret %x"),[Arr(V(1))])).Code);
    }
    /// <summary>Verifies float and text elements are validated not coerced behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FloatAndTextElementsAreValidatedNotCoerced()
    {
        var vm=new TirInterpreter(); using var output=new StringWriter();
        var f=TirType.Tf(2,2); var other=TirType.Tf(3,2);
        var cases=new (TirType Type,TirValue Value,string Code)[] {
            (f,TirValue.FromFloat(other,TernaryFloat.NaN(other.FloatFormat)) with { Type=f },"ArgumentType"),
            (f,new TirValue(f,0),"ArgumentType"),
            (TirType.Char,TirValue.FromText(TirType.String,"AB") with { Type=TirType.Char },"ArgumentRange"),
            (TirType.Char,TirValue.FromText(TirType.String,"") with { Type=TirType.Char },"ArgumentRange"),
            (TirType.String,new TirValue(TirType.String,0),"ArgumentType"),
            (TirType.String,TirValue.FromText(TirType.Char,"A"),"ArgumentType") };
        foreach(var item in cases)
        {
            var p=P($"%a: buf<{item.Type}>","%z: ti<2> = const 0 print %z ret %z");
            var error=Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(p,[EntryArgument.FromArray(item.Type,[item.Value])],output:output));
            Assert.AreEqual(item.Code,error.Code);
            Assert.AreEqual((int?)0,error.ArgumentIndex);
            Assert.AreEqual((int?)0,error.ElementIndex);
            Assert.AreEqual("",output.ToString());
        }
    }
    /// <summary>Verifies caller sequence and other parameters remain independent across runs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CallerSequenceAndOtherParametersRemainIndependentAcrossRuns()
    {
        var p=P("%a: buf<ti<2>>, %b: buf<ti<2>>", """
            %i: ti<2> = const 0 %new: ti<2> = const 4
            mem.store %a, %i, %new
            %x: ti<2> = mem.load %a, %i print %x
            %y: ti<2> = mem.load %b, %i ret %y
            """);
        TirValue[] caller=[V(1),V(2)]; var arg=EntryArgument.FromArray(I,caller);
        var vm=new TirInterpreter(); using var output=new StringWriter();
        Assert.AreEqual(V(1),vm.RunWithArguments(p,[arg,arg],output:output,maxCells:4,maxAllocations:2));
        Assert.AreEqual(V(1),caller[0]);
        Assert.AreEqual(V(2),caller[1]);
        caller[0]=V(-3); // snapshots occur at each invocation, not at factory time
        Assert.AreEqual(V(-3),vm.RunWithArguments(p,[arg,arg],output:output,maxCells:4,maxAllocations:2));
        Assert.AreEqual(V(-3),caller[0]);
        Assert.AreEqual($"4{Environment.NewLine}4{Environment.NewLine}",output.ToString());
    }
    /// <summary>Verifies failed execution does not leak mutations or consume next runs budget behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedExecutionDoesNotLeakMutationsOrConsumeNextRunsBudget()
    {
        var p=P("%a: buf<ti<2>>, %delta: ti<2>","""
            %i: ti<2> = const 0 %old: ti<2> = mem.load %a, %i
            %four: ti<2> = const 4 mem.store %a, %i, %four
            %sum: ti<2> = tadd.checked %old, %delta ret %sum
            """);
        TirValue[] caller=[V(3)]; var arg=EntryArgument.FromArray(I,caller); var vm=new TirInterpreter();
        Assert.ThrowsExactly<OverflowException>(()=>vm.RunWithArguments(p,[arg,EntryArgument.FromValue(V(2))],maxCells:1,maxAllocations:1));
        Assert.AreEqual(V(3),caller[0]);
        Assert.AreEqual(V(4),vm.RunWithArguments(p,[arg,EntryArgument.FromValue(V(1))],maxCells:1,maxAllocations:1));
        Assert.AreEqual(V(3),caller[0]);
    }
    /// <summary>Verifies aggregate cell and allocation budgets are checked before execution behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AggregateCellAndAllocationBudgetsAreCheckedBeforeExecution()
    {
        var p=P("%a: buf<ti<2>>, %b: buf<ti<2>>","%z: ti<2> = const 0 print %z ret %z");
        var vm=new TirInterpreter(); using var output=new StringWriter();
        EntryArgument[] args=[Arr(V(1),V(2)),Arr(V(3))];
        foreach(var (cells,allocations) in new[] {(2L,2L),(3L,1L)})
        {
            var error=Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(p,args,maxCells:cells,maxAllocations:allocations,output:output));
            Assert.AreEqual("ArgumentLimit",error.Code);
            Assert.AreEqual((int?)1,error.ArgumentIndex);
            Assert.IsNull(error.ElementIndex);
            Assert.AreEqual("",output.ToString());
        }
        Assert.AreEqual(V(0),vm.RunWithArguments(p,args,maxCells:3,maxAllocations:2,output:output));
        Assert.AreEqual($"0{Environment.NewLine}",output.ToString());
        Assert.AreEqual("ArgumentLimit",Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(p,[Arr(),Arr()],maxCells:0,maxAllocations:1)).Code);
        Assert.AreEqual(V(0),vm.RunWithArguments(p,[Arr(),Arr()],maxCells:0,maxAllocations:2,output:output));
    }
    /// <summary>Contains unreadable list behavior and validates the documented test or verification contract.</summary>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    
    private sealed class UnreadableList(int count) : IReadOnlyList<TirValue>
    {
        /// <summary>Gets or sets the count value used by the surrounding test scenario.</summary>
                public int Count => count;
        /// <summary>Provides indexed access to scenario state used by the surrounding test.</summary>
        /// <param name="index">The index the scenario value supplied by this test or contract helper.</param>
                public TirValue this[int index] => throw new InvalidOperationException("Must not read over-budget input.");
        /// <summary>Verifies get enumerator behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
                public IEnumerator<TirValue> GetEnumerator() => throw new InvalidOperationException("Must not enumerate over-budget input.");
        /// <summary>Verifies get enumerator behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
    /// <summary>Verifies over budget array is rejected before snapshot or element access behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OverBudgetArrayIsRejectedBeforeSnapshotOrElementAccess()
    {
        var p=Length(I); var vm=new TirInterpreter();
        foreach(var (count,cells) in new[] {(10,9L),(int.MaxValue,long.MaxValue)})
        {
            var arg=EntryArgument.FromArray(I,new UnreadableList(count));
            Assert.AreEqual("ArgumentLimit",Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(p,[arg],maxCells:cells)).Code);
            Assert.AreEqual("ArgumentCount",Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(p,[arg,arg])).Code);
        }
    }
    /// <summary>Verifies input buffers consume same budget as body allocations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InputBuffersConsumeSameBudgetAsBodyAllocations()
    {
        var p=P("%a: buf<ti<2>>","%one: ti<2> = const 1 print %one %b: buf<ti<2>> = mem.alloc %one ret %one");
        var vm=new TirInterpreter(); var arg=Arr(V(1),V(2));
        foreach(var (cells,allocations) in new[] {(2L,2L),(3L,1L)})
        {
            using var output=new StringWriter();
            Assert.AreEqual("MemoryLimitExceeded",Assert.ThrowsExactly<MemoryTrapException>(()=>
                vm.RunWithArguments(p,[arg],maxCells:cells,maxAllocations:allocations,output:output)).Code);
            Assert.AreEqual($"1{Environment.NewLine}",output.ToString()); // body started
        }
        using var accepted=new StringWriter();
        Assert.AreEqual(V(1),vm.RunWithArguments(p,[arg],maxCells:3,maxAllocations:2,maxInstructions:4,output:accepted));
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>vm.RunWithArguments(p,[arg],maxCells:3,maxAllocations:2,maxInstructions:3,output:accepted));
    }
    /// <summary>Verifies text budget is shared across scalar and array arguments behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TextBudgetIsSharedAcrossScalarAndArrayArguments()
    {
        var p=P("%s: string, %a: buf<char>, %b: buf<string>","print %s %z: ti<2> = const 0 ret %z");
        EntryArgument[] args=[EntryArgument.FromValue(TirValue.FromText(TirType.String,"😀")),
            EntryArgument.FromArray(TirType.Char,[TirValue.FromText(TirType.Char,"\0")]),
            EntryArgument.FromArray(TirType.String,[TirValue.FromText(TirType.String,""),TirValue.FromText(TirType.String,"e\u0301")])];
        var vm=new TirInterpreter(); using var output=new StringWriter();
        var error=Assert.ThrowsExactly<EntryArgumentException>(()=>vm.RunWithArguments(p,args,maxInputTextScalars:3,output:output));
        Assert.AreEqual("ArgumentLimit",error.Code);
        Assert.AreEqual((int?)2,error.ArgumentIndex);
        Assert.AreEqual((int?)1,error.ElementIndex);
        Assert.AreEqual("",output.ToString());
        Assert.AreEqual(V(0),vm.RunWithArguments(p,args,maxInputTextScalars:4,output:output));
        Assert.AreEqual($"😀{Environment.NewLine}",output.ToString());
    }
    /// <summary>Verifies buffer parameters flow through existing ssa branches behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BufferParametersFlowThroughExistingSsaBranches()
    {
        var p=TirParser.ParseAndValidate("""
            func @f(%a: buf<ti<2>>) -> ti<2> {
            entry: br next(%a)
            next(%b: buf<ti<2>>):
                %i: ti<2> = const 1 %r: ti<2> = mem.load %b, %i ret %r
            }
            """);
        var vm=new TirInterpreter();
        Assert.AreEqual(V(-4),vm.RunWithArguments(p,[Arr(V(1),V(-4))]));
        Assert.AreEqual("IndexOutOfBounds",Assert.ThrowsExactly<MemoryTrapException>(()=>vm.RunWithArguments(p,[Arr()])).Code);
        Assert.AreEqual(V(4),vm.RunWithArguments(p,[Arr(V(1),V(4))]));
    }
    /// <summary>Verifies nested buffers and buffer returns remain unsupported behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NestedBuffersAndBufferReturnsRemainUnsupported()
    {
        Assert.ThrowsExactly<TirParseException>(()=>P("%x: buf<buf<ti<2>>>","ret","void"));
        Assert.ThrowsExactly<ArgumentException>(()=>EntryArgument.FromArray(TirType.Buffer(I),[]));
        Assert.ThrowsExactly<TirValidationException>(()=>P("%x: buf<ti<2>>","ret %x","buf<ti<2>>"));
    }
}
