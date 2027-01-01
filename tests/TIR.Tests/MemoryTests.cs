using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains memory behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class MemoryTests
{
    private const string Setup = "%n: ti<12> = const 3 %i: ti<12> = const 0 %v: ti<12> = const 42 %b: buf<ti<12>> = mem.alloc %n ";
    /// <summary>Verifies p behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirProgram P(string body, string type = "ti<12>") => TirParser.Parse($"func @f() -> {type} {{entry: {body}}}");
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TirValue Run(string body, string type = "ti<12>") => new TirInterpreter().Run(P(body, type));
    /// <summary>Verifies bad behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
        private static void Bad(string code, string body, string type = "ti<12>") => Assert.AreEqual(code,
        Assert.ThrowsExactly<TirValidationException>(() => new TirInterpreter().Run(P(body, type))).Code);
    /// <summary>Verifies trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="cells">The cells the scenario value supplied by this test or contract helper.</param>
    /// <param name="allocations">The allocations the scenario value supplied by this test or contract helper.</param>
        private static void Trap(string code, TirProgram p, long cells = 1_000_000, long allocations = 10_000) => Assert.AreEqual(code,
        Assert.ThrowsExactly<MemoryTrapException>(() => new TirInterpreter().Run(p, maxCells: cells, maxAllocations: allocations)).Code);
    /// <summary>Verifies all scalar types are zero initialized and store exact bounds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllScalarTypesAreZeroInitializedAndStoreExactBounds()
    {
        TirType[] types = [TirType.Trit, .. Enumerable.Range(1, 256).Select(TirType.Ti)];
        foreach (var type in types)
        {
            var text = $"%n: ti<3> = const 2 %i: ti<3> = const 1 %b: buf<{type}> = mem.alloc %n %r: {type} = mem.load %b, %i ret %r";
            Assert.AreEqual(new TirValue(type, 0), Run(text, type.ToString()));
            foreach (var value in new[] { -type.MaxValue, type.MaxValue })
                Assert.AreEqual(new TirValue(type, value), Run($"%v: {type} = const {value} " + text.Replace($"%r: {type} =", $"mem.store %b, %i, %v %r: {type} ="), type.ToString()));
        }
    }
    /// <summary>Verifies store order and length behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StoreOrderAndLength()
    {
        Assert.AreEqual(new BigInteger(42), Run(Setup + "mem.store %b, %i, %v %r: ti<12> = mem.load %b, %i ret %r").Number);
        Assert.AreEqual(BigInteger.Zero, Run(Setup + "mem.store %b, %i, %v mem.store %b, %i, %i %r: ti<12> = mem.load %b, %i ret %r").Number);
        Assert.AreEqual(new BigInteger(3), Run(Setup + "%r: ti<12> = mem.len %b ret %r").Number);
        Assert.ThrowsExactly<OverflowException>(() => Run(Setup + "%r: ti<1> = mem.len %b ret %r", "ti<1>"));
    }
    /// <summary>Verifies loads and stores check both bounds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="index">The index the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(-1)] [DataRow(3)] [DataRow(4)]
    public void LoadsAndStoresCheckBothBounds(int index)
    {
        var prefix = Setup.Replace("%i: ti<12> = const 0", $"%i: ti<12> = const {index}");
        Trap("IndexOutOfBounds", P(prefix + "%r: ti<12> = mem.load %b, %i ret %r"));
        Trap("IndexOutOfBounds", P(prefix + "mem.store %b, %i, %v ret %v"));
    }
    /// <summary>Verifies huge sizes and indices are checked before narrowing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void HugeSizesAndIndicesAreCheckedBeforeNarrowing()
    {
        var huge = BigInteger.Pow(3, 100);
        Trap("MemoryLimitExceeded", P($"%n: ti<256> = const {huge} %b: buf<trit> = mem.alloc %n %z: ti<12> = const 0 ret %z"));
        Trap("IndexOutOfBounds", P(Setup + $"%huge: ti<256> = const {huge} %r: ti<12> = mem.load %b, %huge ret %r"));
        Trap("InvalidAllocationSize", P("%n: ti<64> = const 3000000000 %b: buf<trit> = mem.alloc %n %r: ti<12> = const 0 ret %r"), long.MaxValue);
        Trap("InvalidAllocationSize", P(Setup.Replace("const 3", "const -1") + "ret %v"));
    }
    /// <summary>Verifies empty buffers and exact budgets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void EmptyBuffersAndExactBudgets()
    {
        var p = P(Setup + "ret %v");
        Assert.AreEqual(new BigInteger(42), new TirInterpreter().Run(p, maxCells: 3, maxAllocations: 1).Number);
        Trap("MemoryLimitExceeded", p, 2);
        Trap("MemoryLimitExceeded", p, allocations: 0);
        var empty = P(Setup.Replace("const 3", "const 0") + "%r: ti<12> = mem.len %b ret %r");
        Assert.AreEqual(BigInteger.Zero, new TirInterpreter().Run(empty, maxCells: 0, maxAllocations: 1).Number);
        Trap("IndexOutOfBounds", P(Setup.Replace("const 3", "const 0") + "%r: ti<12> = mem.load %b, %i ret %r"));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new TirInterpreter().Run(p, maxCells: -1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new TirInterpreter().Run(p, maxAllocations: -1));
        // Empty allocations must still consume the allocation budget in a loop.
        Trap("MemoryLimitExceeded", P("%z: ti<12> = const 0 br loop loop: %b: buf<trit> = mem.alloc %z br loop"), 0, 2);
    }
    /// <summary>Verifies handles alias through parameters and select but allocations are distinct behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void HandlesAliasThroughParametersAndSelectButAllocationsAreDistinct()
    {
        var text = Setup + """
            %other: buf<ti<12>> = mem.alloc %n
            %c: trit = const 0
            %alias: buf<ti<12>> = tselect3 %c, %other, %b, %other
            br update(%alias)
            update(%parameter: buf<ti<12>>):
              mem.store %parameter, %i, %v
              %original: ti<12> = mem.load %b, %i
              %untouched: ti<12> = mem.load %other, %i
              %r: ti<12> = tadd.checked %original, %untouched
              ret %r
            """;
        Assert.AreEqual(new BigInteger(42), Run(text).Number);
    }
    /// <summary>Verifies repeated allocations are fresh and budgets are cumulative behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RepeatedAllocationsAreFreshAndBudgetsAreCumulative()
    {
        const string text = """
            %one: ti<12> = const 1 %zero: ti<12> = const 0
            %two: ti<12> = const 2 %v: ti<12> = const 42
            %initial: buf<ti<12>> = mem.alloc %one
            br loop(%zero, %initial)
            loop(%i: ti<12>, %old: buf<ti<12>>):
              %fresh: buf<ti<12>> = mem.alloc %one
              %before: ti<12> = mem.load %old, %zero
              %initialValue: ti<12> = mem.load %fresh, %zero
              %difference: ti<12> = tsub.checked %before, %initialValue
              mem.store %fresh, %zero, %v
              %next: ti<12> = tadd.checked %i, %one
              %c: trit = tcmp3 %next, %two
              switch3 %c, loop(%next, %fresh), exit, exit
            exit:
              ret %difference
            """;
        Assert.AreEqual(new BigInteger(42), new TirInterpreter().Run(P(text), maxCells: 3, maxAllocations: 3).Number);
        Trap("MemoryLimitExceeded", P(text), 2);
        // Reusing a validated program creates a new heap, even after a trap.
        var validated = TirValidator.Validate(P(text));
        var interpreter = new TirInterpreter();
        Assert.ThrowsExactly<MemoryTrapException>(() => interpreter.Run(validated, maxCells: 2));
        Assert.AreEqual(new BigInteger(42), interpreter.Run(validated, maxCells: 3).Number);
        Assert.AreEqual(new BigInteger(42), interpreter.Run(validated, maxCells: 3).Number);
    }
    /// <summary>Verifies stores consume steps and validation precedes effects behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void StoresConsumeStepsAndValidationPrecedesEffects()
    {
        var p = P(Setup + "mem.store %b, %i, %v %r: ti<12> = mem.load %b, %i ret %r");
        Assert.AreEqual(new BigInteger(42), new TirInterpreter().Run(p, 7).Number);
        Assert.ThrowsExactly<ExecutionLimitExceededException>(() => new TirInterpreter().Run(p, 6));
        Bad("UndefinedValue", Setup.Replace("const 3", "const -1") + "mem.store %b, %i, %missing ret %v");
    }
    /// <summary>Verifies memory signatures and names behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="code">The code the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("%x: buf<ti<12>> = mem.alloc %b", "TypeMismatch")]
    [DataRow("%x: ti<12> = mem.alloc %n", "TypeMismatch")]
    [DataRow("%x: trit = mem.len %b", "TypeMismatch")]
    [DataRow("%x: ti<12> = mem.len %n", "TypeMismatch")]
    [DataRow("%x: trit = mem.load %b, %i", "TypeMismatch")]
    [DataRow("%x: ti<12> = mem.load %v, %i", "TypeMismatch")]
    [DataRow("%x: ti<12> = mem.load %b, %b", "TypeMismatch")]
    [DataRow("mem.store %b, %i, %b", "TypeMismatch")]
    [DataRow("mem.store %v, %i, %v", "TypeMismatch")]
    [DataRow("mem.store %b, %b, %v", "TypeMismatch")]
    [DataRow("%x: buf<ti<12>> = const 0", "TypeMismatch")]
    [DataRow("%x: ti<12> = tconvert.checked %b", "TypeMismatch")]
    [DataRow("%x: buf<ti<12>> = tconvert.checked %v", "TypeMismatch")]
    [DataRow("mem.store %missing, %i, %v", "UndefinedValue")]
    [DataRow("mem.store %b, %missing, %v", "UndefinedValue")]
    [DataRow("mem.store %b, %i, %missing", "UndefinedValue")]
    [DataRow("%x: buf<ti<12>> = mem.alloc %x", "UseBeforeDefinition")]
    [DataRow("%b: buf<ti<12>> = mem.alloc %n", "DuplicateDefinition")]
    public void MemorySignaturesAndNames(string op, string code) => Bad(code, Setup + op + " ret %v");
    /// <summary>Verifies buffer types are not scalars and malformed types are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BufferTypesAreNotScalarsAndMalformedTypesAreRejected()
    {
        var buf = TirType.Buffer(TirType.Ti(12));
        Assert.AreEqual("buf<ti<12>>", buf.ToString());
        Assert.ThrowsExactly<ArgumentException>(() => TirType.Buffer(buf));
        Assert.ThrowsExactly<ArgumentException>(() => TirValue.Create(buf, 0));
        Bad("TypeMismatch", Setup + "ret %b", "buf<ti<12>>");
        var p = P(Setup + "ret %v");
        var invalid = new TirType("buf", 0, buf);
        var ops = p.Blocks["entry"].Instructions.ToArray(); ops[3] = new AllocOp("%b", invalid, "%n");
        var bad = p with { Blocks = new Dictionary<string, TirBlock> { ["entry"] = p.Blocks["entry"] with { Instructions = ops } } };
        Assert.AreEqual("InvalidType", Assert.ThrowsExactly<TirValidationException>(() => TirValidator.Validate(bad)).Code);
        ops[3] = new StoreOp("%v", "%i", "%v") with { Dest = "%illegal" };
        Assert.AreEqual("InvalidDestination", Assert.ThrowsExactly<TirValidationException>(() => TirValidator.Validate(bad)).Code);
    }
    /// <summary>Verifies invalid memory syntax behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("%x: buf<buf<trit>> = mem.alloc %n")]
    [DataRow("%x: buf<> = mem.alloc %n")]
    [DataRow("%x: ti<12> = mem.store %b, %i, %v")]
    [DataRow("mem.store %b, %i")]
    [DataRow("%x: ti<12> = mem.load %b %i")]
    public void InvalidMemorySyntax(string op) => Assert.ThrowsExactly<TirParseException>(() => P(Setup + op + " ret %v"));
    /// <summary>Verifies buffer dominance and branch element types are checked behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BufferDominanceAndBranchElementTypesAreChecked()
    {
        Bad("DominanceViolation", """
            %n: ti<12> = const 1 %c: trit = const 0
            switch3 %c, left, right, right
            left: %b: buf<ti<12>> = mem.alloc %n br merge
            right: br merge
            merge: %r: ti<12> = mem.len %b ret %r
            """);
        Bad("BranchArgumentType", Setup + "br next(%b) next(%other: buf<trit>): ret %v");
    }
    /// <summary>Verifies prebuilt tree lookup behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="query">The query the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("car", 22)] [DataRow("cat", 11)] [DataRow("dog", 33)] [DataRow("cag", -1)] [DataRow("cot", -1)]
    public void PrebuiltTreeLookup(string query, int expected)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "examples", "tree-lookup.tir"));
        foreach (var (i, old) in new[] { (0, 'c'), (1, 'a'), (2, 'r') })
            text = text.Replace($"mem.store %query, %n{i}, %{old}", $"mem.store %query, %n{i}, %{query[i]}");
        Assert.AreEqual(new BigInteger(expected), new TirInterpreter().Run(TirParser.ParseAndValidate(text)).Number);
    }
}
