namespace Triad.Tir;

/// <summary>
/// Reference executor for validated typed SSA TIR. Each invocation owns its values, memory
/// state and instruction budget; optional arithmetic adapters do not replace control flow or
/// memory semantics.
/// </summary>
public sealed class TirInterpreter
{
    private readonly ITirArithmeticBackend? arithmeticBackend;
    private readonly ITirFloatArithmeticBackend? floatArithmeticBackend;

    /// <summary>
    /// Construct the interpreter with an optional checked integer arithmetic adapter and the
    /// ordinary reference float implementation.
    /// </summary>
    /// <param name="arithmeticBackend">Optional integer arithmetic adapter; null selects the exact reference implementation.</param>
    public TirInterpreter(ITirArithmeticBackend? arithmeticBackend = null)
        : this(arithmeticBackend, null)
    {
    }

    /// <summary>
    /// Construct with independent optional integer and floating-point arithmetic adapters;
    /// null means use the reference implementation.
    /// </summary>
    /// <param name="arithmeticBackend">Optional integer arithmetic adapter for the supported operations.</param>
    /// <param name="floatArithmeticBackend">Optional real float arithmetic adapter; null leaves reference float execution enabled.</param>
    public TirInterpreter(
        ITirArithmeticBackend? arithmeticBackend,
        ITirFloatArithmeticBackend? floatArithmeticBackend)
    {
        this.arithmeticBackend = arithmeticBackend;
        this.floatArithmeticBackend = floatArithmeticBackend;
    }

    /// <summary>
    /// Validate a raw parameterless TIR program and execute it with the supplied instruction
    /// and memory budgets.
    /// </summary>
    /// <param name="program">Raw TIR graph to validate before execution.</param>
    /// <param name="maxInstructions">Maximum executed instruction and terminator steps.</param>
    /// <param name="maxCells">Maximum retained logical buffer cells, including replacement staging.</param>
    /// <param name="maxAllocations">Maximum buffer allocation count.</param>
    /// <param name="output">Optional output stream; null writes print effects to Console.Out.</param>
    /// <returns>Typed entry return value, or void carrier.</returns>
    /// <exception cref="TirValidationException">The raw graph is invalid.</exception>
    public TirValue Run(TirProgram program, long maxInstructions = 100_000, long maxCells = 1_000_000, long maxAllocations = 10_000, TextWriter? output = null) =>
        Run(TirValidator.Validate(program), maxInstructions, maxCells, maxAllocations, output);

    /// <summary>
    /// Execute a validated program without runtime entry arguments, using a fresh run state.
    /// </summary>
    /// <param name="validated">Previously validated TIR graph, expected to admit no runtime arguments.</param>
    /// <param name="maxInstructions">Maximum executed instruction and terminator steps.</param>
    /// <param name="maxCells">Maximum logical cell budget.</param>
    /// <param name="maxAllocations">Maximum buffer allocations.</param>
    /// <param name="output">Optional output stream; null uses Console.Out.</param>
    /// <returns>Typed return value, or void carrier.</returns>
    public TirValue Run(ValidatedProgram validated, long maxInstructions = 100_000, long maxCells = 1_000_000, long maxAllocations = 10_000, TextWriter? output = null) =>
        RunWithArguments(validated, Array.Empty<EntryArgument>(), maxInstructions, maxCells, maxAllocations, output);

    /// <summary>
    /// Validate a raw program then execute it with typed entry arguments, output and explicit
    /// input/memory/instruction budgets.
    /// </summary>
    /// <param name="program">Raw TIR graph to validate.</param>
    /// <param name="arguments">Typed entry arguments in entry parameter order.</param>
    /// <param name="maxInstructions">Maximum executed instruction and terminator steps.</param>
    /// <param name="maxCells">Maximum retained host logical cells.</param>
    /// <param name="maxAllocations">Maximum buffer allocation count, including entry buffers.</param>
    /// <param name="output">Optional print destination; null uses Console.Out.</param>
    /// <param name="maxInputTextScalars">Maximum total admitted input text scalars.</param>
    /// <returns>Typed return value, or void carrier.</returns>
    /// <exception cref="TirValidationException">The raw graph is invalid.</exception>
    public TirValue RunWithArguments(TirProgram program, IReadOnlyList<EntryArgument> arguments,
        long maxInstructions = 100_000, long maxCells = 1_000_000, long maxAllocations = 10_000,
        TextWriter? output = null, long maxInputTextScalars = 1_000_000) =>
        RunWithArguments(TirValidator.Validate(program), arguments, maxInstructions, maxCells, maxAllocations, output, maxInputTextScalars);

