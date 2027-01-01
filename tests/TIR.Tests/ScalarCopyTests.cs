using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains scalar copy behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ScalarCopyTests
{
    /// <summary>Verifies copies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static int Copies(ValidatedProgram p) =>
        p.Program.Blocks.Values.SelectMany(b => b.Instructions).OfType<TextCopyOp>().Count();
    /// <summary>Verifies four explicit string forms lower once and ordinary assignment shares behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FourExplicitStringFormsLowerOnceAndOrdinaryAssignmentShares()
    {
        var c = TriadCompiler.Compile("""
            func main() -> bool {
                let original: string = "A😀";
                let alias: string = original;
                let shallow: string := original;
                let deep: string ::= original;
                let method: string = original.copy();
                let deepMethod: string = original.deepCopy();
                return alias == shallow && shallow == deep &&
                    deep == method && method == deepMethod;
            }
            """);
        Assert.AreEqual(4, Copies(c.Validated));
        var reparsed = TirParser.ParseAndValidate(c.TirText);
        Assert.AreEqual(4, Copies(reparsed));
        Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(reparsed).Number);
        Assert.IsTrue(NativeAotBackend.EmitCSharp(reparsed).Contains("TextOperations.Copy(", StringComparison.Ordinal));
    }
    /// <summary>Verifies copy evaluates receiver exactly once and keeps rebinding order behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CopyEvaluatesReceiverExactlyOnceAndKeepsRebindingOrder()
    {
        foreach (string source in new[]
        {
            """func main() -> bool { var items: [string] = ["A", "B"]; let copied: string := items.pop; return copied == "B" && items.count == 1; }""",
            """func main() -> bool { var items: [string] = ["A", "B"]; let copied: string = items.pop.copy(); return copied == "B" && items.count == 1; }""",
            """func main() -> bool { var items: [string] = ["A", "B"]; var copied: string = ""; copied ::= items.pop; return copied == "B" && items.count == 1; }"""
        })
        {
            var c = TriadCompiler.Compile(source);
            Assert.AreEqual(1, Copies(c.Validated));
            Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(c.Validated).Number);
        }
    }
    /// <summary>Verifies value scalar copies do not introduce string or buffer allocation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ValueScalarCopiesDoNotIntroduceStringOrBufferAllocation()
    {
        var c = TriadCompiler.Compile("""
            func main() -> ti<12> {
                let a: ti<12> := 3;
                var b: ti<12> ::= a;
                b := b + 1;
                b ::= b.deepCopy();
                let c: ti<12> = a.copy();
                return b + c;
            }
            """);
        Assert.AreEqual(0, Copies(c.Validated));
        Assert.AreEqual(new BigInteger(7), new TirInterpreter().Run(c.Validated).Number);
    }
    /// <summary>Verifies ternary selection and counted for colon tokens remain distinct behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TernarySelectionAndCountedForColonTokensRemainDistinct()
    {
        var c = TriadCompiler.Compile("""
            func main() -> char {
                let sign: trit = 0;
                var text: string := (sign : "no" : "A😀" : "yes");
                var i: ti<12> = 0;
                for (text := text; i < 5; text ::= text) {
                    i += 1;
                }
                return text[1];
            }
            """);
        Assert.AreEqual("😀", new TirInterpreter().Run(c.Validated).Text);
    }
    /// <summary>Verifies tir copy creates independent nonempty string and canonical empty behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TirCopyCreatesIndependentNonemptyStringAndCanonicalEmpty()
    {
        foreach (string literal in new[] {"A😀", ""})
        {
            var p = TirParser.ParseAndValidate($"func @f() -> string {{entry: %s: string = text.const \"{literal}\" %c: string = text.copy %s ret %c}}");
            var source = p.Program.Blocks.Values.SelectMany(b => b.Instructions).OfType<TextConstOp>().Single().Value.Text!;
            string result = new TirInterpreter().Run(p).Text!;
            Assert.AreEqual(source, result);
            if (literal.Length == 0) Assert.AreSame(string.Empty, result);
            else Assert.AreNotSame(source, result);
            var report = OwnershipAnalysis.Analyze(p);
            var name = p.Program.Blocks.Values.SelectMany(b => b.Instructions).OfType<TextCopyOp>().Single().Dest!;
            Assert.AreEqual(ReferenceOrigin.FreshAllocation, report.Values[name].Origin);
        }
        Assert.ThrowsExactly<TirValidationException>(() => TirParser.ParseAndValidate(
            "func @f() -> string {entry: %a: char = text.const 'A' %r: string = text.copy %a ret %r}"));
        Assert.ThrowsExactly<TirParseException>(() => TirParser.ParseAndValidate(
            "func @f() -> char {entry: %a: string = text.const \"A\" %r: char = text.copy %a ret %r}"));
    }
    /// <summary>Verifies primitive array explicit copies are independent and not copied twice behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PrimitiveArrayExplicitCopiesAreIndependentAndNotCopiedTwice()
    {
        var c = TriadCompiler.Compile("""
            func main() -> ti<12> {
                var a: [ti<12>] = [1, 2];
                var b: [ti<12>] := a;
                var d: [ti<12>] ::= a;
                var e: [ti<12>] = a.copy();
                var f: [ti<12>] = a.deepCopy();
                b[0] = 9;
                d[0] = 8;
                e[0] = 7;
                f[0] = 6;
                b := a;
                d ::= a;
                return a[0] + b[0] + d[0] + e[0] + f[0];
            }
            """);
        var p = TirParser.ParseAndValidate(c.TirText);
        Assert.AreEqual(7, p.Program.Blocks.Values.SelectMany(b => b.Instructions).OfType<BufferCopyOp>().Count());
        Assert.AreEqual(new BigInteger(16), new TirInterpreter().Run(p).Number);
    }
    /// <summary>Verifies unsupported copy forms fail without silently changing array or immutable semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnsupportedCopyFormsFailWithoutSilentlyChangingArrayOrImmutableSemantics()
    {
        foreach (string source in new[]
        {
            """func main() -> string { let s: string = "A"; s := "B"; return s; }""",
            """func main() -> string { let s: string = "A"; return s.copy(1); }""",
            """func main() -> string { let s: string = "A"; return s.deepCopy; }""",
            """func main() -> string { let s: string = "A"; return s := s; }""",
            """func main() -> ti<40> { var a: [string] = ["A"]; let b: [string] := a; b ::= a; return b.count; }""",
            """func main() -> ti<40> { var a: [string] = ["A"]; let b: [string] = a.deepCopy(1); return b.count; }""",
            """func main() -> string { var a: [string] = ["A"]; a[0] ::= "B"; return a[0]; }"""
        })
            Assert.ThrowsExactly<TriadException>(() => TriadCompiler.Compile(source));
    }
}
