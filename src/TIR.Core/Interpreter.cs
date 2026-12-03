namespace Triad.Tir;

public sealed class ExecutionLimitExceededException(long limit)
    : Exception($"Execution limit of {limit} instructions/terminators exceeded.");

public sealed class InvalidToleranceException()
    : Exception("tcmp.band requires a nonnegative tolerance.");

public sealed class TirInterpreter
{
    public TirValue Run(TirProgram program, long maxInstructions = 100_000) =>
        Run(TirValidator.Validate(program), maxInstructions);

    public TirValue Run(ValidatedProgram validated, long maxInstructions = 100_000)
    {
        ArgumentNullException.ThrowIfNull(validated);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxInstructions);
        var program = validated.Program;
        var values = new Dictionary<string, TirValue>(StringComparer.Ordinal);
        var current = program.Entry;
        TirValue[] incoming = [];
        long remaining = maxInstructions;
        void CountStep()
        {
            // Decrement a budget rather than incrementing a potentially overflowing counter.
            if (remaining == 0) throw new ExecutionLimitExceededException(maxInstructions);
            remaining--;
        }
        while (true)
        {
            var block = program.Blocks[current];
            // Discard this block's previous dynamic instance. Dominance validation
            // ensures other blocks cannot observe stale, non-dominating values.
            foreach (var op in block.Instructions) values.Remove(op.Dest);
            for (int i = 0; i < block.Parameters.Count; i++) values[block.Parameters[i].Name] = incoming[i];
            foreach (var instruction in block.Instructions)
            {
                CountStep();
                values[instruction.Dest] = instruction switch
                {
                    ConstOp c => c.Value,
                    AddOp a => TirValue.Create(a.ResultType, values[a.Left].Number + values[a.Right].Number),
                    SubOp a => TirValue.Create(a.ResultType, values[a.Left].Number - values[a.Right].Number),
                    MulOp a => TirValue.Create(a.ResultType, values[a.Left].Number * values[a.Right].Number),
                    DivOp a => TirValue.Create(a.ResultType, values[a.Left].Number / values[a.Right].Number),
                    RemOp a => TirValue.Create(a.ResultType, values[a.Left].Number % values[a.Right].Number),
                    NegOp a => TirValue.Create(a.ResultType, -values[a.Operand].Number),
                    ConvertOp a => TirValue.Create(a.ResultType, values[a.Operand].Number),
                    Select3Op s => values[values[s.Condition].Number.Sign switch
                    {
                        -1 => s.Negative,
                        0 => s.Zero,
                        1 => s.Positive,
                        _ => throw new InvalidOperationException("Invalid trit.")
                    }],
                    CmpBandOp c => CompareBand(values[c.Left], values[c.Right], values[c.Tolerance]),
                    Cmp3Op c => TirValue.Create(TirType.Trit, values[c.Left].Number.CompareTo(values[c.Right].Number)),
                    _ => throw new InvalidOperationException("Validated program contains an unknown instruction.")
                };
            }
            CountStep();
            if (block.Terminator is Return ret) return values[ret.Value];
            var target = block.Terminator switch
            {
                Branch b => b.Target,
                Switch3 s => values[s.Condition].Number.Sign switch
                {
                    -1 => s.Less,
                    0 => s.Equal,
                    1 => s.Greater,
                    _ => throw new InvalidOperationException("Invalid trit.")
                },
                _ => throw new InvalidOperationException("Invalid validated terminator.")
            };
            // Capture every argument before rebinding ANY destination parameter.
            // This is essential for self-loop permutations such as loop(%y, %x).
            incoming = target.Arguments.Select(name => values[name]).ToArray();
            current = target.Block;
        }
    }
    private static TirValue CompareBand(TirValue left, TirValue right, TirValue tolerance)
    {
        if (tolerance.Number.Sign < 0) throw new InvalidToleranceException();
        // This difference is mathematical, not a ti<N> intermediate value.
        var difference = left.Number - right.Number;
        int result = System.Numerics.BigInteger.Abs(difference) <= tolerance.Number ? 0 : difference.Sign;
        return TirValue.Create(TirType.Trit, result);
    }
}
