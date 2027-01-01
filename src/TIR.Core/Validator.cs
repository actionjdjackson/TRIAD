using Triad.Float;

namespace Triad.Tir;

/// <summary>
/// Trust boundary for raw TIR programs, enforcing type validity, instruction-specific
/// contracts, SSA uniqueness/dominance, reachable CFG structure and exact edge signatures on
/// a copied graph.
/// </summary>
public static class TirValidator
{
    /// <summary>
    /// Reject adaptive append instructions at targets that have not implemented the operation
    /// rather than silently lowering incompatible semantics.
    /// </summary>
    /// <param name="validated">Validated graph to scan before target lowering.</param>
    /// <exception cref="NotSupportedException">An adaptive append instruction is present.</exception>
    internal static void RejectAdaptivePush(ValidatedProgram validated)
    {
        if (validated.Program.Blocks.Values.Any(b => b.Instructions.Any(op => op is PushAdaptiveOp)))
            throw new NotSupportedException("mem.push.adaptive requires the TIR interpreter, NativeAOT, or expanded v5 with adaptive push enabled.");
    }

    /// <summary>
    /// Reject bulk mutation instructions at targets without the corresponding memory
    /// contract.
    /// </summary>
    /// <param name="validated">Validated graph to scan before target lowering.</param>
    /// <exception cref="NotSupportedException">A bulk append or bulk pop instruction is present.</exception>
    internal static void RejectBulkMutation(ValidatedProgram validated)
    {
        if (validated.Program.Blocks.Values.Any(b => b.Instructions.Any(op => op is PushManyOp or PopManyOp)))
            throw new NotSupportedException("mem.push.many and mem.pop.many require the TIR interpreter, NativeAOT, or expanded v5 array-identity bulk mutation.");
    }

    /// <summary>
    /// Identify explicitly admitted protected float formats, char, string and complex payload
    /// types.
    /// </summary>
    /// <param name="t">Candidate element type, possibly null.</param>
    /// <returns>True for the explicitly admitted protected float, char, string or complex types.</returns>
    private static bool ProtectedFloatCharStringOrComplex(TirType? t) =>
        t == TirType.Tf(18, 9) || t == TirType.Tf(21, 6) || t == TirType.Char || t == TirType.String || t?.IsComplex == true;
    /// <summary>
    /// Test the supported element types for the protected array instruction subset.
    /// </summary>
    /// <param name="t">Candidate element type, possibly null.</param>
    /// <returns>True for protected array element types, including scalar widths at most 27.</returns>
    private static bool SupportedArrayElement(TirType? t) =>
        t is { IsScalar: true, Width: <= 27 } || ProtectedFloatCharStringOrComplex(t);

