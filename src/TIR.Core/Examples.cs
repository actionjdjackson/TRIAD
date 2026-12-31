namespace Triad.Tir;

/// <summary>
/// Small object-built TIR demonstrations of three-way branching and SSA loops, independent of
/// the textual parser.
/// </summary>
public static class Examples
{
    /// <summary>
    /// Build a three-way branch example using the supplied integer input and distinct result
    /// arms.
    /// </summary>
    public static TirProgram Diamond(int input)
    {
        var ti = TirType.Ti(12);
        // Construct one branch arm with a constant SSA result and an edge forwarding that
        // value to the merge block.
        TirBlock Arm(string name, int value) => new([], [new ConstOp(name, TirValue.Create(ti, value))],
            new Branch(new BranchTarget("merge", name)));
        return new("entry", ti, new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], [
                new ConstOp("%a", TirValue.Create(ti, input)),
                new ConstOp("%five", TirValue.Create(ti, 5)),
                new ConstOp("%ten", TirValue.Create(ti, 10)),
                new AddOp("%sum", ti, "%a", "%five"),
                new Cmp3Op("%cmp", "%sum", "%ten")],
                new Switch3("%cmp", new("less"), new("equal"), new("greater"))),
            ["less"] = Arm("%less", -1),
            ["equal"] = Arm("%equal", 0),
            ["greater"] = Arm("%greater", 1),
            ["merge"] = new([new("%result", ti)], [], new Return("%result"))
        });
    }

    // Sum 1..n with loop-carried index and accumulator block parameters.
    public static TirProgram Sum(int n)
    {
        var ti = TirType.Ti(12);
        return new("entry", ti, new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], [new ConstOp("%zero", TirValue.Create(ti, 0)),
                new ConstOp("%one", TirValue.Create(ti, 1)), new ConstOp("%n", TirValue.Create(ti, n))],
                new Branch(new("loop", "%one", "%zero"))),
            ["loop"] = new([new("%i", ti), new("%acc", ti)], [new Cmp3Op("%cmp", "%i", "%n")],
                new Switch3("%cmp", new("body"), new("body"), new("exit", "%acc"))),
            ["body"] = new([], [new AddOp("%nextAcc", ti, "%acc", "%i"), new AddOp("%nextI", ti, "%i", "%one")],
                new Branch(new("loop", "%nextI", "%nextAcc"))),
            ["exit"] = new([new("%answer", ti)], [], new Return("%answer"))
        });
    }

    // Factorial exercises multiplication and subtraction on repeated loop visits.
    public static TirProgram Factorial(int n)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);
        var ti = TirType.Ti(64);
        return new("entry", ti, new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], [new ConstOp("%n", TirValue.Create(ti, n)),
                new ConstOp("%one", TirValue.Create(ti, 1))], new Branch(new("loop", "%n", "%one"))),
            ["loop"] = new([new("%i", ti), new("%acc", ti)], [new Cmp3Op("%cmp", "%i", "%one")],
                new Switch3("%cmp", new("exit", "%acc"), new("exit", "%acc"), new("body"))),
            ["body"] = new([], [new MulOp("%product", ti, "%acc", "%i"), new SubOp("%next", ti, "%i", "%one")],
                new Branch(new("loop", "%next", "%product"))),
            ["exit"] = new([new("%answer", ti)], [], new Return("%answer"))
        });
    }
}