    /// <summary>Invoke a fixed validated program with a fresh frame and checked typed inputs.</summary>
    /// <param name="validated">Previously validated TIR graph.</param>
    /// <param name="arguments">Typed arguments supplied in entry signature order, all validated before effects.</param>
    /// <param name="maxInstructions">Positive budget counting each executed instruction and terminator.</param>
    /// <param name="maxCells">Nonnegative host logical cell budget, including entry values and staging.</param>
    /// <param name="maxAllocations">Nonnegative buffer allocation budget, including input buffers.</param>
    /// <param name="output">Optional print destination; null uses Console.Out.</param>
    /// <param name="maxInputTextScalars">Nonnegative total input text scalar budget.</param>
    /// <returns>Typed entry return value, or void carrier.</returns>
    /// <exception cref="ArgumentNullException">The validated graph is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A run budget is negative, or the instruction budget is zero.</exception>
    /// <exception cref="EntryArgumentException">Typed input checks fail before execution.</exception>
    /// <exception cref="ExecutionLimitExceededException">The run attempts another instruction or terminator after exhausting its step budget.</exception>
    public TirValue RunWithArguments(ValidatedProgram validated, IReadOnlyList<EntryArgument> arguments,
        long maxInstructions = 100_000, long maxCells = 1_000_000, long maxAllocations = 10_000,
        TextWriter? output = null, long maxInputTextScalars = 1_000_000)
    {
        ArgumentNullException.ThrowIfNull(validated);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxInstructions);
        ArgumentOutOfRangeException.ThrowIfNegative(maxCells);
        ArgumentOutOfRangeException.ThrowIfNegative(maxAllocations);
        ArgumentOutOfRangeException.ThrowIfNegative(maxInputTextScalars);
        // The whole input set is checked before any program instruction or
        // output, including arguments that the body does not use.
        var memory = new MemoryState(maxCells, maxAllocations);
        RuntimeValue[] incoming = EntryBinding.Prepare(validated.EntryParameters, arguments, memory,
            maxCells, maxAllocations, maxInputTextScalars);
        var program = validated.Program;
        var values = new Dictionary<string, RuntimeValue>(StringComparer.Ordinal);
        var current = program.Entry;
        long remaining = maxInstructions;
        // Charge one executed instruction or terminator before its effects; throw on
        // exhaustion rather than partially executing the next operation.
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
            foreach (var op in block.Instructions)
                if (op.Dest is not null) values.Remove(op.Dest);
            for (int i = 0; i < block.Parameters.Count; i++) values[block.Parameters[i].Name] = incoming[i];
            foreach (var instruction in block.Instructions)
            {
                CountStep();
                if(instruction is PrintOp print){MemoryState.Print(values[print.Value],output??Console.Out);continue;}
                if (instruction is ReserveOp reserve)
                {
                    memory.Reserve(values[reserve.Buffer], values[reserve.Minimum].Number);
                    continue;
                }
                if (instruction is PushAdaptiveOp adaptive)
                {
                    PushAdaptive(memory, values[adaptive.Buffer], values[adaptive.Value].Scalar);
                    continue;
                }
                if (instruction is PushManyOp many)
                {
                    memory.PushMany(values[many.Buffer], values[many.Source], many.Policy);
                    continue;
                }
                if (instruction is PushInPlaceOp push)
                {
                    values[push.Buffer].Buffer!.PushInPlace(values[push.Value].Scalar);
                    continue;
                }
                if (instruction is StoreOp store)
                {
                    MemoryState.Store(values[store.Buffer], values[store.Index].Number, values[store.Value].Scalar);
                    continue;
                }
                values[instruction.Dest!] = instruction switch
                {
                    ComplexOp cx => ComplexExecution.Run(cx, values[cx.Left].Scalar,
                        cx.Right is null ? default : values[cx.Right].Scalar),
                    FloatConstOp a=>FloatExecution.Constant(a),
                    FloatSpecialOp a=>FloatExecution.Special(a),
                    FloatBinaryOp a=>ExecuteFloatArithmetic(a,values[a.Left].Scalar,values[a.Right].Scalar),
                    FloatCompareOp a=>FloatExecution.Compare(a.Predicate,values[a.Left].Scalar.Float!,values[a.Right].Scalar.Float!),
                    FloatClassOp a=>FloatExecution.Classify(a.Class,values[a.Operand].Scalar.Float!),
                    FloatConvertOp a=>FloatExecution.Convert(a,values[a.Operand].Scalar),
                    BufferCopyOp a=>memory.Copy(values[a.Buffer]),
                    BufferSnapshotOp a=>memory.Copy(values[a.Buffer]), // eager reference semantics
                    BufferDeepCopyOp a=>memory.DeepCopy(values[a.Buffer]),
                    BufferConcatOp a=>memory.Concat(values[a.Left],values[a.Right]),
                    BufferSliceOp a=>memory.Slice(values[a.Buffer],values[a.Start].Number,values[a.Count].Number),
                    TextCopyOp a=>TextOperations.Copy(values[a.Operand].Scalar),
                    TextSliceOp a=>TextOperations.Slice(values[a.Operand].Scalar,values[a.Start].Number,values[a.Count].Number),
                    TextConcatOp a=>TextOperations.Concat(values[a.Left].Scalar,values[a.Right].Scalar),
                    TextFormatOp a=>TextOperations.Format(values[a.Operand],a.Exact),
                    TextCountOp a=>TextOperations.Count(values[a.Operand].Scalar,a.ResultType),
                    TextAtOp a=>TextOperations.At(values[a.Operand].Scalar,values[a.Index].Number),
                    TextCompareOp a=>TextOperations.Compare(values[a.Left].Scalar,values[a.Right].Scalar),
                    TextConstOp c=>c.Value,
                    ConstOp c => c.Value,
                    CapacityAllocOp a => memory.Allocate(a.ResultType, values[a.Length].Number,
                        values[a.Capacity].Number, a.FixedCapacity, a.FixedLength),
                    CapacityOp a => TirValue.Create(a.ResultType, values[a.Buffer].Buffer!.Cells.Length),
                    AllocOp a => memory.Allocate(a.ResultType, values[a.Count].Number),
                    PopOp a => values[a.Buffer].Buffer!.Pop(),
                    PopManyOp a => memory.PopMany(values[a.Buffer], values[a.Count].Number),
                    LoadOp a => MemoryState.Load(values[a.Buffer], values[a.Index].Number),
                    LengthOp a => MemoryState.Length(values[a.Buffer], a.ResultType),
                    AddOp a => ExecuteArithmetic(TirArithmeticOperation.Add, a.ResultType, values[a.Left].Scalar, values[a.Right].Scalar),
                    SubOp a => ExecuteArithmetic(TirArithmeticOperation.Subtract, a.ResultType, values[a.Left].Scalar, values[a.Right].Scalar),
                    MulOp a => ExecuteArithmetic(TirArithmeticOperation.Multiply, a.ResultType, values[a.Left].Scalar, values[a.Right].Scalar),
                    DivOp a => ExecuteArithmetic(TirArithmeticOperation.Divide, a.ResultType, values[a.Left].Scalar, values[a.Right].Scalar),
                    RemOp a => ExecuteArithmetic(TirArithmeticOperation.Remainder, a.ResultType, values[a.Left].Scalar, values[a.Right].Scalar),
                    NegOp a => ExecuteArithmetic(TirArithmeticOperation.Negate, a.ResultType, values[a.Operand].Scalar, null),
                    ConvertOp a => TirValue.Create(a.ResultType, values[a.Operand].Number),
                    EnumCheckOp a => EnumRuntime.Check(values[a.Operand].Scalar, a.ResultType, a.AllowedValues),
                    Select3Op s => values[values[s.Condition].Number.Sign switch
                    {
                        -1 => s.Negative,
                        0 => s.Zero,
                        1 => s.Positive,
                        _ => throw new InvalidOperationException("Invalid trit.")
                    }],
                    CmpBandOp c => CompareBand(values[c.Left].Scalar, values[c.Right].Scalar, values[c.Tolerance].Scalar),
                    TritShiftOp a => Tritwise.Shift(a.Operation, a.ResultType, values[a.Value].Number, values[a.Count].Number),
                    TritExtractOp a => Tritwise.Extract(values[a.Value].Scalar, values[a.Index].Number),
                    TritInsertOp a => Tritwise.Insert(values[a.Value].Scalar, values[a.Index].Number, values[a.Digit].Number),
                    TritwiseOp a => Tritwise.Apply(a.Operation, a.ResultType, values[a.Left].Number, values[a.Right].Number),
                    TritwiseNegOp a => TirValue.Create(a.ResultType, -values[a.Operand].Number),
                    AbsOp a => TirValue.Create(a.ResultType, System.Numerics.BigInteger.Abs(values[a.Operand].Number)),
                    MinOp a => TirValue.Create(a.ResultType, System.Numerics.BigInteger.Min(values[a.Left].Number, values[a.Right].Number)),
                    MaxOp a => TirValue.Create(a.ResultType, System.Numerics.BigInteger.Max(values[a.Left].Number, values[a.Right].Number)),
                    RangeOp a => CompareRange(values[a.Value].Scalar, values[a.Minimum].Scalar, values[a.Maximum].Scalar),
                    Cmp3Op c => ExecuteArithmetic(TirArithmeticOperation.Compare, TirType.Trit, values[c.Left].Scalar, values[c.Right].Scalar),
                    _ => throw new InvalidOperationException("Validated program contains an unknown instruction.")
                };
            }
            CountStep();
            if (block.Terminator is ReturnVoid) return TirValue.Void;
            if (block.Terminator is Return ret) return values[ret.Value].Scalar;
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