    /// <summary>
    /// Location and type of an SSA definition, including defining block and instruction
    /// position for dominance checks.
    /// </summary>
    /// <param name="Type">Validated representation type of the definition.</param>
    /// <param name="Block">Label of its defining basic block.</param>
    /// <param name="Position">Definition position within the block, including the sentinel used for block parameters.</param>
    private sealed record Definition(TirType Type, string Block, int Position);
    /// <summary>
    /// Throw a coded semantic validation diagnostic.
    /// </summary>
    /// <param name="code">Stable diagnostic code.</param>
    /// <param name="message">Human-readable validation message.</param>
    /// <exception cref="TirValidationException">Always raised with the supplied code and message.</exception>
    private static void Fail(string code, string message) => throw new TirValidationException(code, message);
    /// <summary>
    /// Reject invalid or missing IR names before using them as graph keys.
    /// </summary>
    /// <param name="name">Candidate IR name, possibly absent.</param>
    /// <param name="context">Context displayed when reporting an invalid name.</param>
    private static void Name(string? name, string context)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsWhiteSpace))
            Fail("InvalidName", $"Missing or whitespace-containing name in {context}.");
    }
    /// <summary>
    /// Reject malformed or unsupported TIR value-type descriptors before inspecting their
    /// operands.
    /// </summary>
    /// <param name="type">Candidate descriptor, possibly absent.</param>
    /// <param name="context">Context displayed when reporting an invalid type.</param>
    private static void Type(TirType? type, string context)
    {
        if (type is null || !type.IsValid) Fail("InvalidType", $"Invalid type in {context}.");
    }

    /// <summary>
    /// Snapshot the input graph, discover definitions and control-flow predecessors, validate
    /// reachability/dominators and check every instruction, effect and terminator before
    /// returning the trusted wrapper.
    /// </summary>
    /// <param name="program">Raw program graph; caller must not concurrently mutate its collections during validation.</param>
    /// <returns>Trusted wrapper around the validated detached snapshot.</returns>
    /// <exception cref="TirValidationException">The input fails shape, typing, control-flow or SSA validation.</exception>
    public static ValidatedProgram Validate(TirProgram program)
    {
        // Copy all caller-owned collections before checking them. Concurrent
        // mutation during this call is unsupported; later mutation is harmless.
        var p = Snapshot(program);
        var definitions = new Dictionary<string, Definition>(StringComparer.Ordinal);
        var predecessors = p.Blocks.Keys.ToDictionary(k => k, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var (label, block) in p.Blocks)
        {
            // Register one globally unique typed SSA definition and reject invalid
            // names/types or duplicate definitions.
            void Define(string name, TirType type, int position)
            {
                Name(name, label);
                Type(type, name);
                if (!definitions.TryAdd(name, new(type, label, position)))
                    Fail("DuplicateDefinition", $"SSA name '{name}' is defined more than once.");
            }
            foreach (var parameter in block.Parameters)
            {
                Define(parameter.Name, parameter.Type, -1);
                if (label == p.Entry && (parameter.Type.IsComplex || parameter.Type.ElementType?.IsComplex == true))
                    Fail("UnsupportedEntryType", "Complex scalar and complex-array entry arguments have no external ABI.");
            }
            for (int i = 0; i < block.Instructions.Count; i++)
            {
                var op = block.Instructions[i];
                if (op is StoreOp or PushAdaptiveOp or PushInPlaceOp or PushManyOp or ReserveOp or PrintOp)
                {
                    if (op.Dest is not null) Fail("InvalidDestination", "Effect instructions have no result.");
                    continue;
                }
                TirType type = op switch
                {
                    ComplexOp a=>a.ResultType,
                    FloatConstOp a=>a.ResultType,FloatSpecialOp a=>a.ResultType,FloatBinaryOp a=>a.ResultType,
                    FloatConvertOp a=>a.ResultType,FloatCompareOp or FloatClassOp=>TirType.Bool,
                    BufferCopyOp a=>a.ResultType,BufferSnapshotOp a=>a.ResultType,BufferDeepCopyOp a=>a.ResultType,BufferConcatOp a=>a.ResultType,BufferSliceOp a=>a.ResultType,
                    TextConcatOp or TextFormatOp or TextSliceOp or TextCopyOp=>TirType.String,TextCountOp a=>a.ResultType,
                    TextAtOp=>TirType.Char,TextCompareOp=>TirType.Trit,
                    TextConstOp c=>c.Value.Type,
                    ConstOp c => c.Value.Type,
                    CapacityAllocOp a => a.ResultType,
                    CapacityOp a => a.ResultType,
                    AllocOp a => a.ResultType,
                    LengthOp a => a.ResultType,
                    PopOp a => a.ResultType,
                    PopManyOp a => a.ResultType,
                    LoadOp a => a.ResultType,
                    AddOp a => a.ResultType,
                    SubOp a => a.ResultType,
                    MulOp a => a.ResultType,
                    DivOp a => a.ResultType,
                    RemOp a => a.ResultType,
                    NegOp a => a.ResultType,
                    ConvertOp a => a.ResultType,
                    EnumCheckOp a => a.ResultType,
                    Select3Op s => s.ResultType,
                    TritShiftOp a => a.ResultType,
                    TritInsertOp a => a.ResultType,
                    TritExtractOp => TirType.Trit,
                    TritwiseOp a => a.ResultType,
                    TritwiseNegOp a => a.ResultType,
                    AbsOp a => a.ResultType,
                    MinOp a => a.ResultType,
                    MaxOp a => a.ResultType,
                    RangeOp => TirType.Trit,
                    Cmp3Op => TirType.Trit,
                    CmpBandOp => TirType.Trit,
                    _ => throw new TirValidationException("UnknownInstruction", $"Unsupported instruction in {label}.")
                };
                Define(op.Dest!, type, i);
                if (op is ConstOp cv && (!type.IsScalar || cv.Value.Complex is not null || cv.Value.Float is not null || cv.Value.Text is not null)) Fail("TypeMismatch", "Constants must be scalar.");
                if (op is ConstOp constant && (constant.Value.Number < type.MinValue || constant.Value.Number > type.MaxValue))
                    Fail("ConstantOutOfRange", $"Constant '{op.Dest}' does not fit {type}.");
            }
            foreach (var edge in Edges(block.Terminator))
            {
                if (!p.Blocks.ContainsKey(edge.Block)) Fail("UnknownTarget", $"Block '{label}' targets missing block '{edge.Block}'.");
                if (edge.Block == p.Entry) Fail("EntryPredecessor", "Entry cannot have incoming control-flow edges.");
                predecessors[edge.Block].Add(label);
            }
        }

        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        pending.Push(p.Entry);
        while (pending.TryPop(out var label))
            if (reachable.Add(label))
                foreach (var edge in Edges(p.Blocks[label].Terminator)) pending.Push(edge.Block);
        foreach (var label in p.Blocks.Keys)
            if (!reachable.Contains(label)) Fail("UnreachableBlock", $"Block '{label}' is unreachable from entry.");

        // Standard fixed-point dominators, including cyclic and irreducible CFGs.
        var dominators = p.Blocks.Keys.ToDictionary(k => k,
            k => k == p.Entry ? new HashSet<string>([k], StringComparer.Ordinal)
                : new HashSet<string>(reachable, StringComparer.Ordinal), StringComparer.Ordinal);
        bool changed;
        do
        {
            changed = false;
            foreach (var label in p.Blocks.Keys.Where(k => k != p.Entry))
            {
                var next = new HashSet<string>(reachable, StringComparer.Ordinal);
                foreach (var pred in predecessors[label]) next.IntersectWith(dominators[pred]);
                next.Add(label);
                if (!next.SetEquals(dominators[label])) { dominators[label] = next; changed = true; }
            }
        } while (changed);

        foreach (var (label, block) in p.Blocks)
        {
            // Resolve a use to its definition and enforce dominance, including same-block
            // instruction ordering.
            TirType Use(string name, int position)
            {
                Name(name, label);
                if (!definitions.TryGetValue(name, out var definition))
                    throw new TirValidationException("UndefinedValue", $"Unknown SSA name '{name}' in '{label}'.");
                if (definition.Block == label)
                {
                    if (definition.Position >= position)
                        Fail("UseBeforeDefinition", $"'{name}' is used before its definition in '{label}'.");
                }
                else if (!dominators[label].Contains(definition.Block))
                    Fail("DominanceViolation", $"Definition of '{name}' in '{definition.Block}' does not dominate '{label}'.");
                return definition.Type;
            }
            // Validate matching operand/result types for a numeric binary operation and
            // reject unsupported types before execution.
            void Binary(TirType result, string leftName, string rightName, string op, string? dest, int position)
            {
                var left = Use(leftName, position);
                var right = Use(rightName, position);
                if (result.Kind != "ti" || left != result || right != result)
                    Fail("TypeMismatch", $"{op} '{dest}' requires two operands of its exact ti<N> result type.");
            }
            for (int i = 0; i < block.Instructions.Count; i++)
            {
                switch (block.Instructions[i])
                {
                    case ComplexOp cx:
                    {
                        var left = Use(cx.Left, i);
                        var right = cx.Right is null ? null : Use(cx.Right, i);
                        var result = cx.ResultType;
                        bool validComplex = cx.Operation switch
                        {
                            ComplexKind.Make => result.IsComplex && left == result.Component && right == left,
                            ComplexKind.Eq or ComplexKind.Ne => left.IsComplex && right == left && result == TirType.Bool,
                            ComplexKind.Add or ComplexKind.Sub or ComplexKind.Mul or ComplexKind.Div =>
                                left.IsComplex && right == left && result == left,
                            ComplexKind.Conj or ComplexKind.Neg => left.IsComplex && right is null && result == left,
                            ComplexKind.Real or ComplexKind.Imag or ComplexKind.Abs2 =>
                                left.IsComplex && right is null && result == left.Component,
                            _ => false
                        };
                        if (!validComplex) Fail("TypeMismatch", "Invalid complex operation, arity or format.");
                        if (!Enum.IsDefined(cx.Rounding) || (cx.Rounding != TieMode.EvenRank &&
                            cx.Operation is not (ComplexKind.Add or ComplexKind.Sub or ComplexKind.Mul
                                or ComplexKind.Div or ComplexKind.Abs2)))
                            Fail("InvalidRounding", "Invalid complex rounding mode.");
                        break;
                    }
                    case FloatConstOp a:
                        if(!a.ResultType.IsFloat)Fail("TypeMismatch","fconst requires a float result.");
                        if(a.Value.Denominator.IsZero)Fail("InvalidFloatConstant","Rational float constants require a nonzero denominator.");
                        if(!Enum.IsDefined(a.Rounding))Fail("InvalidRounding","Unknown float rounding mode.");
                        break;
                    case FloatSpecialOp a:
                        if(!a.ResultType.IsFloat)Fail("TypeMismatch","Float special requires a float result.");
                        if(a.Kind is not (FloatKind.NaN or FloatKind.PositiveInfinity or FloatKind.NegativeInfinity))Fail("InvalidFloatConstant","Unknown float special value.");
                        break;
                    case FloatBinaryOp a:
                        var fl=Use(a.Left,i);var fr=Use(a.Right,i);
                        if(!a.ResultType.IsFloat||fl!=a.ResultType||fr!=a.ResultType)Fail("TypeMismatch","Float arithmetic requires two operands of its exact result format.");
                        if(!Enum.IsDefined(a.Operation))Fail("UnknownOperation","Unknown float arithmetic operation.");
                        if(!Enum.IsDefined(a.Rounding))Fail("InvalidRounding","Unknown float rounding mode.");
                        break;
                    case FloatCompareOp a:
                        var cl=Use(a.Left,i);var cr=Use(a.Right,i);
                        if(!cl.IsFloat||cl!=cr)Fail("TypeMismatch","Float comparison requires two matching float formats.");
                        if(!Enum.IsDefined(a.Predicate))Fail("UnknownOperation","Unknown float predicate.");
                        break;
                    case FloatClassOp a:
                        if(!Use(a.Operand,i).IsFloat)Fail("TypeMismatch","Float classification requires a float operand.");
                        if(!Enum.IsDefined(a.Class))Fail("UnknownOperation","Unknown float classification.");
                        break;
                    case FloatConvertOp a:
                        var input=Use(a.Operand,i);
                        bool valid=a.Conversion switch {
                            FloatConversion.Format=>input.IsFloat&&a.ResultType.IsFloat,
                            FloatConversion.FromInteger=>input.Kind=="ti"&&a.ResultType.IsFloat,
                            FloatConversion.ToInteger=>input.IsFloat&&a.ResultType.Kind=="ti",_=>false};
                        if(!valid)Fail("TypeMismatch","Invalid float conversion operand or destination type.");
                        if(!Enum.IsDefined(a.Rounding)||a.Conversion==FloatConversion.ToInteger&&a.Rounding!=TieMode.TowardZero)Fail("InvalidRounding","Float-to-integer truncates toward zero; other conversions require a valid tie policy.");
                        break;
                    case TextCopyOp a:
                        if(Use(a.Operand,i)!=TirType.String)Fail("TypeMismatch","text.copy requires a string.");
                        break;
                    case TextSliceOp a:
                        if(Use(a.Operand,i)!=TirType.String||Use(a.Start,i).Kind!="ti"||Use(a.Count,i).Kind!="ti")Fail("TypeMismatch","text.slice requires string and integer start/count.");
                        break;
                    case TextConcatOp a:
                        if(Use(a.Left,i)!=TirType.String||Use(a.Right,i)!=TirType.String)Fail("TypeMismatch","text.concat requires two strings.");
                        break;
                    case TextFormatOp a:Use(a.Operand,i);break;
                    case TextCountOp a:
                        if(Use(a.Operand,i)!=TirType.String||a.ResultType.Kind!="ti")Fail("TypeMismatch","text.count requires a string and integer result.");
                        break;
                    case TextAtOp a:
                        if(Use(a.Operand,i)!=TirType.String||Use(a.Index,i).Kind!="ti")Fail("TypeMismatch","text.at requires a string and integer index.");
                        break;
                    case TextCompareOp a:
                        var textType=Use(a.Left,i);
                        if(!textType.IsText||Use(a.Right,i)!=textType)Fail("TypeMismatch","text.cmp3 requires matching char or string operands.");
                        break;
                    case TextConstOp a:
                        if(!a.Value.Type.IsText||a.Value.Complex is not null||a.Value.Float is not null||!TextLiterals.IsValid(a.Value.Text,a.Value.Type==TirType.Char))Fail("InvalidTextConstant","Text constant must match its Unicode char/string type.");
                        break;
                    case PrintOp a:Use(a.Value,i);break;
                    case BufferCopyOp a:
                        if(a.ResultType.Kind!="buf"||Use(a.Buffer,i)!=a.ResultType)Fail("TypeMismatch","mem.copy requires a matching buffer type.");
                        break;
                    case BufferSnapshotOp a:
                        if(a.ResultType.Kind!="buf"||!SupportedArrayElement(a.ResultType.ElementType)||Use(a.Buffer,i)!=a.ResultType)
                            Fail("TypeMismatch","mem.snapshot requires a supported matching array operand and result.");
                        break;
                    case BufferDeepCopyOp a:
                        if(a.ResultType!=TirType.Buffer(TirType.String)||Use(a.Buffer,i)!=a.ResultType)
                            Fail("TypeMismatch","mem.deepcopy requires a buf<string> operand and result.");
                        break;
                    case BufferConcatOp a:
                        if(a.ResultType.Kind!="buf"||Use(a.Left,i)!=a.ResultType||Use(a.Right,i)!=a.ResultType)Fail("TypeMismatch","mem.concat requires two matching buffer types.");
                        break;
                    case BufferSliceOp a:
                        if(a.ResultType.Kind!="buf"||Use(a.Buffer,i)!=a.ResultType||Use(a.Start,i).Kind!="ti"||Use(a.Count,i).Kind!="ti")Fail("TypeMismatch","mem.slice requires a matching buffer and integer start/count.");
                        break;
                    case CapacityAllocOp a:
                        if ((a.FixedLength && !a.FixedCapacity) || Use(a.Length, i).Kind != "ti" || Use(a.Capacity, i).Kind != "ti" || a.ResultType.Kind != "buf")
                            Fail("TypeMismatch", "Explicit allocation requires integer length and capacity and a buffer result.");
                        break;
                    case CapacityOp a:
                        if (Use(a.Buffer, i).Kind != "buf" || a.ResultType.Kind != "ti")
                            Fail("TypeMismatch", "mem.capacity requires a buffer and a ti<N> result.");
                        break;
                    case AllocOp a:
                        if (Use(a.Count, i).Kind != "ti" || a.ResultType.Kind != "buf")
                            Fail("TypeMismatch", "mem.alloc requires a ti<N> count and a buffer result.");
                        break;
                    case LengthOp a:
                        if (Use(a.Buffer, i).Kind != "buf" || a.ResultType.Kind != "ti")
                            Fail("TypeMismatch", "mem.len requires a buffer and a ti<N> result.");
                        break;
                    case ReserveOp a:
                        var reserveType = Use(a.Buffer, i);
                        if (reserveType.Kind != "buf" || (reserveType.ElementType is not { IsScalar: true, Width: <= 27 } && !ProtectedFloatCharStringOrComplex(reserveType.ElementType)) || Use(a.Minimum, i).Kind != "ti")
                            Fail("TypeMismatch", "mem.reserve requires a supported array buffer and integer minimum.");
                        break;
                    case PushAdaptiveOp a:
                        var adaptiveTarget = Use(a.Buffer, i);
                        var adaptiveValue = Use(a.Value, i);
                        if (adaptiveTarget.Kind != "buf" || !SupportedArrayElement(adaptiveValue)
                            || adaptiveTarget.ElementType != adaptiveValue)
                            Fail("TypeMismatch", "mem.push.adaptive requires a matching supported array element.");
                        break;
                    case PushInPlaceOp a:
                        var target = Use(a.Buffer, i);
                        var valueType = Use(a.Value, i);
                        if (target.Kind != "buf" || (!valueType.IsScalar && !ProtectedFloatCharStringOrComplex(valueType)) || target.ElementType != valueType)
                            Fail("TypeMismatch", "mem.push.inplace requires a buffer and a matching supported array element.");
                        break;
                    case PushManyOp a:
                        var pushManyBuffer = Use(a.Buffer, i);
                        var pushManySource = Use(a.Source, i);
                        if (pushManyBuffer.Kind != "buf" || !SupportedArrayElement(pushManyBuffer.ElementType) ||
                            pushManySource != pushManyBuffer)
                            Fail("TypeMismatch", "mem.push.many requires matching supported array buffers.");
                        if (a.Policy is < -1 or > 3)
                            Fail("InvalidPolicy", "mem.push.many policy must be -1, 0, 1, 2 or 3.");
                        break;
                    case PopManyOp a:
                        if (a.ResultType.Kind != "buf" || !SupportedArrayElement(a.ResultType.ElementType) ||
                            Use(a.Buffer, i) != a.ResultType || Use(a.Count, i).Kind != "ti")
                            Fail("TypeMismatch", "mem.pop.many requires a supported array, integer count and matching result.");
                        break;
                    case PopOp a:
                        var source = Use(a.Buffer, i);
                        if (source.Kind != "buf" || (!a.ResultType.IsScalar && !ProtectedFloatCharStringOrComplex(a.ResultType)) || source.ElementType != a.ResultType)
                            Fail("TypeMismatch", "mem.pop requires a buffer and a matching supported array element result.");
                        break;
                    case LoadOp a:
                        var loadBuffer = Use(a.Buffer, i);
                        var loadIndex = Use(a.Index, i);
                        if (loadBuffer.Kind != "buf" || loadBuffer.ElementType != a.ResultType || loadIndex.Kind != "ti")
                            Fail("TypeMismatch", "mem.load requires a buffer, ti<N> index, and matching element result.");
                        break;
                    case StoreOp a:
                        var storeBuffer = Use(a.Buffer, i);
                        var storeIndex = Use(a.Index, i);
                        var storedValue = Use(a.Value, i);
                        if (storeBuffer.Kind != "buf" || storeBuffer.ElementType != storedValue || storeIndex.Kind != "ti")
                            Fail("TypeMismatch", "mem.store requires a buffer, ti<N> index, and matching element value.");
                        break;
                    case AddOp a:
                        Binary(a.ResultType, a.Left, a.Right, "tadd.checked", a.Dest, i);
                        break;
                    case SubOp a:
                        Binary(a.ResultType, a.Left, a.Right, "tsub.checked", a.Dest, i);
                        break;
                    case MulOp a:
                        Binary(a.ResultType, a.Left, a.Right, "tmul.checked", a.Dest, i);
                        break;
                    case DivOp a:
                        Binary(a.ResultType, a.Left, a.Right, "tdiv.checked", a.Dest, i);
                        break;
                    case RemOp a:
                        Binary(a.ResultType, a.Left, a.Right, "trem", a.Dest, i);
                        break;
                    case NegOp a:
                        if (Use(a.Operand, i) != a.ResultType || a.ResultType.Kind != "ti")
                            Fail("TypeMismatch", $"tneg.checked '{a.Dest}' requires its exact ti<N> result type.");
                        break;
                    case EnumCheckOp a:
                        if (a.ResultType.Kind != "ti" || Use(a.Operand, i) != a.ResultType)
                            Fail("TypeMismatch", "enum.checked must preserve its exact ti<N> type.");
                        if (a.AllowedValues is null || a.AllowedValues.Count is < 1 or > 256 ||
                            a.AllowedValues.Distinct().Count() != a.AllowedValues.Count ||
                            a.AllowedValues.Any(n => n < a.ResultType.MinValue || n > a.ResultType.MaxValue))
                            Fail("InvalidEnumMembers", "enum.checked requires 1..256 unique members within its underlying ti<N> range.");
                        break;
                    case ConvertOp a:
                        // Explicit representation conversion only; bool is constrained to 0/1 at runtime.
                        if (!Use(a.Operand, i).IsScalar || !a.ResultType.IsScalar)
                            Fail("TypeMismatch", "tconvert.checked only converts scalar values.");
                        break;
                    case Select3Op s:
                        var condition = Use(s.Condition, i);
                        var negative = Use(s.Negative, i);
                        var zero = Use(s.Zero, i);
                        var positive = Use(s.Positive, i);
                        if (condition != TirType.Trit || negative != s.ResultType ||
                            zero != s.ResultType || positive != s.ResultType)
                            Fail("TypeMismatch", $"tselect3 '{s.Dest}' requires a trit condition and three values of its exact result type.");
                        break;
                    case CmpBandOp c:
                        var bandLeft = Use(c.Left, i);
                        var bandRight = Use(c.Right, i);
                        var tolerance = Use(c.Tolerance, i);
                        if (bandLeft.Kind != "ti" || bandLeft != bandRight || bandLeft != tolerance)
                            Fail("TypeMismatch", $"tcmp.band '{c.Dest}' requires three matching ti<N> operands.");
                        break;
                    case TritShiftOp a:
                        var shiftedType = Use(a.Value, i);
                        var countType = Use(a.Count, i);
                        if (!Enum.IsDefined(a.Operation)) Fail("UnknownOperation", "Unknown trit shift operation.");
                        if (!a.ResultType.IsNumeric || shiftedType != a.ResultType || countType.Kind != "ti")
                            Fail("TypeMismatch", "Trit shifts/rotations require a matching scalar result and a ti<N> count.");
                        break;
                    case TritExtractOp a:
                        var extractedType = Use(a.Value, i);
                        var extractedIndexType = Use(a.Index, i);
                        if (!extractedType.IsNumeric || extractedIndexType.Kind != "ti")
                            Fail("TypeMismatch", "trit.extract requires a scalar value and a ti<N> index.");
                        break;
                    case TritInsertOp a:
                        var insertedType = Use(a.Value, i);
                        var insertedIndexType = Use(a.Index, i);
                        var insertedDigitType = Use(a.Digit, i);
                        if (!a.ResultType.IsNumeric || insertedType != a.ResultType || insertedIndexType.Kind != "ti" || insertedDigitType != TirType.Trit)
                            Fail("TypeMismatch", "trit.insert requires a matching scalar result, ti<N> index, and trit replacement.");
                        break;
                    case TritwiseOp a:
                        var digitLeft = Use(a.Left, i);
                        var digitRight = Use(a.Right, i);
                        if (!Enum.IsDefined(a.Operation)) Fail("UnknownOperation", "Unknown tritwise operation.");
                        if (!a.ResultType.IsNumeric || digitLeft != a.ResultType || digitRight != a.ResultType)
                            Fail("TypeMismatch", "Tritwise operands must exactly match the scalar result type.");
                        break;
                    case TritwiseNegOp a:
                        if (!a.ResultType.IsNumeric || Use(a.Operand, i) != a.ResultType)
                            Fail("TypeMismatch", "trit.neg requires its exact scalar result type.");
                        break;
                    case AbsOp a:
                        if (Use(a.Operand, i) != a.ResultType || a.ResultType.Kind != "ti")
                            Fail("TypeMismatch", "tabs requires its exact ti<N> result type.");
                        break;
                    case MinOp a:
                        Binary(a.ResultType, a.Left, a.Right, "tmin", a.Dest, i);
                        break;
                    case MaxOp a:
                        Binary(a.ResultType, a.Left, a.Right, "tmax", a.Dest, i);
                        break;
                    case RangeOp a:
                        var rangeValue = Use(a.Value, i);
                        var minimum = Use(a.Minimum, i);
                        var maximum = Use(a.Maximum, i);
                        if (rangeValue.Kind != "ti" || rangeValue != minimum || rangeValue != maximum)
                            Fail("TypeMismatch", "tcmp.range requires three matching ti<N> operands.");
                        break;
                    case Cmp3Op c:
                        var l = Use(c.Left, i);
                        var r = Use(c.Right, i);
                        if (l.Kind != "ti" || l != r)
                            Fail("TypeMismatch", $"tcmp3 '{c.Dest}' requires matching ti<N> operands.");
                        break;
                }
            }
            int end = block.Instructions.Count;
            if (block.Terminator is Return ret && Use(ret.Value, end) != p.ReturnType)
                Fail("ReturnTypeMismatch", $"Return in '{label}' must have type {p.ReturnType}.");
            if (block.Terminator is ReturnVoid && p.ReturnType!=TirType.Void)
                Fail("ReturnTypeMismatch", $"Bare return in '{label}' requires void return type.");
            if (block.Terminator is Switch3 sw && Use(sw.Condition, end) != TirType.Trit)
                Fail("TypeMismatch", $"switch3 in '{label}' requires numerical trit, not ti<1>.");
            foreach (var edge in Edges(block.Terminator))
            {
                var parameters = p.Blocks[edge.Block].Parameters;
                if (edge.Arguments.Count != parameters.Count)
                    Fail("BranchArgumentCount", $"Edge '{label}' -> '{edge.Block}' expects {parameters.Count} arguments, got {edge.Arguments.Count}.");
                for (int i = 0; i < parameters.Count; i++)
                    if (Use(edge.Arguments[i], end) != parameters[i].Type)
                        Fail("BranchArgumentType", $"Argument {i} on edge '{label}' -> '{edge.Block}' must be {parameters[i].Type}.");
            }
        }
        return new ValidatedProgram(p);
    }

    /// <summary>
    /// Enumerate the successors of a terminator for CFG construction and analysis.
    /// </summary>
    /// <param name="terminator">Explicit block terminator.</param>
    /// <returns>Successor targets in unconditional or negative/zero/positive order, empty for return.</returns>
    /// <exception cref="TirValidationException">The terminator is absent or unrecognized.</exception>
    internal static IEnumerable<BranchTarget> Edges(TirTerminator terminator) => terminator switch
    {
        Branch b => [b.Target],
        Switch3 s => [s.Less, s.Equal, s.Greater],
        Return or ReturnVoid => [],
        _ => throw new TirValidationException("InvalidTerminator", "Missing or unknown terminator.")
    };

    /// <summary>
    /// Defensively copy the raw program's collections, instruction member lists and
    /// terminator arguments to prevent post-validation mutation of caller-owned storage.
    /// </summary>
    /// <param name="program">Caller-owned raw program graph.</param>
    /// <returns>Detached program with copied block collections, enum member sets and edge arguments.</returns>
    private static TirProgram Snapshot(TirProgram program)
    {
        if (program is null) throw new TirValidationException("MalformedProgram", "Program is null.");
        Name(program.Entry, "entry");
        if(program.ReturnType!=TirType.Void)Type(program.ReturnType, "return signature");
        if (program.ReturnType!=TirType.Void && !program.ReturnType.IsValue) Fail("TypeMismatch", "Program return type must be scalar.");
        if (program.Blocks is null || program.Blocks.Count == 0)
            throw new TirValidationException("InvalidEntry", "Program must contain its entry block.");
        var blocks = new Dictionary<string, TirBlock>(StringComparer.Ordinal);
        // Copy the ordered argument list of a successor edge rather than retaining the raw
        // caller's mutable collection.
        BranchTarget CopyEdge(BranchTarget edge)
        {
            if (edge is null || edge.Arguments is null)
                throw new TirValidationException("MalformedProgram", "Null branch target or argument list.");
            Name(edge.Block, "branch target");
            var args = edge.Arguments.ToArray();
            foreach (var arg in args) Name(arg, "branch argument");
            return new(edge.Block, args);
        }
        foreach (var (label, block) in program.Blocks)
        {
            Name(label, "block label");
            if (block is null || block.Parameters is null || block.Instructions is null)
                throw new TirValidationException("MalformedProgram", $"Null block or list in '{label}'.");
            var parameters = block.Parameters.ToArray();
            var instructions = block.Instructions.Select(op => op is EnumCheckOp check
                ? check with { AllowedValues = check.AllowedValues?.ToArray()! } : op).ToArray();
            if (parameters.Any(x => x is null) || instructions.Any(x => x is null))
                Fail("MalformedProgram", $"Null parameter or instruction in '{label}'.");
            TirTerminator terminator = block.Terminator switch
            {
                Return r => new Return(r.Value),
                ReturnVoid => new ReturnVoid(),
                Branch b => new Branch(CopyEdge(b.Target)),
                Switch3 s => new Switch3(s.Condition, CopyEdge(s.Less), CopyEdge(s.Equal), CopyEdge(s.Greater)),
                _ => throw new TirValidationException("InvalidTerminator", $"Missing or unknown terminator in '{label}'.")
            };
            if (!blocks.TryAdd(label, new(parameters, instructions, terminator)))
                Fail("DuplicateBlock", $"Duplicate block '{label}'.");
        }
        if (!blocks.TryGetValue(program.Entry, out var entry))
            throw new TirValidationException("InvalidEntry", $"Missing entry block '{program.Entry}'.");
        // The existing TIR type predicate permits values and one-dimensional
        // buffers of values only. Entry parameters now support both.
        foreach (var parameter in entry.Parameters)
            Type(parameter.Type, "entry signature");
        return new(program.Entry, program.ReturnType, blocks);
    }
}
