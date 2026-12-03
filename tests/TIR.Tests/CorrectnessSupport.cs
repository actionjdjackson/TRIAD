using System.Globalization;
using System.Numerics;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;

internal static class CorrectnessSupport
{
    internal static BigInteger Bound(int width)
    {
        BigInteger result = 0;
        for (int i = 0; i < width; i++) result = result * 3 + 1;
        return result;
    }

    // Fixed xorshift sequence: reproducible across runtime versions and platforms.
    internal sealed class Generator(uint seed)
    {
        private uint state = seed;
        internal uint Next()
        {
            unchecked { state ^= state << 13; state ^= state >> 17; state ^= state << 5; }
            return state;
        }
        internal BigInteger Number(int width)
        {
            BigInteger n = 0;
            for (int i = 0; i < width; i++) n = n * 3 + (int)(Next() % 3) - 1;
            return n;
        }
    }

    internal sealed record Outcome(BigInteger? Number, string? Trap);
    internal static Outcome Capture(Func<BigInteger> run)
    {
        try { return new(run(), null); }
        catch (OverflowException) { return new(null, nameof(OverflowException)); }
        catch (DivideByZeroException) { return new(null, nameof(DivideByZeroException)); }
    }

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
    internal static string Text(string op, int width, BigInteger a, BigInteger b)
    {
        var name = op switch { "cmp" => "tcmp3", "rem" => "trem", _ => $"t{op}.checked" };
        var result = op == "cmp" ? "trit" : $"ti<{width}>";
        var operands = op == "neg" ? "%a" : "%a, %b";
        return $"func @case() -> {result} {{entry: %a: ti<{width}> = const {a.ToString(CultureInfo.InvariantCulture)} %b: ti<{width}> = const {b.ToString(CultureInfo.InvariantCulture)} %r: {result} = {name} {operands} ret %r}}";
    }
    internal static Outcome Execute(string op, int width, BigInteger a, BigInteger b, bool text = false) =>
        Capture(() => new TirInterpreter().Run(text ? TirParser.Parse(Text(op, width, a, b)) : Program(op, width, a, b)).Number);
}