    /// <summary>
    /// Dispatch integer arithmetic to the configured backend if present; otherwise implement
    /// checked exact integer operations and construct a range-checked result.
    /// </summary>
    /// <param name="operation">Validated integer operation selector.</param>
    /// <param name="resultType">Declared destination type.</param>
    /// <param name="left">Typed left or unary input.</param>
    /// <param name="right">Second operand for binary operations; null for negation.</param>
    /// <returns>Typed checked arithmetic result, or ordering trit for comparison.</returns>
    private TirValue ExecuteArithmetic(
        TirArithmeticOperation operation,
        TirType resultType,
        TirValue left,
        TirValue? right)
    {
        if (arithmeticBackend is not null)
            return arithmeticBackend.Execute(operation, resultType, left, right);

        return operation switch
        {
            TirArithmeticOperation.Add => TirValue.Create(resultType, left.Number + right!.Value.Number),
            TirArithmeticOperation.Subtract => TirValue.Create(resultType, left.Number - right!.Value.Number),
            TirArithmeticOperation.Multiply => TirValue.Create(resultType, left.Number * right!.Value.Number),
            TirArithmeticOperation.Divide => TirValue.Create(resultType, left.Number / right!.Value.Number),
            TirArithmeticOperation.Remainder => TirValue.Create(resultType, left.Number % right!.Value.Number),
            TirArithmeticOperation.Negate => TirValue.Create(resultType, -left.Number),
            TirArithmeticOperation.Compare => TirValue.Create(TirType.Trit, left.Number.CompareTo(right!.Value.Number)),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
    }

    /// <summary>
    /// Dispatch a float binary instruction through the configured arithmetic adapter or the
    /// shared reference execution implementation.
    /// </summary>
    /// <param name="instruction">Validated float binary instruction carrying result format, operation and rounding.</param>
    /// <param name="left">Resolved left float carrier.</param>
    /// <param name="right">Resolved right float carrier.</param>
    /// <returns>Typed rounded result from the selected implementation.</returns>
    private TirValue ExecuteFloatArithmetic(FloatBinaryOp instruction, TirValue left, TirValue right) =>
        floatArithmeticBackend is null
            ? FloatExecution.Binary(instruction, left.Float!, right.Float!)
            : floatArithmeticBackend.Execute(instruction, left, right);

    /// <summary>
    /// Compare the exact difference of two numeric operands with a nonnegative tolerance,
    /// returning negative, zero or positive trit according to the inclusive band.
    /// </summary>
    /// <param name="left">Left numerical operand.</param>
    /// <param name="right">Right numerical operand.</param>
    /// <param name="tolerance">Nonnegative absolute tolerance.</param>
    /// <returns>Ordering trit: zero inside the inclusive band, otherwise sign of the exact difference.</returns>
    /// <exception cref="InvalidToleranceException">The tolerance is negative.</exception>
    private static TirValue CompareBand(TirValue left, TirValue right, TirValue tolerance)
    {
        if (tolerance.Number.Sign < 0) throw new InvalidToleranceException();
        // This difference is mathematical, not a ti<N> intermediate value.
        var difference = left.Number - right.Number;
        int result = System.Numerics.BigInteger.Abs(difference) <= tolerance.Number ? 0 : difference.Sign;
        return TirValue.Create(TirType.Trit, result);
    }
    /// <summary>
    /// Classify a value relative to inclusive minimum/maximum bounds and reject an inverted
    /// range.
    /// </summary>
    /// <param name="value">Numeric value to classify.</param>
    /// <param name="minimum">Inclusive lower bound.</param>
    /// <param name="maximum">Inclusive upper bound.</param>
    /// <returns>Ordering trit for below, inside or above the range.</returns>
    /// <exception cref="InvalidRangeException">The lower bound exceeds the upper bound.</exception>
    private static TirValue CompareRange(TirValue value, TirValue minimum, TirValue maximum)
    {
        if (minimum.Number > maximum.Number) throw new InvalidRangeException();
        return TirValue.Create(TirType.Trit, value.Number < minimum.Number ? -1 : value.Number > maximum.Number ? 1 : 0);
    }

    /// <summary>
    /// Delegate adaptive array append to the run's memory state, which owns capacity policy
    /// and accounting.
    /// </summary>
    /// <param name="memory">Per-run memory manager owning capacity and resource accounting.</param>
    /// <param name="receiver">Runtime value referencing the append destination.</param>
    /// <param name="element">Validated element to append.</param>
    internal static void PushAdaptive(MemoryState memory, RuntimeValue receiver, TirValue element)
        => memory.PushAdaptive(receiver, element);
}
