using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains triad typed constant behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadTypedConstantTests
{
    private const string PiDigits = "3.14159265358979323846264338327950288419716939937510";
    private const string EDigits = "2.71828182845904523536028747135266249775724709369995";
    private static readonly Dictionary<string,string> Modules = new()
    {
        ["Math"] = $"""
            @rounding(evenRank);
            public const PI: float = {PiDigits}
            public const E: float = {EDigits}
            public const TAU: float = 2.0 * PI
            const Hidden: ti<12> = 42
            """
    };
    /// <summary>Verifies compile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="modules">The modules the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static Compilation Compile(string source, Dictionary<string,string>? modules = null) =>
        TriadCompiler.Compile(source, "Main.triad", name => (modules ?? Modules)[name]);
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="modules">The modules the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TirValue Run(string source, Dictionary<string,string>? modules = null) =>
        new TirInterpreter().Run(Compile(source,modules).Validated);
    /// <summary>Verifies explicit constant format requires explicit conversion at use behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExplicitConstantFormatRequiresExplicitConversionAtUse()
    {
        var modules=new Dictionary<string,string>
        {
            ["Math"]=$"public const PI: tf<12,4> = {PiDigits}"
        };
        Assert.ThrowsExactly<TriadException>(()=>Compile("import Math\nfunc main() -> tf<18,9> { return Math.PI; }",modules));
        var value=Run("import Math\nfunc main() -> tf<18,9> { return tf<18,9>(Math.PI); }",modules);
        var expected=FloatRounder.Round(DecimalRational.Parse(PiDigits),new FloatFormat(12,4),TieMode.EvenRank);
        Assert.AreEqual(TirType.Tf(18,9),value.Type);
        Assert.AreEqual(0,value.Float!.ToExactRational().CompareTo(expected.ToExactRational()));
    }
    /// <summary>Verifies constants require declared types and compile time initializers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="declaration">The declaration the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("public const PI = 3.14")]
    [DataRow("public const PI: tf<18,9> = value(); public func value() -> tf<18,9> { return 3.14; }")]
    public void ConstantsRequireDeclaredTypesAndCompileTimeInitializers(string declaration)
    {
        Assert.ThrowsExactly<TriadException>(()=>Compile("import Math\nfunc main() -> float { return Math.PI; }",new(){["Math"]=declaration}));
    }
    /// <summary>Verifies contextual integer zero emits typed float constant behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ContextualIntegerZeroEmitsTypedFloatConstant()
    {
        var compiled = Compile("func main() -> float { return 0; }");
        var op = compiled.Program.Blocks.Values.SelectMany(b => b.Instructions)
            .OfType<FloatConstOp>().Single();
        Assert.AreEqual(TirType.Tf(18,9), op.ResultType);
        Assert.AreEqual(0, op.Value.CompareTo(new Rational(0,1)));
        var output = new TirInterpreter().Run(compiled.Validated);
        Assert.AreEqual(TirType.Tf(18,9), output.Type);
        Assert.IsTrue(output.Float!.IsZero);
    }
    /// <summary>Verifies tau is compile time rounded float expression behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TauIsCompileTimeRoundedFloatExpression()
    {
        var program = Compile("import Math\nfunc main() -> float { return Math.TAU; }");
        var pi = FloatRounder.Round(DecimalRational.Parse(PiDigits),new FloatFormat(18,9),TieMode.EvenRank);
        var expected = FloatArithmetic.Multiply(pi,
            FloatRounder.Round(new Rational(2,1),new FloatFormat(18,9),TieMode.EvenRank),TieMode.EvenRank);
        var op = program.Program.Blocks.Values.SelectMany(b => b.Instructions).OfType<FloatConstOp>().Single();
        Assert.AreEqual(TirType.Tf(18,9),op.ResultType);
        Assert.AreEqual(0,op.Value.CompareTo(expected.ToExactRational()));
        var actual = new TirInterpreter().Run(program.Validated);
        Assert.AreEqual(expected.Significand,actual.Float!.Significand);
        Assert.AreEqual(expected.Exponent,actual.Float.Exponent);
    }
    /// <summary>Verifies constant expressions reject circular references and division by zero behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ConstantExpressionsRejectCircularReferencesAndDivisionByZero()
    {
        var modules = new Dictionary<string,string>
        {
            ["X"] = "public const A: float = B + 1.0\npublic const B: float = A + 1.0"
        };
        Assert.ThrowsExactly<TriadException>(() => Compile("import X\nfunc main() -> float { return X.A; }",modules));
        modules["X"] = "public const A: float = 1.0 / 0.0";
        Assert.ThrowsExactly<TriadException>(() => Compile("import X\nfunc main() -> float { return X.A; }",modules));
    }
    /// <summary>Verifies imported math constants have explicit native float type behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ImportedMathConstantsHaveExplicitNativeFloatType()
    {
        var compiled = Compile("""
            import Math
            func main() -> float { return Math.PI; }
            """);
        var output = new TirInterpreter().Run(compiled.Validated);
        var expected = FloatRounder.Round(DecimalRational.Parse(PiDigits), new FloatFormat(18,9), TieMode.EvenRank);
        Assert.AreEqual(TirType.Tf(18,9), output.Type);
        Assert.AreEqual(expected.Significand, output.Float!.Significand);
        Assert.AreEqual(expected.Exponent, output.Float.Exponent);
        // Typed TIR fconst holds the canonical, already-rounded value.
        var constant = compiled.Program.Blocks.Values.SelectMany(b => b.Instructions)
            .OfType<FloatConstOp>().Single();
        Assert.AreEqual(TirType.Tf(18,9), constant.ResultType);
        Assert.AreEqual(0, constant.Value.CompareTo(expected.ToExactRational()));
        Assert.AreEqual(0, new TirInterpreter().Run(TirParser.ParseAndValidate(compiled.TirText))
            .Float!.ToExactRational().CompareTo(expected.ToExactRational()));
    }
    /// <summary>Verifies math e is separately typed and resolved behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MathEIsSeparatelyTypedAndResolved()
    {
        var output = Run("import Math\nfunc main() -> float { return Math.E; }");
        var expected = FloatRounder.Round(DecimalRational.Parse(EDigits), new FloatFormat(18,9), TieMode.EvenRank);
        Assert.AreEqual(expected.Significand, output.Float!.Significand);
        Assert.AreEqual(expected.Exponent, output.Float.Exponent);
    }
    /// <summary>Verifies imported constant preserves definition time rounding behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ImportedConstantPreservesDefinitionTimeRounding()
    {
        var modules = new Dictionary<string,string>
        {
            ["Small"] = "@rounding(nearestTiesTowardZero); public const FIVE: tf<2,2> = 5.0"
        };
        var source = """
            import Small
            @rounding(evenRank)
            func main() -> tf<2,2> { return Small.FIVE; }
            """;
        Assert.AreEqual(0, Run(source,modules).Float!.ToExactRational().CompareTo(new Rational(4,1)));
        var text = Compile(source,modules).TirText;
        StringAssert.Contains(text,"fconst 4, 1, evenrank");
    }
    /// <summary>Verifies constants work inside expressions and qualified functions still work behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ConstantsWorkInsideExpressionsAndQualifiedFunctionsStillWork()
    {
        var mods = new Dictionary<string,string>(Modules)
        {
            ["Math"] = Modules["Math"] + "\npublic func one() -> float { return 1.0; }"
        };
        var result = Run("import Math\nfunc main() -> float { return Math.PI + Math.one(); }",mods);
        var pi = FloatRounder.Round(DecimalRational.Parse(PiDigits),new FloatFormat(18,9),TieMode.EvenRank);
        var expected = FloatArithmetic.Add(pi, FloatRounder.Round(new Rational(1,1),new FloatFormat(18,9),TieMode.EvenRank),TieMode.EvenRank);
        Assert.AreEqual(expected.Significand,result.Float!.Significand);
        Assert.AreEqual(expected.Exponent,result.Float.Exponent);
    }
    /// <summary>Verifies private and missing constants are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PrivateAndMissingConstantsAreRejected()
    {
        Assert.ThrowsExactly<TriadException>(() => Compile("func main() -> float { return Math.PI; }"));
        Assert.ThrowsExactly<TriadException>(() => Compile("import Math\nfunc main() -> ti<12> { return Math.Hidden; }"));
        Assert.ThrowsExactly<TriadException>(() => Compile("import Math\nfunc main() -> float { return Math.Missing; }"));
        Assert.ThrowsExactly<TriadException>(() => Compile("import Math\nfunc main() -> float { return PI; }"));
    }
    /// <summary>Verifies duplicate invalid and out of range declarations are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DuplicateInvalidAndOutOfRangeDeclarationsAreRejected()
    {
        Assert.ThrowsExactly<TriadException>(() => Compile("import X\nfunc main() -> ti<12> { return 0; }",new()
        { ["X"] = "public const X: ti<12> = 1\npublic const X: ti<12> = 2" }));
        Assert.ThrowsExactly<TriadException>(() => Compile("import X\nfunc main() -> ti<12> { return 0; }",new()
        { ["X"] = "public const X: ti<2> = 100" }));
        Assert.ThrowsExactly<TriadException>(() => Compile("import X\nfunc main() -> ti<12> { return 0; }",new()
        { ["X"] = "public const X: ti<12> = Unknown" }));
    }
    /// <summary>Verifies compile file finds adjacent math module behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompileFileFindsAdjacentMathModule()
    {
        string directory = Path.Combine(Path.GetTempPath(), "triad-typed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "Math.triad"), Modules["Math"]);
            var entry = Path.Combine(directory, "Main.triad");
            File.WriteAllText(entry, "import Math\nfunc main() -> float { return Math.PI; }");
            var compiled = TriadCompiler.CompileFile(entry);
            Assert.AreEqual(TirType.Tf(18,9), new TirInterpreter().Run(compiled.Validated).Type);
        }
        finally { Directory.Delete(directory, true); }
    }
    /// <summary>Verifies module constant can be used by private helper behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ModuleConstantCanBeUsedByPrivateHelper()
    {
        var mods = new Dictionary<string,string>(Modules)
        {
            ["Math"] = Modules["Math"] + "\nfunc internal() -> float { return PI; }\npublic func piThroughHelper() -> float { return internal(); }"
        };
        var result = Run("import Math\nfunc main() -> float { return Math.piThroughHelper(); }",mods);
        var expected = FloatRounder.Round(DecimalRational.Parse(PiDigits),new FloatFormat(18,9),TieMode.EvenRank);
        Assert.AreEqual(expected.Significand,result.Float!.Significand);
    }
}
