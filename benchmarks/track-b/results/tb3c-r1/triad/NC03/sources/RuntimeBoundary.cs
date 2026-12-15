using System.Numerics;
using Triad.Tir;

// Authored, semantics-bearing host support: include in Track B source accounting.
internal sealed class RejectedInputException(OverflowException cause)
    : Exception(cause.Message, cause) { }

internal static class RuntimeBoundary
{
    internal static (string Name, TirType First, TirType Second, TirType Result)
        Describe(string contract, string mode) => (contract, mode) switch
    {
        ("B01", "add") => ("B01-add", TirType.Ti(2), TirType.Ti(2), TirType.Ti(2)),
        ("B02", "select") => ("B02-select", TirType.Trit, TirType.Ti(2), TirType.Ti(2)),
        ("B02", "trace") => ("B02-trace", TirType.Trit, TirType.Ti(2), TirType.Ti(2)),
        ("B03", "std") => ("B03-std", TirType.Trit, TirType.Trit, TirType.Trit),
        ("B03", "Consensus") => ("B03-Consensus", TirType.Trit, TirType.Trit, TirType.Trit),
        ("B03", "scope") => ("B03-scope", TirType.Trit, TirType.Trit, TirType.Void),
        _ => throw new ArgumentException("Unknown contract/mode")
    };

    internal static ValidatedProgram Bind(TirProgram template, TirType firstType,
        TirType secondType, BigInteger first, BigInteger second)
    {
        var entry = template.Blocks[template.Entry];
        // The fixed, compiler-generated driver starts with two typed input slots.
        // Refuse unexpected lowering instead of guessing which constants to replace.
        if (entry.Parameters.Count != 0 || entry.Instructions.Count < 2 ||
            entry.Instructions[0] is not ConstOp x ||
            entry.Instructions[1] is not ConstOp y ||
            x.Value.Type != firstType || y.Value.Type != secondType ||
            x.Value.Number != BigInteger.Zero || y.Value.Number != BigInteger.One)
            throw new InvalidOperationException("TB3A input slot layout changed.");
        TirValue a, b;
        try
        {
            a = TirValue.Create(firstType, BigInteger.Min((firstType == TirType.Trit ? 1 : 4), BigInteger.Max(-(firstType == TirType.Trit ? 1 : 4), first)));
            b = TirValue.Create(secondType, BigInteger.Min((secondType == TirType.Trit ? 1 : 4), BigInteger.Max(-(secondType == TirType.Trit ? 1 : 4), second)));
        }
        catch (OverflowException e) { throw new RejectedInputException(e); }
        // Both checked constructions precede all contract execution.
        var instructions = entry.Instructions.ToArray();
        instructions[0] = x with { Value = a };
        instructions[1] = y with { Value = b };
        var blocks = template.Blocks.ToDictionary(p => p.Key, p => p.Value,
            StringComparer.Ordinal);
        blocks[template.Entry] = entry with { Instructions = instructions };
        return TirValidator.Validate(template with { Blocks = blocks });
    }
}
