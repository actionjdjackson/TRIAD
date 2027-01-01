using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;
using static Tir.Tests.CorrectnessSupport;

namespace Tir.Tests;
/// <summary>Contains property behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class PropertyTests
{
    /// <summary>Verifies every width matches reference and text path behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("add")] [DataRow("sub")] [DataRow("mul")] [DataRow("div")]
    [DataRow("rem")] [DataRow("neg")] [DataRow("cmp")]
    public void EveryWidthMatchesReferenceAndTextPath(string op)
    {
        const uint seed = 0x54495204;
        var random = new Generator(seed);
        for (int width = 1; width <= 256; width++)
        {
            var max = Bound(width);
            BigInteger[] edges = [-max, -max + 1, -1, 0, 1, max - 1, max];
            for (int sample = 0; sample < 40; sample++)
            {
                var a = sample < edges.Length ? edges[sample] : random.Number(width);
                var b = sample < edges.Length ? edges[edges.Length - 1 - sample] : random.Number(width);
                if (sample == 7) b = 0;
                var expected = Reference(op, a, b, width);
                var context = $"seed={seed}, width={width}, sample={sample}, op={op}, a={a}, b={b}";
                Assert.AreEqual(expected, Execute(op, width, a, b), context);
                Assert.AreEqual(expected, Execute(op, width, a, b, text: true), context + " (text)");
            }
        }
    }
    /// <summary>Verifies conversions across every source and target width behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ConversionsAcrossEverySourceAndTargetWidth()
    {
        var random = new Generator(0x434F4E56);
        for (int source = 1; source <= 256; source++)
        for (int target = 1; target <= 256; target++)
        {
            var n = (target % 3) switch { 0 => Bound(source), 1 => -Bound(source), _ => random.Number(source) };
            var sourceType = TirType.Ti(source);
            var targetType = TirType.Ti(target);
            var p = new TirProgram("entry", targetType, new Dictionary<string, TirBlock>
            {
                ["entry"] = new([], [new ConstOp("%a", new(sourceType, n)), new ConvertOp("%r", targetType, "%a")], new Return("%r"))
            });
            Assert.AreEqual(Reference("convert", n, 0, target), Capture(() => new TirInterpreter().Run(p).Number), $"source={source}, target={target}, value={n}");
        }
    }
    /// <summary>Verifies digit wise addition is an independent representation oracle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DigitWiseAdditionIsAnIndependentRepresentationOracle()
    {
        var random = new Generator(0x44494749);
        for (int width = 1; width <= 256; width++)
        {
            // Generate balanced digits directly; add using ternary carry rules.
            BigInteger a = 0, b = 0, expected = 0, place = 1;
            int carry = 0;
            for (int digit = 0; digit < width; digit++)
            {
                int x = (int)(random.Next() % 3) - 1, y = (int)(random.Next() % 3) - 1;
                a += x * place; b += y * place;
                int sum = x + y + carry;
                carry = sum > 1 ? 1 : sum < -1 ? -1 : 0;
                expected += (sum - carry * 3) * place;
                place *= 3;
            }
            var outcome = carry != 0 ? new Outcome(null, nameof(OverflowException)) : new Outcome(expected, null);
            Assert.AreEqual(outcome, Execute("add", width, a, b), $"width={width}, a={a}, b={b}");
        }
    }
    /// <summary>Verifies generated loop programs match closed form behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GeneratedLoopProgramsMatchClosedForm()
    {
        var random = new Generator(0x4C4F4F50);
        for (int sample = 0; sample < 200; sample++)
        {
            int n = (int)(random.Next() % 60), step = (int)(random.Next() % 21) - 10;
            var text = $$"""
                func @loop() -> ti<12> {
                entry:
                  %zero: ti<12> = const 0
                  %one: ti<12> = const 1
                  %n: ti<12> = const {{n}}
                  %step: ti<12> = const {{step}}
                  br loop(%zero, %zero)
                loop(%i: ti<12>, %sum: ti<12>):
                  %c: trit = tcmp3 %i, %n
                  switch3 %c, body, exit(%sum), exit(%sum)
                body:
                  %next: ti<12> = tadd.checked %i, %one
                  %total: ti<12> = tadd.checked %sum, %step
                  br loop(%next, %total)
                exit(%answer: ti<12>):
                  ret %answer
                }
                """;
            Assert.AreEqual(new BigInteger(n * step), new TirInterpreter().Run(TirParser.ParseAndValidate(text)).Number, $"sample={sample}, n={n}, step={step}");
        }
    }
}
