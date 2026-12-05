using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

[TestClass]
public sealed class TriadSyntaxModuleTests
{
    private static Compilation C(string text,Dictionary<string,string>? modules=null)=>
        TriadCompiler.Compile(text,"Main.triad",modules is null?null:name=>modules[name]);
    private static BigInteger Run(string text,Dictionary<string,string>? modules=null)=>new TirInterpreter().Run(C(text,modules).Validated,output:TextWriter.Null).Number;
    private static string Wrap(string body)=>"func main() -> ti<12> {\n"+body+"\n}";

    internal static string[] NativePrograms=>[
        """
        func main() -> ti<12> {
            var total: ti<12> = 0
            for (var i: ti<12> = 1; i <= 10; i++) {
                total += i
            }
            return total
        }
        """,
        """
        func main() -> string {
            var result: string = ""
            for (var i: ti<12> = 0; i < 3; i++) {
                result += "[{i}]"
            }
            return result
        }
        """,
        """
        func main() -> ti<12> {
            var values: [ti<12>] = [1, 2, 3, 0]
            var total: ti<12> = 0
            for (; values.pop != 0;) { total += 100; }
            for (; values.count > 0; total += values.pop) { }
            return total
        }
        """,
        """
        func main() -> ti<12> {
            for (var i: ti<12> = 0; i < 10; i++) {
                if i == 3 { return i; }
            }
            return -1
        }
        """
    ];
    internal static Compilation ModuleProgram()=>C("""
        import Chemistry
        func main() -> trit {
            return Chemistry.Direction(12, 10, 1)
        }
        """,new() { ["Chemistry"]="""
        func compare(a: ti<12>, b: ti<12>, tolerance: ti<12>) -> trit {
            return BandedComparison(a, b, tolerance)
        }
        public func Direction(a: ti<12>, b: ti<12>, tolerance: ti<12>) -> trit {
            return compare(a, b, tolerance)
        }
        """ });

    [TestMethod]
    public void NewlinesCommentsAndExplicitSemicolonsCoexist()
    {
        string program=Wrap("""
            var x: ti<12> = 1 // comment
            x++; x += 2;
            // blank/comment lines do not change the expression

            return x
            """);
        Assert.AreEqual(new BigInteger(4),Run(program));
        Assert.AreEqual(new BigInteger(4),Run(program.Replace("\n","\r\n")));
        Assert.AreEqual(new BigInteger(55),Run(NativePrograms[0]));
    }
    [TestMethod]
    public void DelimitersAndTrailingOperatorsPermitContinuation()
    {
        Assert.AreEqual(new BigInteger(21),Run("""
            func add(a: ti<12>, b: ti<12>) -> ti<12> { return a + b; }
            func main() -> ti<12> {
                let values: [ti<12>] = [
                    1,
                    2 +
                    3
                ]
                let x: ti<12> = add(
                    values[
                        1
                    ],
                    2
                    + 3
                )
                return (
                    x
                    + 10
                ) +
                1
            }
            """));
    }
    [TestMethod]
    public void AllStatementFormsAcceptNewlines()
    {
        Assert.AreEqual(new BigInteger(7),Run(Wrap("""
            var values: [ti<12>] = [1]
            values.push(2)
            values[0] = 3
            var result: ti<12> = 0
            for value in values {
                result += value
            }
            while result < 6 {
                result++
            }
            if result <=> 6 {
                -=> result = 0
                0=> result++
                +=> result = 9
            }
            print(result)
            return result
            """)));
    }
    [TestMethod]
    [DataRow("let a: ti<12> = 1 let b: ti<12> = 2; return 0;")]
    [DataRow("return\n1")]
    [DataRow("return // value cannot start on the next line\n(1)")]
    [DataRow("let a: ti<12> = 1\n+ 2\nreturn a")]
    [DataRow("let a: [ti<12>] = [1]\n[0]\nreturn 0")]
    [DataRow("return 1 }")]
    public void AmbiguousStatementBreaksAreRejected(string body)=>Assert.ThrowsExactly<TriadException>(()=>C(Wrap(body)));

