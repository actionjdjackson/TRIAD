using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad array behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadArrayTests
{
    /// <summary>Verifies source behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static string Source(string body)=>$"func main() -> ti<12> {{ {body} return 0; }}";
    internal const string UserExample="""
        var myArray: [ti<12>] = [1, 1, 2, 3, 5, 8];
        let myOtherArray: [ti<12>] = [1, 3, 5, 7, 11, 13];
        print(myArray.count);
        myArray.push(13);
        var mySecondArray: [ti<12>] = myArray.push(13);
        var a: ti<12> = myArray.pop;
        var b: ti<12> = myArray[4];
        print(a); print(b); print(myArray); print(mySecondArray);
        myArray.push(myOtherArray);
        let removed: [ti<12>] = myArray.pop(3);
        print(removed); print(myOtherArray);
        for num in myArray { print(num); }
        """;
    /// <summary>Verifies native bodies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static IEnumerable<string> NativeBodies()=>new[] {
        UserExample,
        "var a: [ti<12>] = []; a.push(1); print(a.pop); print(a); print(a.pop(0));",
        "var a: [ti<12>] = [1,2]; a.push(a); print(a); print(a.pop(4)); print(a);",
        "var a: [ti<12>] = [1,2]; a.push(a.pop); print(a);",
        "var a: [ti<12>] = [1,2]; var b: [ti<12>] = a; let c: [ti<12>] = b; b[0] = 9; a = b; b[1] = 8; print(a); print(b); print(c);",
        "var a: [ti<12>] = [1,2,3]; for n in a { print(n); a.pop; a.push(9); a[0] = 8; } print(a);",
        "var a: [ti<12>] = [1,2]; let s: trit = 0; let v: ti<12> = s : a.pop : a.pop : a.pop; print(v); print(a);",
        "var a: [ti<12>] = [1,2,3]; while a.count > 0 { print(a.pop); } print(a);",
        "var a: [tf<18,9>] = [1.0 / 3.0, tf<18,9>.nan]; a.push(tf<18,9>.infinity); print(a); let x: [tf<18,9>] = a.pop(2); print(x); print(a);",
        "var a: [bool] = [true,false]; a.push(true); print(a); var t: [trit] = [-1,0,1]; print(t.pop(2));",
        "var a: [ti<12>] = []; print(a.pop);",
        "var a: [ti<12>] = [1]; print(a.pop(2));",
        "var a: [ti<12>] = [1]; print(a.pop(-1));",
        "var a: [ti<12>] = [1]; print(a[-1]);",
        "var a: [ti<12>] = [1]; a[1] = 2;",
        "var a: [ti<12>] = [1]; while a.pop == 0 { a.push(2); } print(a);",
        "let array: [ti<12>] = [1]; let index: ti<12> = 0; var expression: ti<12> = 0; expression = array[index]; print(expression);"
    };
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (TirValue Result,string Output) Run(string body)
    {
        var c=TriadCompiler.Compile(Source(body));using var output=new StringWriter();
        var result=new TirInterpreter().Run(c.Validated,output:output);
        return(result,output.ToString().Replace("\r\n","\n"));
    }
    /// <summary>Verifies output behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
        private static void Output(string expected,string body)=>Assert.AreEqual(expected,Run(body).Output);
    /// <summary>Verifies user example matches copy push pop and iteration contract behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void UserExampleMatchesCopyPushPopAndIterationContract()=>Output("""
        6
        13
        5
        [1, 1, 2, 3, 5, 8, 13]
        [1, 1, 2, 3, 5, 8, 13, 13]
        [7, 11, 13]
        [1, 3, 5, 7, 11, 13]
        1
        1
        2
        3
        5
        8
        13
        1
        3
        5
        """+"\n",UserExample);
    /// <summary>Verifies copies protect immutable arrays and assignment is independent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void CopiesProtectImmutableArraysAndAssignmentIsIndependent()=>Output("[9, 2]\n[9, 8]\n[1, 2]\n",NativeBodies().ElementAt(4));
    /// <summary>Verifies push can append self and pop returns suffix in original order behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void PushCanAppendSelfAndPopReturnsSuffixInOriginalOrder()=>Output("[1, 2, 1, 2]\n[1, 2, 1, 2]\n[]\n",NativeBodies().ElementAt(2));
    /// <summary>Verifies assigned push and bulk pop results are independent copies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void AssignedPushAndBulkPopResultsAreIndependentCopies()
    {
        Output("[1, 2, 3]\n[9, 2, 3]\n[1]\n[8, 3]\n", "var a: [ti<12>] = [1,2]; var b: [ti<12>] = a.push(3); b[0] = 9; print(a); print(b); var removed: [ti<12>] = a.pop(2); removed[0] = 8; print(a); print(removed);");
        Output("[1, 2, 3]\n", "var a: [ti<12>] = [1,2,3]; a.push(a.pop(2)); print(a);");
    }
    /// <summary>Verifies for bookkeeping ignores custom algebra overrides behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ForBookkeepingIgnoresCustomAlgebraOverrides()
    {
        var source="""
            algebra Odd extends std for ti<40> {
                override infix + (a: ti<40>, b: ti<40>) -> ti<40> { return a; }
            }
            @algebra(Odd)
            func main() -> ti<12> { let a: [ti<12>] = [1,2]; for n in a { print(n); } return 0; }
            """;
        using var output=new StringWriter();new TirInterpreter().Run(TriadCompiler.Compile(source).Validated,100,output:output);
        Assert.AreEqual("1\n2\n",output.ToString().Replace("\r\n","\n"));
    }
    /// <summary>Verifies empty array and zero pop are valid behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void EmptyArrayAndZeroPopAreValid()=>Output("1\n[]\n[]\n",NativeBodies().ElementAt(1));
    /// <summary>Verifies arguments mutate before receiver update behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ArgumentsMutateBeforeReceiverUpdate()=>Output("[1, 2]\n",NativeBodies().ElementAt(3));
    /// <summary>Verifies iteration uses snapshot and immutable iteration variables behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void IterationUsesSnapshotAndImmutableIterationVariables()=>Output("1\n2\n3\n[8, 2, 9]\n",NativeBodies().ElementAt(5));
    /// <summary>Verifies lazy selection merges array mutation only on taken arm behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void LazySelectionMergesArrayMutationOnlyOnTakenArm()=>Output("2\n[1]\n",NativeBodies().ElementAt(6));
    /// <summary>Verifies mutating while conditions and bodies carry updated array handles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void MutatingWhileConditionsAndBodiesCarryUpdatedArrayHandles()
    {
        Output("3\n2\n1\n[]\n",NativeBodies().ElementAt(7));
        Output("[]\n",NativeBodies().ElementAt(15));
    }
    /// <summary>Verifies float bool and trit arrays retain exact types and values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void FloatBoolAndTritArraysRetainExactTypesAndValues()
    {
        Output("[0.3333333333, nan, +inf]\n[nan, +inf]\n[0.3333333333]\n",NativeBodies().ElementAt(8));
        Output("[true, false, true]\n[0, 1]\n",NativeBodies().ElementAt(9));
    }
    /// <summary>Verifies ordinary names cannot collide with internal array nodes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void OrdinaryNamesCannotCollideWithInternalArrayNodes()=>Output("1\n",NativeBodies().ElementAt(16));
    /// <summary>Verifies array parameters and returns have copy semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ArrayParametersAndReturnsHaveCopySemantics()
    {
        var source="""
            func copy(input: [ti<12>]) -> [ti<12>] {
                var local: [ti<12>] = input;
                local[0] = 9;
                return local;
            }
            func make() -> [ti<12>] { return [3,4]; }
            """+Source("let a: [ti<12>] = [1,2]; var b: [ti<12>] = copy(a); b[1] = 8; print(a); print(b); print(make());");
        using var output=new StringWriter();new TirInterpreter().Run(TriadCompiler.Compile(source).Validated,output:output);
        Assert.AreEqual("[1, 2]\n[9, 8]\n[3, 4]\n",output.ToString().Replace("\r\n","\n"));
    }
    /// <summary>Verifies nested iteration and early return work behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void NestedIterationAndEarlyReturnWork()
    {
        var c=TriadCompiler.Compile("func main() -> ti<12> { let a: [ti<12>] = [1,2]; var sum: ti<12> = 0; for x in a { for y in a { sum += x * y; } } return sum; }");
        Assert.AreEqual(new BigInteger(9),new TirInterpreter().Run(c.Validated).Number);
        c=TriadCompiler.Compile("func main() -> ti<12> { let a: [ti<12>] = [1,2]; for x in a { return x; } return 0; }");
        Assert.AreEqual(BigInteger.One,new TirInterpreter().Run(c.Validated).Number);
    }
    /// <summary>Verifies array lowering round trips and respects budgets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ArrayLoweringRoundTripsAndRespectsBudgets()
    {
        var c=TriadCompiler.Compile(Source("var a: [ti<12>] = [1,2]; a.push(3); print(a.pop(2));"));
        using var output=new StringWriter();new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText),output:output);
        Assert.AreEqual("[2, 3]\n",output.ToString().Replace("\r\n","\n"));
        Assert.ThrowsExactly<MemoryTrapException>(()=>new TirInterpreter().Run(c.Validated,maxCells:2));
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>new TirInterpreter().Run(c.Validated,1));
    }
    /// <summary>Verifies invalid array bounds trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("var a: [ti<12>] = []; let x: ti<12> = a.pop;")]
    [DataRow("var a: [ti<12>] = [1]; let x: [ti<12>] = a.pop(2);")]
    [DataRow("var a: [ti<12>] = [1]; a.pop(-1);")]
    [DataRow("var a: [ti<12>] = [1]; a[1] = 3;")]
    [DataRow("let a: [ti<12>] = [1]; print(a[-1]);")]
    public void InvalidArrayBoundsTrap(string body)=>Assert.ThrowsExactly<MemoryTrapException>(()=>Run(body));
    /// <summary>Verifies invalid array programs fail statically behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("let a: [ti<12>] = [1]; a.push(2);")]
    [DataRow("let a: [ti<12>] = [1]; a.pop;")]
    [DataRow("let a: [ti<12>] = [1]; a[0] = 2;")]
    [DataRow("var a: [ti<12>] = [1]; a.push(true);")]
    [DataRow("var a: [ti<12>] = [1]; let b: [ti<13>] = [2]; a.push(b);")]
    [DataRow("var a: [tf<18,9>] = [1.0]; let b: [tf<12,9>] = [2.0]; a.push(b);")]
    [DataRow("let a: [ti<12>] = [true];")]
    [DataRow("let a: [[ti<12>]] = [[1]];")]
    [DataRow("var a: [ti<12>] = [1]; a.pop(true);")]
    [DataRow("var a: [ti<12>] = [1]; a.push();")]
    [DataRow("var a: [ti<12>] = [1]; a.pop(1,2);")]
    [DataRow("let a: [ti<12>] = [1]; print(a.count());")]
    [DataRow("let a: [ti<12>] = [1]; print(a[true]);")]
    [DataRow("let a: [ti<12>] = [1]; for x in a { x = 2; }")]
    [DataRow("let a: [ti<12>] = [1]; for x in a {} print(x);")]
    [DataRow("for x in 2 { print(x); }")]
    [DataRow("let a: [ti<12>] = [1]; print(a == a);")]
    public void InvalidArrayProgramsFailStatically(string body)=>Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Source(body)));
    /// <summary>Verifies slice concat ranges use start count and both endpoint conventions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SliceConcatRangesUseStartCountAndBothEndpointConventions() =>
        Output("[20, 30]\n[20, 30]\n[20, 30]\n[30, 40]\n[10, 20]\n[10]\n[]\n[]\n[]\n", """
            let a: [ti<12>] = [10, 20, 30, 40];
            let i: ti<3> = 1;
            let j: ti<8> = 2;
            print(a.slice(i, j)); print(a[i...j]); print(a[i..<j+1]);
            print(a[j...]); print(a[...i]); print(a[..<i]);
            print(a[4...]); print(a[j..<j]); print(a.slice(4, 0));
            """);
    /// <summary>Verifies slice concat results are independent and bulk append can target self behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SliceConcatResultsAreIndependentAndBulkAppendCanTargetSelf() =>
        Output("[1, 2, 1, 2]\n[9, 2]\n[1, 8, 3]\n[1, 2]\n", """
            var a: [ti<12>] = [1, 2];
            var b: [ti<12>] = a[0...1];
            var c: [ti<12>] = a + [3];
            b[0] = 9; c[1] = 8; a += a;
            print(a); print(b); print(c); print(a.pop(2));
            """);
    /// <summary>Verifies slice concat endpoints execute once left to right behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SliceConcatEndpointsExecuteOnceLeftToRight() =>
        Output("[20, 30]\n[]\n[20, 30]\n[]\n", """
            let a: [ti<12>] = [10, 20, 30, 40];
            var bounds: [ti<12>] = [3, 1];
            print(a[bounds.pop()..<bounds.pop()]); print(bounds);
            bounds = [2, 1];
            print(a.slice(bounds.pop(), bounds.pop())); print(bounds);
            """);
    /// <summary>Verifies slice concat literals and nested push infer array type behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SliceConcatLiteralsAndNestedPushInferArrayType() =>
        Output("[1, 2]\n[3, 4]\n", """
            print([1] + [2]);
            var a: [ti<8>] = [];
            a.push([3,4,5][..<2]); print(a);
            """);
    /// <summary>Verifies slice concat text uses unicode scalars behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SliceConcatTextUsesUnicodeScalars() =>
        Output("😀B\n😀B\n😀B\n", """
            let s: string = "A😀BC";
            print(s[1...2]); print(s[1..<3]); print(s[1...][..<2]);
            """);
    /// <summary>Verifies slice concat supports scalar elements behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="item">The item the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("bool", "true")]
    [DataRow("trit", "-1")]
    [DataRow("char", "'x'")]
    [DataRow("string", "\"x\"")]
    [DataRow("tf<18,9>", "1.0")]
    [DataRow("ti<12>", "7")]
    public void SliceConcatSupportsScalarElements(string type,string item) =>
        Output("3\n", $"var a: [{type}] = [{item}]; a += a.slice(0,1) + a[...0]; print(a.count);");
    /// <summary>Verifies slice concat invalid bounds trap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expression">The expression the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("a[2...1]")]
    [DataRow("a[2..<1]")]
    [DataRow("a[-1...]")]
    [DataRow("a[...2]")]
    [DataRow("a[..<3]")]
    [DataRow("a.slice(1,2)")]
    [DataRow("a.slice(0,-1)")]
    public void SliceConcatInvalidBoundsTrap(string expression) =>
        Assert.ThrowsExactly<MemoryTrapException>(()=>Run($"let a: [ti<12>] = [1,2]; print({expression});"));
    /// <summary>Verifies slice concat rejects invalid forms behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="statement">The statement the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("a += 1;")]
    [DataRow("let b: [ti<12>] = []; b += a;")]
    [DataRow("let b: [ti<8>] = []; print(a + b);")]
    [DataRow("print(a[true...1]);")]
    [DataRow("print(a[...]);")]
    [DataRow("print(a[1..<]);")]
    [DataRow("print(a.slice(1));")]
    [DataRow("a[0...1] = [1,2];")]
    public void SliceConcatRejectsInvalidForms(string statement) =>
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(Source("var a: [ti<12>] = [1,2]; "+statement)));
}
