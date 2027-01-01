using System.Globalization;
using System.Numerics;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains correctness support behavior and validates the documented test or verification contract.</summary>

internal static class CorrectnessSupport
{
    /// <summary>Verifies bound behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static BigInteger Bound(int width)
    {
        BigInteger result = 0;
        for (int i = 0; i < width; i++) result = result * 3 + 1;
        return result;
    }
    /// <summary>Contains generator behavior and validates the documented test or verification contract.</summary>
    /// <param name="seed">The seed the scenario value supplied by this test or contract helper.</param>
    
    // Fixed xorshift sequence: reproducible across runtime versions and platforms.
    internal sealed class Generator(uint seed)
    {
        private uint state = seed;
        /// <summary>Verifies next behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
                internal uint Next()
        {
            unchecked { state ^= state << 13; state ^= state >> 17; state ^= state << 5; }
            return state;
        }
        /// <summary>Verifies number behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
                internal BigInteger Number(int width)
        {
            BigInteger n = 0;
            for (int i = 0; i < width; i++) n = n * 3 + (int)(Next() % 3) - 1;
            return n;
        }
    }
    /// <summary>Contains outcome behavior and validates the documented test or verification contract.</summary>
    /// <param name="Number">The number the scenario value supplied by this test or contract helper.</param>
    /// <param name="Trap">The trap the scenario value supplied by this test or contract helper.</param>
    
    internal sealed record Outcome(BigInteger? Number, string? Trap);
    /// <summary>Verifies capture behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="run">The run the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static Outcome Capture(Func<BigInteger> run)
    {
        try { return new(run(), null); }
        catch (OverflowException) { return new(null, nameof(OverflowException)); }
        catch (DivideByZeroException) { return new(null, nameof(DivideByZeroException)); }
    }
    /// <summary>Verifies reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static Outcome Reference(string op, BigInteger a, BigInteger b, int width) => Capture(() =>
    {
        BigInteger result;
        if (op is "div" or "rem")
        {
            if (b == 0) throw new DivideByZeroException();
            var magnitude = BigInteger.Abs(a) / BigInteger.Abs(b);
            var quotient = a.Sign * b.Sign * magnitude;
            result = op == "div" ? quotient : a - quotient * b;
        }
        else result = op switch
        {
            "add" => a + b, "sub" => a - b, "mul" => a * b,
            "neg" => -a, "cmp" => a < b ? -1 : a > b ? 1 : 0,
            "convert" => a, _ => throw new ArgumentException(op)
        };
        if (BigInteger.Abs(result) > Bound(width)) throw new OverflowException();
        return result;
    });
    /// <summary>Verifies program behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static TirProgram Program(string op, int width, BigInteger a, BigInteger b)
    {
        var type = TirType.Ti(width);
        TirInstruction instruction = op switch
        {
            "add" => new AddOp("%r", type, "%a", "%b"),
            "sub" => new SubOp("%r", type, "%a", "%b"),
            "mul" => new MulOp("%r", type, "%a", "%b"),
            "div" => new DivOp("%r", type, "%a", "%b"),
            "rem" => new RemOp("%r", type, "%a", "%b"),
            "neg" => new NegOp("%r", type, "%a"),
            "cmp" => new Cmp3Op("%r", "%a", "%b"),
            _ => throw new ArgumentException(op)
        };
        return new("entry", op == "cmp" ? TirType.Trit : type, new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], [new ConstOp("%a", new(type, a)), new ConstOp("%b", new(type, b)), instruction], new Return("%r"))
        });
    }
    /// <summary>Verifies text behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static string Text(string op, int width, BigInteger a, BigInteger b)
    {
        var name = op switch { "cmp" => "tcmp3", "rem" => "trem", _ => $"t{op}.checked" };
        var result = op == "cmp" ? "trit" : $"ti<{width}>";
        var operands = op == "neg" ? "%a" : "%a, %b";
        return $"func @case() -> {result} {{entry: %a: ti<{width}> = const {a.ToString(CultureInfo.InvariantCulture)} %b: ti<{width}> = const {b.ToString(CultureInfo.InvariantCulture)} %r: {result} = {name} {operands} ret %r}}";
    }
    /// <summary>Verifies execute behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="op">The op the scenario value supplied by this test or contract helper.</param>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
    /// <param name="text">The text the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static Outcome Execute(string op, int width, BigInteger a, BigInteger b, bool text = false) =>
        Capture(() => new TirInterpreter().Run(text ? TirParser.Parse(Text(op, width, a, b)) : Program(op, width, a, b)).Number);
}