    [TestMethod]
    public void CountedLoopsScopeVariablesAndEvaluateInOrder()
    {
        Assert.AreEqual(new BigInteger(6),Run(NativePrograms[2]));
        Assert.AreEqual(new BigInteger(3),Run(NativePrograms[3]));
        Assert.AreEqual(new BigInteger(30),Run(Wrap("""
            var total: ti<12> = 0
            for (var i: ti<12> = 0; i < 4; i++) {
                for (var j: ti<12> = 0; j < i; j += 1) { total += 5; }
            }
            let i: ti<12> = 0
            return total + i
            """)));
        Assert.AreEqual(new BigInteger(6),Run(Wrap("""
            var i: ti<12> = 0
            for (i = 4; i < 6; i++) { }
            return i
            """)));
        Assert.AreEqual(new BigInteger(4),Run(Wrap("""
            var i: ti<12> = 0
            for (
                i = 4;
                false;
                i++
            ) { i = 9; }
            return i
            """)));
        Assert.AreEqual(BigInteger.One,Run(Wrap("for (var i: ti<1> = 1; true; i++) { return 1; }\nreturn 0")));
    }
    [TestMethod]
    public void CountedLoopBoundsAndOverflowRemainChecked()
    {
        var infinite=C(Wrap("for (;;) { }\nreturn 0"));
        Assert.ThrowsExactly<ExecutionLimitExceededException>(()=>new TirInterpreter().Run(infinite.Validated,20));
        Assert.ThrowsExactly<OverflowException>(()=>Run(Wrap("for (var i: ti<1> = 0; true; i++) { }\nreturn 0")));
    }
    [TestMethod]
    [DataRow("for (var i: ti<12> = 0\ni < 3; i++) {}\nreturn 0")]
    [DataRow("for (var i: ti<12> = 0; i < 3\ni++) {}\nreturn 0")]
    [DataRow("for (var i: ti<12> = 0; i < 3; i++;) {}\nreturn 0")]
    [DataRow("for (var i: ti<12> = 0; i < 3; i++) {}\nreturn i")]
    [DataRow("for (let i: ti<12> = 0; i < 3; i++) {}\nreturn 0")]
    [DataRow("for (; 1;) {}\nreturn 0")]
    [DataRow("for (; true; x++) { var x: ti<12> = 0; }\nreturn 0")]
    [DataRow("for (; true; missing++) { return 1; }\nreturn 0")]
    [DataRow("for (return 0; true;) {}\nreturn 0")]
    [DataRow("for (;;")]
    public void InvalidCountedLoopsFailBeforeExecution(string body)=>Assert.ThrowsExactly<TriadException>(()=>C(Wrap(body)));

