using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad algebra behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadAlgebraTests
{
    private const string Consensus="""
        algebra Consensus extends std for trit {
            override infix & (a: trit, b: trit) -> trit {
                if a == b { return a; }
                return 0;
            }
        }
        """;
    /// <summary>Verifies c behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static Compilation C(string source)=>TriadCompiler.Compile(source,"algebra.triad");
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static BigInteger Run(string source)=>new TirInterpreter().Run(C(source).Validated).Number;
    /// <summary>Verifies wrap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Wrap(string body,string type="trit")=>$"func main() -> {type} {{ {body} }}";
    /// <summary>Verifies all nine std and consensus pairs match independent tables behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllNineStdAndConsensusPairsMatchIndependentTables()
    {
        for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++)
        {
            Assert.AreEqual(new BigInteger(Math.Min(a,b)),Run(Wrap($"return {a} & {b};")));
            Assert.AreEqual(new BigInteger(a==b?a:0),Run(Consensus+Wrap($"@algebra(Consensus) {{ return {a} & {b}; }}")));
        }
    }
    /// <summary>Verifies nested scopes restore operators and preserve outer assignments behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void NestedScopesRestoreOperatorsAndPreserveOuterAssignments()
    {
        var source=Consensus+Wrap("""
            var x: trit = 1;
            @algebra(Consensus) {
                x = -1 & 1;
                @algebra(std) { x = x & -1; }
                x = x & 1;
            }
            return x & -1;
            """);
        Assert.AreEqual(-BigInteger.One,Run(source));
        Assert.ThrowsExactly<TriadException>(()=>C(Wrap("@algebra(std) { let x: trit = 1; } return x;")));
    }
    /// <summary>Verifies inheritance and prefix override are statically resolved behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InheritanceAndPrefixOverrideAreStaticallyResolved()
    {
        var source=Consensus+"""
            algebra Child extends Consensus for trit {
                override prefix ! (a: trit) -> trit { return a; }
            }
            func main() -> trit {
                @algebra(Child) { return !(-1 & 1); }
            }
            """;
        Assert.AreEqual(BigInteger.Zero,Run(source));
        Assert.AreEqual(-BigInteger.One,Run(source.Replace("!(-1 & 1)","!(-1)")));
    }
    /// <summary>Verifies calls keep defining algebra regardless of caller behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CallsKeepDefiningAlgebraRegardlessOfCaller()
    {
        var functions=Consensus+"""
            @algebra(std)
            func ordered(a: trit, b: trit) -> trit { return a & b; }
            @algebra(Consensus)
            func agreement(a: trit, b: trit) -> trit { return a & b; }
            """;
        Assert.AreEqual(-BigInteger.One,Run(functions+Wrap("@algebra(Consensus) { return ordered(-1,1); }")));
        Assert.AreEqual(BigInteger.Zero,Run(functions+Wrap("@algebra(std) { return agreement(-1,1); }")));
        // Arguments are bound in the caller, then the callee context applies.
        Assert.AreEqual(BigInteger.Zero,Run(functions+Wrap("@algebra(Consensus) { return ordered(-1 & 1,1); }")));
    }
    /// <summary>Verifies inherited operator body keeps its defining algebra behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InheritedOperatorBodyKeepsItsDefiningAlgebra()
    {
        const string source="""
            algebra Parent extends std for trit {
                infix | (a: trit,b: trit) -> trit { return a & b; }
            }
            algebra Child extends Parent for trit {
                override infix & (a: trit,b: trit) -> trit { return 0; }
            }
            func main() -> trit { @algebra(Child) { return -1 | 1; } }
            """;
        Assert.AreEqual(-BigInteger.One,Run(source));
    }
    /// <summary>Verifies explicit module default and function override behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitModuleDefaultAndFunctionOverride()
    {
        string source=Consensus+"""
            @algebra(Consensus);
            func agreement(a: trit,b: trit) -> trit { return a & b; }
            @algebra(std)
            func main() -> trit { return agreement(-1,1) & -1; }
            """;
        Assert.AreEqual(-BigInteger.One,Run(source));
    }
    /// <summary>Verifies functions and operator bodies support loops early return and lazy calls behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FunctionsAndOperatorBodiesSupportLoopsEarlyReturnAndLazyCalls()
    {
        string source="""
            func sum(n: ti<12>) -> ti<12> {
                var i: ti<12> = 0; var total: ti<12> = 0;
                while i < n { i++; total += i; }
                return total;
            }
            func fail() -> ti<12> { return 1 / 0; }
            func main() -> ti<12> { return (1 <=> 2) : sum(10) : fail() : fail(); }
            """;
        var c=C(source);
        Assert.AreEqual(new BigInteger(55),new TirInterpreter().Run(c.Validated).Number);
        Assert.AreEqual(new BigInteger(55),new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText)).Number);
        string early="func choose(x: trit) -> ti<12> { if x { -=> return 1; 0=> return 2; +=> return 3; } }"+Wrap("return choose(0);","ti<12>");
        Assert.AreEqual(new BigInteger(2),Run(early));
    }
    /// <summary>Verifies root algebra does not borrow enclosing operators behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RootAlgebraDoesNotBorrowEnclosingOperators()
    {
        string source=Consensus+"algebra Empty for trit { }"+Wrap("@algebra(Consensus) { @algebra(Empty) { return -1 & 1; } }");
        Assert.ThrowsExactly<TriadException>(()=>C(source));
        Assert.AreEqual(-BigInteger.One,Run("algebra Empty for trit { }"+Wrap("@algebra(Empty) { return -1; }")));
    }
    /// <summary>Verifies compound assignment and increment use active arithmetic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompoundAssignmentAndIncrementUseActiveArithmetic()
    {
        const string custom="""
            algebra Reverse extends std for ti<12> {
                override infix + (a: ti<12>,b: ti<12>) -> ti<12> {
                    @algebra(std) { return a - b; }
                }
            }
            """;
        Assert.AreEqual(new BigInteger(6),Run(custom+Wrap("var x: ti<12> = 10; @algebra(Reverse) { x += 3; x++; } return x;","ti<12>")));
        Assert.AreEqual(new BigInteger(12),Run(custom+Wrap("var x: ti<12> = 10; @algebra(Reverse) { x += 3; } x += 5; return x;","ti<12>")));
        Assert.AreEqual(BigInteger.Zero,Run(Consensus+Wrap("var x: trit = -1; @algebra(Consensus) { x &= 1; } return x;")));
    }
    /// <summary>Verifies update statements preserve checks and source order behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UpdateStatementsPreserveChecksAndSourceOrder()
    {
        Assert.AreEqual(new BigInteger(55),Run(Wrap("var i: ti<12> = 1; var total: ti<12> = 0; while i <= 10 { total += i; i++; } return total;","ti<12>")));
        Assert.AreEqual(new BigInteger(1),Run(Wrap("var x: ti<12> = 5; x *= 3; x -= 1; x /= 2; x %= 3; x++; x--; return x;","ti<12>")));
        Assert.AreEqual(new BigInteger(6),Run(Wrap("var x: ti<12> = 3; x += x; return x;","ti<12>")));
        Assert.ThrowsExactly<OverflowException>(()=>Run(Wrap("var x: ti<2> = 4; x++; return x;","ti<2>")));
        Assert.ThrowsExactly<OverflowException>(()=>Run(Wrap("var x: ti<2> = -4; x--; return x;","ti<2>")));
        Assert.ThrowsExactly<DivideByZeroException>(()=>Run(Wrap("var x: ti<12> = 1; x /= 0; return x;","ti<12>")));
    }
    /// <summary>Verifies calls evaluate arguments left to right and do not mutate caller bindings behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CallsEvaluateArgumentsLeftToRightAndDoNotMutateCallerBindings()
    {
        string declarations="func overflow() -> ti<2> { var x: ti<2> = 4; x++; return x; } func divide() -> ti<2> { return 1 / 0; } func first(a: ti<2>,b: ti<2>) -> ti<2> { return a; }";
        Assert.ThrowsExactly<OverflowException>(()=>Run(declarations+Wrap("return first(overflow(),divide());","ti<2>")));
        Assert.ThrowsExactly<DivideByZeroException>(()=>Run(declarations+Wrap("return first(divide(),overflow());","ti<2>")));
        Assert.AreEqual(new BigInteger(3),Run("func local(a: ti<12>) -> ti<12> { var x: ti<12> = a; x++; return x; }"+Wrap("var x: ti<12> = 3; let y: ti<12> = local(x); return x;","ti<12>")));
    }
    /// <summary>Verifies custom trit logical operators and compound forms stay typed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CustomTritLogicalOperatorsAndCompoundFormsStayTyped()
    {
        const string custom="algebra Custom extends std for trit { infix | (a: trit,b: trit) -> trit { return b; } infix ^ (a: trit,b: trit) -> trit { return -a; } override prefix ! (a: trit) -> trit { return a; } }";
        Assert.AreEqual(-BigInteger.One,Run(custom+Wrap("var x: trit = 0; @algebra(Custom) { x |= 1; x ^= 0; } return x;")));
        Assert.AreEqual(BigInteger.Zero,Run(custom+Wrap("@algebra(Custom) { return !true; }","bool")));
        Assert.AreEqual(BigInteger.One,Run(custom+Wrap("@algebra(Custom) { return 2 <=> 1; }")));
    }
    /// <summary>Verifies invalid algebra and update programs fail statically behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("@std func main() -> trit { return 0; }")]
    [DataRow("@inline func main() -> trit { return 0; }")]
    [DataRow("@algebra(Missing); @algebra(std); func main() -> trit { return 0; }")]
    [DataRow("func main() -> trit { @algebra(Missing) { return 0; } }")]
    [DataRow("algebra A extends B for trit {} algebra B extends A for trit {} func main() -> trit { return 0; }")]
    [DataRow("algebra A extends Missing for trit {} func main() -> trit { return 0; }")]
    [DataRow("algebra A extends std for trit { infix & (a: trit,b: trit) -> trit { return a; } } func main() -> trit { return 0; }")]
    [DataRow("algebra A extends std for trit { override infix | (a: trit,b: trit) -> trit { return a; } } func main() -> trit { return 0; }")]
    [DataRow("algebra A extends std for trit { override infix & (a: trit,b: trit) -> bool { return true; } } func main() -> trit { return 0; }")]
    [DataRow("algebra A extends std for trit { override infix & (a: trit,b: trit) -> trit { return true; } } func main() -> trit { return 0; }")]
    [DataRow("algebra A extends std for trit { override infix & (a: trit,b: ti<1>) -> trit { return a; } } func main() -> trit { return 0; }")]
    [DataRow("algebra A extends std for trit { override infix <=> (a: trit,b: trit) -> trit { return a; } } func main() -> trit { return 0; }")]
    [DataRow("algebra A extends std for trit { override prefix - (a: trit) -> trit { return a; } } func main() -> trit { return 0; }")]
    [DataRow("algebra A extends std for bool {} func main() -> trit { return 0; }")]
    [DataRow("algebra A for trit { infix & (a: trit,b: trit) -> trit { return a; } infix & (a: trit,b: trit) -> trit { return b; } } func main() -> trit { return 0; }")]
    [DataRow("algebra A for trit {} algebra A for trit {} func main() -> trit { return 0; }")]
    [DataRow("algebra A for ti<2> {} algebra B extends A for trit {} func main() -> trit { return 0; }")]
    [DataRow("func unused() -> trit { return missing; } func main() -> trit { return 0; }")]
    [DataRow("func f() -> trit { return f(); } func main() -> trit { return 0; }")]
    [DataRow("func f() -> trit { return g(); } func g() -> trit { return f(); } func main() -> trit { return 0; }")]
    [DataRow("func f(x: trit) -> trit { return x; } func main() -> trit { return f(); }")]
    [DataRow("func f(x: trit) -> trit { return x; } func main() -> trit { return f(true); }")]
    [DataRow("func f() -> trit { let x: trit = 0; } func main() -> trit { return 0; }")]
    [DataRow("func main() -> ti<12> { let x: ti<12> = 1; x++; return x; }")]
    [DataRow("func main() -> ti<12> { let x: ti<12> = 1; x += 2; return x; }")]
    [DataRow("func main() -> ti<12> { var x: ti<12> = 1; return x++; }")]
    [DataRow("func main() -> trit { var x: trit = 0; x++; return x; }")]
    [DataRow("func main() -> bool { var x: bool = false; x += true; return x; }")]
    public void InvalidAlgebraAndUpdateProgramsFailStatically(string source)=>Assert.ThrowsExactly<TriadException>(()=>C(source));
}