    [TestMethod]
    public void ExportsCallPrivateHelpersAndRoundTripThroughTir()
    {
        var c=ModuleProgram();
        Assert.AreEqual(BigInteger.One,new TirInterpreter().Run(c.Validated).Number);
        Assert.AreEqual(BigInteger.One,new TirInterpreter().Run(TirParser.ParseAndValidate(c.TirText)).Number);
        StringAssert.Contains(c.TirText,"tcmp.band");
        _=NativeRebel6Backend.Emit(c.Validated);_=R2RBackend.Emit(c.Validated);
    }
    [TestMethod]
    public void ImportsAreExplicitAndFunctionsPrivateByDefault()
    {
        var modules=new Dictionary<string,string>{["Math"]="func secret() -> ti<12> { return 2; } public func value() -> ti<12> { return secret(); }"};
        Assert.AreEqual(new BigInteger(2),Run("import Math; "+Wrap("return Math.value()"),modules));
        foreach(string source in new[]{Wrap("return Math.value()"),"import Math; "+Wrap("return value()"),"import Math; "+Wrap("return Math.secret()")})
            Assert.ThrowsExactly<TriadException>(()=>C(source,modules));
        Assert.AreEqual(new BigInteger(9),Run("import Math; func value() -> ti<12> { return 7; } "+Wrap("return value() + Math.value()"),modules));
    }
    [TestMethod]
    public void DefiningModuleOwnsImportsHelpersAndAlgebraScopes()
    {
        var modules=new Dictionary<string,string> {
            ["A"]="""
                import B
                algebra Choice extends std for trit { override infix & (a: trit, b: trit) -> trit { return 0; } }
                func helper() -> ti<12> { return B.value(); }
                public func value() -> ti<12> { return helper(); }
                public func sign() -> trit { @algebra(Choice) { return -1 & 1; } }
                """,
            ["B"]="public func value() -> ti<12> { return 4; }"
        };
        Assert.AreEqual(new BigInteger(11),Run("import A; func helper() -> ti<12> { return 7; } "+Wrap("return A.value() + helper()"),modules));
        Assert.ThrowsExactly<TriadException>(()=>C("import A; "+Wrap("return B.value()"),modules));
        Assert.AreEqual(-BigInteger.One,Run("""
            import A
            algebra Choice extends std for trit { override infix & (a: trit, b: trit) -> trit { return -1; } }
            func main() -> trit {
                let local: trit = A.sign()
                @algebra(Choice) { return local & 1; }
            }
            """,modules));
        modules["A"]="public func value() -> ti<12> { return B.value(); }";
        Assert.ThrowsExactly<TriadException>(()=>C("import A; import B; "+Wrap("return A.value()"),modules));
    }
    [TestMethod]
    public void DiamondImportsLoadOnceAndSeparateEqualFunctionNames()
    {
        var modules=new Dictionary<string,string> {
            ["A"]="import Shared; public func value() -> ti<12> { return Shared.value(); }",
            ["B"]="import Shared; public func value() -> ti<12> { return Shared.value() + 1; }",
            ["Shared"]="public func value() -> ti<12> { return 3; }"
        };
        var requested=new List<string>();
        var c=TriadCompiler.Compile("import A; import B; "+Wrap("return A.value() + B.value()"),"Main.triad",name=>{requested.Add(name);return modules[name];});
        Assert.AreEqual(new BigInteger(7),new TirInterpreter().Run(c.Validated).Number);
        Assert.AreEqual(1,requested.Count(n=>n=="Shared"));
    }
    [TestMethod]
    public void ModuleFailuresRetainTheirSourceAndLocation()
    {
        var error=Assert.ThrowsExactly<TriadException>(()=>C("import Broken; "+Wrap("return 0"),new(){["Broken"]="func unused() -> ti<12> {\nreturn missing;\n}"}));
        StringAssert.Contains(error.Message,"Broken.triad(2,");
        Assert.ThrowsExactly<TriadException>(()=>C("import Missing; "+Wrap("return 0"),new()));
        Assert.ThrowsExactly<TriadException>(()=>C("import Missing; "+Wrap("return 0")));
        Assert.ThrowsExactly<TriadException>(()=>C("import A; "+Wrap("return 0"),new(){["A"]="import Main;"}));
        Assert.ThrowsExactly<TriadException>(()=>C("import A; "+Wrap("return 0"),new(){["A"]="import B;",["B"]="import A;"}));
        Assert.ThrowsExactly<TriadException>(()=>C("import A; import A; "+Wrap("return 0"),new(){["A"]=""}));
        Assert.ThrowsExactly<TriadException>(()=>C("import A; "+Wrap("return 0"),new(){["A"]="@target(REBEL6);"}));
        Assert.ThrowsExactly<TriadException>(()=>C("public algebra A for trit {} "+Wrap("return 0")));
        Assert.ThrowsExactly<TriadException>(()=>C("import A; "+Wrap("return A.f(true)"),new(){["A"]="public func f(x: ti<12>) -> ti<12> { return x; }"}));
        Assert.ThrowsExactly<TriadException>(()=>C("import A; "+Wrap("return A.f()"),new(){["A"]="public func f(x: ti<12>) -> ti<12> { return x; }"}));
    }
    [TestMethod]
    public void CompileFileResolvesBesideEntryAndAllowsPrivateWrap()
    {
        string directory=Path.Combine(Path.GetTempPath(),"triad modules "+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory,"Numbers.triad"),"public func value() -> ti<12> { return 8; }");
            string entry=Path.Combine(directory,"Main.triad");
            File.WriteAllText(entry,"import Numbers\n"+Wrap("return Numbers.value()"));
            Assert.AreEqual(new BigInteger(8),new TirInterpreter().Run(TriadCompiler.CompileFile(entry).Validated).Number);
        }
        finally {Directory.Delete(directory,true);}
    }
}
