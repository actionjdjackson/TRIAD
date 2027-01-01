using System.Globalization;
using System.Text;
using System.Numerics;
using Triad.Architecture;
using Triad.Float;
using Triad.Tir;
using Triad.Text;

namespace Triad.TernaryVm;

/// <summary>
/// Collects the emitted VM assembly, encoded versioned image and allocated stack size in
/// words.
/// </summary>
/// <param name="Assembly">Emitted VM assembly source.</param>
/// <param name="Image">Corresponding assembled versioned VM image.</param>
/// <param name="StackWords">Reserved stack area measured in VM words.</param>
public sealed record TernaryVmArtifact(string Assembly, TernaryVmImage Image, int StackWords);

/// <summary>Scalar TIR emission only: never executes the reference program.</summary>
public static class TernaryVmBackend
{
    // The original scalar-only route has since acquired explicitly gated buffer,
    // ownership, expanded-image and local M1 lowering. Compile still emits code
    // rather than executing the reference TIR or guest program.
    public const long MaximumTirBudget = 3_812_798_742_493;
    /// <summary>
    /// Recognize the two registered one-word Float27 VM formats.
    /// </summary>
    /// <param name="f">Candidate ternary floating-point format.</param>
    /// <returns>True only for the VM's tf&lt;21,6&gt; and tf&lt;18,9&gt; formats.</returns>
    private static bool SupportedFloat(FloatFormat f) => f == new FloatFormat(21, 6) || f == new FloatFormat(18, 9);
    /// <summary>
    /// Identify the range-oriented Float27 type whose assembly uses the range-mode suffix.
    /// </summary>
    /// <param name="type">Candidate TIR type.</param>
    /// <returns>True for tf&lt;18,9&gt; scalar float.</returns>
    private static bool RangeFloat(TirType type) => type.IsFloat && type.FloatFormat == new FloatFormat(18, 9);
    /// <summary>
    /// Select the native assembly suffix for the operand's Float27 format.
    /// </summary>
    /// <param name="type">TIR operand type.</param>
    /// <returns>Range-format assembly suffix .R for tf&lt;18,9&gt;, otherwise an empty string.</returns>
    private static string FloatSuffix(TirType type) => RangeFloat(type) ? ".R" : "";

    // Deliberately not a general interval analysis or a general wide arithmetic
    // feature. Only an admitted managed array length minus a provably
    // word-safe count is admitted (string in v5, also complex in v6). Work from the complete validated SSA definition map, not block
    // enumeration order, and never infer a range from a mutable buffer's length
    // at some earlier program point.
    /// <summary>
    /// Verify that admitted wide managed-array length subtraction can be lowered without
    /// overflowing a signed VM word, using complete validated SSA definitions and conservative
    /// operand range inference.
    /// </summary>
    /// <param name="program">Validated TIR program whose ti&lt;40&gt; subtraction operations are checked.</param>
    /// <param name="types">Map of every SSA value to its validated type.</param>
    /// <param name="complexIdentities">True when complex identity arrays are permitted in addition to managed string arrays.</param>
    /// <exception cref="NotSupportedException">A wide subtraction is outside the admitted length pattern or cannot be proven word-sized.</exception>
    private static void ValidateManagedLengthSubtractions(TirProgram program,
        IReadOnlyDictionary<string, TirType> types, bool complexIdentities)
    {
        var instructions = program.Blocks.Values.SelectMany(block => block.Instructions).ToArray();
        var subtractions = instructions.OfType<SubOp>().Where(op => op.ResultType == TirType.Ti(40)).ToArray();
        if (subtractions.Length == 0) return;
        var definitions = instructions.Where(op => op.Dest is not null)
            .ToDictionary(op => op.Dest!, StringComparer.Ordinal);

        // Infer a value's conservative bounds from its type and supported checked conversion
        // history for wide index/count validation.
        (BigInteger Minimum, BigInteger Maximum) CountRange(string name)
        {
            var type = types[name];
            BigInteger minimum = type.MinValue, maximum = type.MaxValue;
            // Successful checked conversions preserve the mathematical value.
            // Intersect each representation's range; the iterative walk also
            // handles long widening/narrowing chains without recursion.
            while (definitions.TryGetValue(name, out var definition))
            {
                switch (definition)
                {
                    case ConstOp constant:
                        return (BigInteger.Max(minimum, constant.Value.Number),
                            BigInteger.Min(maximum, constant.Value.Number));
                    case LengthOp or CapacityOp:
                        return (BigInteger.Max(minimum, BigInteger.Zero),
                            BigInteger.Min(maximum, ExpandedVmMemoryProfile.LogicalWords));
                    case TextCountOp:
                        // UTF-9T packs at most three code units per word; every
                        // scalar occupies at least one code unit.
                        return (BigInteger.Max(minimum, BigInteger.Zero),
                            BigInteger.Min(maximum, 3L * ExpandedVmMemoryProfile.LogicalWords));
                    case ConvertOp conversion:
                        name = conversion.Operand;
                        type = types[name];
                        minimum = BigInteger.Max(minimum, type.MinValue);
                        maximum = BigInteger.Min(maximum, type.MaxValue);
                        continue;
                    default:
                        return (minimum, maximum);
                }
            }
            // Scalar block parameters and other typed definitions use their
            // declared ranges; no flow-sensitive or value-dependent assumptions.
            return (minimum, maximum);
        }

        BigInteger wordMaximum = TirType.Ti(27).MaxValue;
        foreach (var subtraction in subtractions)
        {
            if (!definitions.TryGetValue(subtraction.Left, out var definition) ||
                definition is not LengthOp length ||
                (types[length.Buffer].ElementType != TirType.String &&
                    !(complexIdentities && types[length.Buffer].ElementType!.IsComplex)))
                throw new NotSupportedException(complexIdentities
                    ? "Expanded v6 wide subtraction requires a managed string- or complex-array length."
                    : "Expanded v5 wide subtraction requires a managed string-array length.");
            var (minimum, maximum) = CountRange(subtraction.Right);
            // For every length in [0, LogicalWords] and every possible
            // successful count, their difference must fit the signed word.
            // In particular a negative count may increase the result.
            if (minimum > maximum || maximum > wordMaximum ||
                ExpandedVmMemoryProfile.LogicalWords - minimum > wordMaximum)
                throw new NotSupportedException("Expanded v5 managed length subtraction is not provably word-sized.");
        }
    }

    /// <summary>
    /// Validate a TIR program and compile it into a VM artifact under the selected memory and
    /// optimization capabilities.
    /// </summary>
    /// <param name="program">Raw input TIR program, validated before lowering.</param>
    /// <param name="maxInstructions">Maximum positive TIR instruction/terminator budget encoded in the emitted program, distinct from VM instruction steps.</param>
    /// <param name="managedMemory">Use the legacy managed allocator for supported buffer payloads.</param>
    /// <param name="ownershipSlots">Track legacy reference ownership in protected spill homes.</param>
    /// <param name="lastUseReclamation">Enable legacy last-use reclamation for owned references.</param>
    /// <param name="optimizeOwnership">Enable the legacy ownership optimization profile and its last-use cleanup.</param>
    /// <param name="moveOwnership">Enable ownership movement where the lowering proves a consuming move is safe.</param>
    /// <param name="optimizeEdges">Enable optimized owner transfers and permutations on parallel control-flow edges.</param>
    /// <param name="reuseScalarSlots">Use interference coloring to reuse scalar stack words.</param>
    /// <param name="reuseReferenceSlots">Reuse proven closed block-local owned reference homes.</param>
    /// <param name="compactReferences">Use compact one-word legacy reference handles instead of paired words.</param>
    /// <param name="compactStaging">Enable compact edge staging of one-word handles and scalars.</param>
    /// <param name="compactText">Enable native compact text operations in the owned legacy profile.</param>
    /// <param name="compactBuffer">Enable native compact buffer operations, also enabling compact text and dependent options.</param>
    /// <param name="monitorEntry">Accept the supported register monitor entry ABI rather than requiring a parameterless entry.</param>
    /// <param name="typedEntry">Accept typed entry arguments through the supported typed-entry route; mutually exclusive with monitor entry.</param>
    /// <param name="expandedV5">Select expanded v5 image and associated protected memory lowering.</param>
    /// <param name="expandedStaticReclamation">Use the expanded raw-buffer static last-use release pass; not admitted for v6.</param>
    /// <param name="enableAdaptivePush">Admit the expanded adaptive push operations and lower through the supported services.</param>
    /// <param name="enableStringServices">Enable expanded string operations through managed string services.</param>
    /// <param name="enableStringOwnership">Track ownership of expanded managed string roots; requires string services.</param>
    /// <param name="expandedStringLastUse">Enable last-use analysis of expanded managed reference roots.</param>
    /// <param name="enableStringArrays">Enable expanded managed string-array operations; requires string ownership.</param>
    /// <param name="enableStringArrayBulkMutation">Admit expanded array bulk mutation operations under the selected supported memory profile.</param>
    /// <param name="enableStringArrayIdentities">Select protected array identities for buffers in the expanded identity profile.</param>
    /// <param name="expandedV6">Select expanded v6 rather than v5, with paired complex values and identity-profile restrictions.</param>
    /// <returns>VM assembly, corresponding encoded image and reserved stack words.</returns>
    public static TernaryVmArtifact Compile(TirProgram program, long maxInstructions = 100_000, bool managedMemory = false, bool ownershipSlots = false, bool lastUseReclamation = false, bool optimizeOwnership = false, bool moveOwnership = false, bool optimizeEdges = false, bool reuseScalarSlots = false, bool reuseReferenceSlots = false, bool compactReferences = false, bool compactStaging = false, bool compactText = false, bool compactBuffer = false, bool monitorEntry = false, bool typedEntry = false, bool expandedV5 = false, bool expandedStaticReclamation = false, bool enableAdaptivePush = false, bool enableStringServices = false, bool enableStringOwnership = false, bool expandedStringLastUse = false, bool enableStringArrays = false, bool enableStringArrayBulkMutation = false, bool enableStringArrayIdentities = false, bool expandedV6 = false) =>
        Compile(TirValidator.Validate(program), maxInstructions, managedMemory, ownershipSlots, lastUseReclamation, optimizeOwnership, moveOwnership, optimizeEdges, reuseScalarSlots, reuseReferenceSlots, compactReferences, compactStaging, compactText, compactBuffer, monitorEntry, typedEntry, expandedV5, expandedStaticReclamation, enableAdaptivePush, enableStringServices, enableStringOwnership, expandedStringLastUse, enableStringArrays, enableStringArrayBulkMutation, enableStringArrayIdentities, expandedV6);

    /// <summary>
    /// Compile validated TIR using the explicitly selected VM runtime and ownership options.
    /// </summary>
    /// <param name="validated">Validated input TIR snapshot.</param>
    /// <param name="maxInstructions">Maximum positive TIR instruction/terminator budget encoded in the emitted program, distinct from VM instruction steps.</param>
    /// <param name="managedMemory">Use the legacy managed allocator for supported buffer payloads.</param>
    /// <param name="ownershipSlots">Track legacy reference ownership in protected spill homes.</param>
    /// <param name="lastUseReclamation">Enable legacy last-use reclamation for owned references.</param>
    /// <param name="optimizeOwnership">Enable the legacy ownership optimization profile and its last-use cleanup.</param>
    /// <param name="moveOwnership">Enable ownership movement where the lowering proves a consuming move is safe.</param>
    /// <param name="optimizeEdges">Enable optimized owner transfers and permutations on parallel control-flow edges.</param>
    /// <param name="reuseScalarSlots">Use interference coloring to reuse scalar stack words.</param>
    /// <param name="reuseReferenceSlots">Reuse proven closed block-local owned reference homes.</param>
    /// <param name="compactReferences">Use compact one-word legacy reference handles instead of paired words.</param>
    /// <param name="compactStaging">Enable compact edge staging of one-word handles and scalars.</param>
    /// <param name="compactText">Enable native compact text operations in the owned legacy profile.</param>
    /// <param name="compactBuffer">Enable native compact buffer operations, also enabling compact text and dependent options.</param>
    /// <param name="monitorEntry">Accept the supported register monitor entry ABI rather than requiring a parameterless entry.</param>
    /// <param name="typedEntry">Accept typed entry arguments through the supported typed-entry route; mutually exclusive with monitor entry.</param>
    /// <param name="expandedV5">Select expanded v5 image and associated protected memory lowering.</param>
    /// <param name="expandedStaticReclamation">Use the expanded raw-buffer static last-use release pass; not admitted for v6.</param>
    /// <param name="enableAdaptivePush">Admit the expanded adaptive push operations and lower through the supported services.</param>
    /// <param name="enableStringServices">Enable expanded string operations through managed string services.</param>
    /// <param name="enableStringOwnership">Track ownership of expanded managed string roots; requires string services.</param>
    /// <param name="expandedStringLastUse">Enable last-use analysis of expanded managed reference roots.</param>
    /// <param name="enableStringArrays">Enable expanded managed string-array operations; requires string ownership.</param>
    /// <param name="enableStringArrayBulkMutation">Admit expanded array bulk mutation operations under the selected supported memory profile.</param>
    /// <param name="enableStringArrayIdentities">Select protected array identities for buffers in the expanded identity profile.</param>
    /// <param name="expandedV6">Select expanded v6 rather than v5, with paired complex values and identity-profile restrictions.</param>
    /// <returns>VM assembly, corresponding encoded image and reserved stack words.</returns>
    public static TernaryVmArtifact Compile(ValidatedProgram validated, long maxInstructions = 100_000, bool managedMemory = false, bool ownershipSlots = false, bool lastUseReclamation = false, bool optimizeOwnership = false, bool moveOwnership = false, bool optimizeEdges = false, bool reuseScalarSlots = false, bool reuseReferenceSlots = false, bool compactReferences = false, bool compactStaging = false, bool compactText = false, bool compactBuffer = false, bool monitorEntry = false, bool typedEntry = false, bool expandedV5 = false, bool expandedStaticReclamation = false, bool enableAdaptivePush = false, bool enableStringServices = false, bool enableStringOwnership = false, bool expandedStringLastUse = false, bool enableStringArrays = false, bool enableStringArrayBulkMutation = false, bool enableStringArrayIdentities = false, bool expandedV6 = false) =>
        CompileCore(validated, maxInstructions, managedMemory, ownershipSlots, lastUseReclamation, optimizeOwnership, moveOwnership, optimizeEdges, reuseScalarSlots, reuseReferenceSlots, compactReferences, compactStaging, compactText, compactBuffer, monitorEntry, typedEntry, expandedV5, expandedStaticReclamation, enableAdaptivePush, enableStringServices, enableStringOwnership, expandedStringLastUse, enableStringArrays, enableStringArrayBulkMutation, enableStringArrayIdentities, expandedV6);

    /// <summary>
    /// Enter the shared lowering path for M1 local numeric buffers, optionally enabling
    /// block-local lifetime reclamation.
    /// </summary>
    /// <param name="program">Validated TIR in the restricted M1 buffer subset.</param>
    /// <param name="budget">Maximum TIR instructions or terminators to charge before trapping.</param>
    /// <param name="lastUse">Enable block-local buffer lifetime planning and reusable owner homes.</param>
    /// <returns>Shared lowering artifact, whose image is repackaged by the isolated M1 backend.</returns>
    internal static TernaryVmArtifact CompileM1Buffer(ValidatedProgram program, long budget, bool lastUse) =>
        CompileCore(program, budget, m1Buffer: true, localM1: lastUse);

    /// <summary>
    /// Validate capability combinations and TIR operations, assign stack and ownership homes,
    /// and generate versioned VM instructions with checked semantics.
    /// </summary>
    /// <param name="validated">Validated TIR snapshot used for shared lowering.</param>
    /// <param name="maxInstructions">Maximum positive TIR instruction/terminator budget encoded in the emitted program, distinct from VM instruction steps.</param>
    /// <param name="managedMemory">Use the legacy managed allocator for supported buffer payloads.</param>
    /// <param name="ownershipSlots">Track legacy reference ownership in protected spill homes.</param>
    /// <param name="lastUseReclamation">Enable legacy last-use reclamation for owned references.</param>
    /// <param name="optimizeOwnership">Enable the legacy ownership optimization profile and its last-use cleanup.</param>
    /// <param name="moveOwnership">Enable ownership movement where the lowering proves a consuming move is safe.</param>
    /// <param name="optimizeEdges">Enable optimized owner transfers and permutations on parallel control-flow edges.</param>
    /// <param name="reuseScalarSlots">Use interference coloring to reuse scalar stack words.</param>
    /// <param name="reuseReferenceSlots">Reuse proven closed block-local owned reference homes.</param>
    /// <param name="compactReferences">Use compact one-word legacy reference handles instead of paired words.</param>
    /// <param name="compactStaging">Enable compact edge staging of one-word handles and scalars.</param>
    /// <param name="compactText">Enable native compact text operations in the owned legacy profile.</param>
    /// <param name="compactBuffer">Enable native compact buffer operations, also enabling compact text and dependent options.</param>
    /// <param name="monitorEntry">Accept the supported register monitor entry ABI rather than requiring a parameterless entry.</param>
    /// <param name="typedEntry">Accept typed entry arguments through the supported typed-entry route; mutually exclusive with monitor entry.</param>
    /// <param name="expandedV5">Select expanded v5 image and associated protected memory lowering.</param>
    /// <param name="expandedStaticReclamation">Use the expanded raw-buffer static last-use release pass; not admitted for v6.</param>
    /// <param name="enableAdaptivePush">Admit the expanded adaptive push operations and lower through the supported services.</param>
    /// <param name="enableStringServices">Enable expanded string operations through managed string services.</param>
    /// <param name="enableStringOwnership">Track ownership of expanded managed string roots; requires string services.</param>
    /// <param name="expandedStringLastUse">Enable last-use analysis of expanded managed reference roots.</param>
    /// <param name="enableStringArrays">Enable expanded managed string-array operations; requires string ownership.</param>
    /// <param name="enableStringArrayBulkMutation">Admit expanded array bulk mutation operations under the selected supported memory profile.</param>
    /// <param name="enableStringArrayIdentities">Select protected array identities for buffers in the expanded identity profile.</param>
    /// <param name="expandedV6">Select expanded v6 rather than v5, with paired complex values and identity-profile restrictions.</param>
    /// <param name="m1Buffer">Enable the restricted M1 numeric-buffer lowering path.</param>
    /// <param name="localM1">Enable the block-local M1 lifetime plan and owner spills when lowering M1 buffers.</param>
    /// <returns>VM assembly, corresponding encoded image and reserved stack words.</returns>
    private static TernaryVmArtifact CompileCore(ValidatedProgram validated, long maxInstructions = 100_000, bool managedMemory = false, bool ownershipSlots = false, bool lastUseReclamation = false, bool optimizeOwnership = false, bool moveOwnership = false, bool optimizeEdges = false, bool reuseScalarSlots = false, bool reuseReferenceSlots = false, bool compactReferences = false, bool compactStaging = false, bool compactText = false, bool compactBuffer = false, bool monitorEntry = false, bool typedEntry = false, bool expandedV5 = false, bool expandedStaticReclamation = false, bool enableAdaptivePush = false, bool enableStringServices = false, bool enableStringOwnership = false, bool expandedStringLastUse = false, bool enableStringArrays = false, bool enableStringArrayBulkMutation = false, bool enableStringArrayIdentities = false, bool expandedV6 = false, bool m1Buffer = false, bool localM1 = false)
    {
        ArgumentNullException.ThrowIfNull(validated);
        bool fixedLengths = validated.Program.Blocks.Values.Any(b =>
            b.Instructions.Any(op => op is CapacityAllocOp { FixedLength: true }));
        if (fixedLengths && !expandedV5 && !expandedV6)
            throw new NotSupportedException("Fixed-length arrays require an expanded VM profile.");
        if (expandedV5 && expandedV6)
            throw new ArgumentException("Choose one expanded VM image profile.");
        // V6's heap compiler is intentionally limited to the established
        // identity profile. The separate raw-array static release pass must
        // not release identity handles through the raw heap ABI.
        if (expandedV6 && (expandedStaticReclamation || !enableStringArrayIdentities &&
            (enableAdaptivePush || enableStringServices || enableStringOwnership ||
             expandedStringLastUse || enableStringArrays || enableStringArrayBulkMutation)))
            throw new NotSupportedException("Expanded v6 heap compilation requires array identities; raw static reclamation is unsupported.");
        bool expanded = expandedV5 || expandedV6;
        string expandedProfile = expandedV6 ? "Expanded v6" : "Expanded v5";
        if (!expanded && validated.Program.Blocks.Values.SelectMany(b => b.Instructions).Any(op => op is BufferSnapshotOp))
            throw new NotSupportedException("mem.snapshot requires expanded v5.");
        if (enableStringArrayIdentities && !enableStringArrays)
            throw new ArgumentException("Array identities require expanded string arrays.");
        if (!expanded || !enableAdaptivePush) TirValidator.RejectAdaptivePush(validated);
        if (!expanded || !enableStringArrayBulkMutation) TirValidator.RejectBulkMutation(validated);
        if (enableStringArrayBulkMutation && !enableStringArrays)
            throw new ArgumentException("Expanded bulk mutation requires string arrays.");
        if (enableStringArrayBulkMutation && !enableAdaptivePush &&
            validated.Program.Blocks.Values.SelectMany(b => b.Instructions).OfType<PushManyOp>().Any(op => op.Policy == -1))
            throw new NotSupportedException("Adaptive mem.push.many requires expanded adaptive push.");
        if (enableAdaptivePush && !expanded)
            throw new ArgumentException("Adaptive push requires expanded v5.");
        if (enableStringServices && !expanded)
            throw new ArgumentException("Expanded string services require expanded v5.");
        if (enableStringOwnership && !enableStringServices)
            throw new ArgumentException("Expanded string ownership requires expanded string services.");
        if (enableStringArrays && !enableStringOwnership)
            throw new ArgumentException("Expanded string arrays require expanded string ownership.");
        if (expandedStringLastUse && !enableStringOwnership)
            throw new ArgumentException("Expanded string last-use reclamation requires string ownership.");
        if (expandedStaticReclamation && !expanded)
            throw new ArgumentException("Static protected reclamation requires expanded v5.");
        if (monitorEntry && typedEntry) throw new ArgumentException("Choose one VM entry profile.");
        if (typedEntry)
        {
            validated.RejectComplex("TernaryVM");
            // Recognize a numeric scalar that can occupy a single VM register word.
            static bool NumericWord(TirType type) => type.IsScalar && type.Width <= 27 ||
                type.IsFloat && SupportedFloat(type.FloatFormat);
            if (validated.EntryParameters.Any(p => !(NumericWord(p.Type) || p.Type.IsText ||
                p.Type.Kind == "buf" && (NumericWord(p.Type.ElementType!) || p.Type.ElementType == TirType.Char ||
                    compactBuffer && p.Type.ElementType == TirType.String))))
                throw new NotSupportedException("UnsupportedEntryTarget: typed entry supports numeric, Boolean, trit and char arrays; string arrays require --compact-buffer.");
        }
        else if (monitorEntry) RegisterEntryAbi.Validate(validated, "TernaryVM monitor");
        else validated.RequireParameterlessEntry("TernaryVM", allowComplex: expandedV6);
        if (maxInstructions < 1 || maxInstructions > MaximumTirBudget)
            throw new ArgumentOutOfRangeException(nameof(maxInstructions));
        var program = validated.Program;
        // Identify a buffer of managed string elements.
        static bool IsStringArray(TirType t) => t.Kind == "buf" && t.ElementType == TirType.String;
        // Recognize buffers lowered with the enabled protected array identity representation.
        bool IsIdentityArray(TirType t) => enableStringArrayIdentities && t.Kind == "buf";
        // Identify array operations routed to expanded managed-array services under the
        // selected capability flags.
        bool IsExpandedArrayOperation(TirType t) => enableStringArrays && (IsStringArray(t) || IsIdentityArray(t));
        if (expanded)
        {
            if (managedMemory || ownershipSlots || lastUseReclamation || optimizeOwnership || moveOwnership ||
                optimizeEdges || reuseScalarSlots || reuseReferenceSlots || compactReferences || compactStaging ||
                compactText || compactBuffer || monitorEntry || typedEntry)
                throw new NotSupportedException($"{expandedProfile} scalar target does not support legacy backend profiles.");
            // Recognize integer-like scalar types fitting a VM word.
            static bool IntegerScalar(TirType t) => t.IsScalar && t.Width is >= 1 and <= 27;
            // Recognize a supported one-word scalar, including character and registered float
            // values.
            static bool Scalar(TirType t) => IntegerScalar(t) || t.IsFloat && SupportedFloat(t.FloatFormat) || t == TirType.Char;
            // Validate buffer element representations against the selected image version and
            // enabled runtime capabilities.
            bool Buffer(TirType t) => (!expandedV6 || enableStringArrayIdentities) && t.Kind == "buf" &&
                (Scalar(t.ElementType!) || enableStringArrays && IsStringArray(t) ||
                    expandedV6 && enableStringArrayIdentities && t.ElementType!.IsComplex);
            // Recognize paired-register complex values in the expanded v6 image mode.
            bool Pair(TirType t) => expandedV6 && t.IsComplex;
            // Recognize a supported single-word, paired or enabled string value type.
            bool Value(TirType t) => Scalar(t) || Pair(t) || enableStringServices && t == TirType.String;
            if (program.ReturnType != TirType.Void && !Scalar(program.ReturnType) && !Pair(program.ReturnType))
                throw new NotSupportedException($"{expandedProfile} requires a scalar return type.");
            foreach (var block in program.Blocks.Values)
            {
                if (block.Parameters.Any(p => !Value(p.Type) && !Buffer(p.Type)))
                    throw new NotSupportedException($"{expandedProfile} requires scalar or supported buffer block parameters.");
                foreach (var op in block.Instructions)
                {
                    if (op is StoreOp or PushInPlaceOp or ReserveOp or PushAdaptiveOp or PushManyOp)
                    {
                        if (expandedV6 && !enableStringArrayIdentities)
                            throw new NotSupportedException("Expanded v6 buffer operations require array identities.");
                        continue;
                    } // validated buffer operands
                    TirType type = op switch
                    {
                        ConstOp a => a.Value.Type,
                        TextConstOp a when a.Value.Type == TirType.Char ||
                            enableStringServices && a.Value.Type == TirType.String => a.Value.Type,
                        TextCountOp a when enableStringServices => a.ResultType,
                        TextAtOp when enableStringServices => TirType.Char,
                        TextConcatOp or TextSliceOp when enableStringServices => TirType.String,
                        TextCopyOp when enableStringOwnership => TirType.String,
                        TextCompareOp => TirType.Trit,
                        FloatConstOp a => a.ResultType, FloatSpecialOp a => a.ResultType,
                        FloatBinaryOp a => a.ResultType, FloatConvertOp a => a.ResultType,
                        FloatCompareOp or FloatClassOp => TirType.Bool,
                        ComplexOp a when expandedV6 => a.ResultType,
                        AddOp a => a.ResultType, SubOp a => a.ResultType,
                        MulOp a => a.ResultType, DivOp a => a.ResultType, RemOp a => a.ResultType,
                        NegOp a => a.ResultType, ConvertOp a => a.ResultType,
                        Cmp3Op => TirType.Trit, Select3Op a => a.ResultType,
                        PopOp a => a.ResultType,
                        PopManyOp a when enableStringArrayBulkMutation &&
                            (IsStringArray(a.ResultType) || IsIdentityArray(a.ResultType)) => a.ResultType,
                        CapacityAllocOp a => a.ResultType, CapacityOp a => a.ResultType,
                        AllocOp a => a.ResultType, BufferSnapshotOp a => a.ResultType, BufferCopyOp a => a.ResultType, LengthOp a => a.ResultType, LoadOp a => a.ResultType,
                        BufferDeepCopyOp a when enableStringArrays && IsStringArray(a.ResultType) => a.ResultType,
                        BufferConcatOp a when IsExpandedArrayOperation(a.ResultType) => a.ResultType,
                        BufferSliceOp a when IsExpandedArrayOperation(a.ResultType) => a.ResultType,
                        _ => throw new NotSupportedException($"{expandedProfile} does not support {op.GetType().Name}.")
                    };
                    // A managed length subtraction is only provisionally admitted here.
                    // Its exact word range is checked after collecting all SSA types.
                    bool boundedWide = type == TirType.Ti(40) && (op is LengthOp or CapacityOp or ConvertOp or TextCountOp ||
                        enableStringArrays && op is SubOp ||
                        op is ConstOp c && BigInteger.Abs(c.Value.Number) <= MaximumTirBudget);
                    bool bufferResult = (op is AllocOp or CapacityAllocOp or BufferCopyOp or BufferSnapshotOp) && Buffer(type) ||
                        op is (Select3Op or PopManyOp) &&
                            (IsIdentityArray(type) || enableStringArrays && IsStringArray(type)) ||
                        op is (BufferDeepCopyOp or BufferConcatOp or BufferSliceOp) && IsExpandedArrayOperation(type);
                    if (!Value(type) && !boundedWide && !bufferResult)
                        throw new NotSupportedException($"{expandedProfile} does not support {type}.");
                }
            }
        }
        // Reject unsupported scalar types and widths before emission.
        static void CheckType(TirType type)
        {
            if (type.IsFloat && SupportedFloat(type.FloatFormat)) return;
            if (!type.IsScalar || type.Width > 27)
                throw new NotSupportedException($"Ternary VM requires bool, trit, ti<1..27> or tf<21,6>/tf<18,9>, not {type}.");
        }
        // Array.count uses ti<40>, but an M1 length is bounded by logical memory.
        bool m1LengthResult = m1Buffer && program.ReturnType == TirType.Ti(40) &&
            program.Blocks.Values.All(b => b.Terminator is not Return returned ||
                b.Instructions.OfType<LengthOp>().Any(op => op.Dest == returned.Value));
        if (!m1LengthResult && program.ReturnType != TirType.Void && !(expandedV6 && program.ReturnType.IsComplex) &&
            !((typedEntry || expanded) && program.ReturnType == TirType.Char)) CheckType(program.ReturnType);
        bool usesFloat = program.ReturnType.IsFloat;
        bool usesRangeFloat = RangeFloat(program.ReturnType);
        bool usesBuffers = false;
        bool usesStrings = false;
        var literals = new List<TextConstOp>();
        var types = new Dictionary<string, TirType>(StringComparer.Ordinal);
        var slots = new Dictionary<string, int>(StringComparer.Ordinal);
        int nextHome = 0;
        // Return the number of scalar value words required by the type, using a pair for
        // complex values.
        static int ValueWords(TirType type) => type.IsComplex ? 2 : 1;
        // Validate the SSA value type and assign its spill home and representation, including
        // supported bounded wide uses.
        void Define(string name, TirType type, bool boundedWide = false)
        {
            if (expandedV6 && !enableStringArrayIdentities && (type.Kind == "buf" || type == TirType.String))
                throw new NotSupportedException("Expanded v6 heap compilation requires array identities.");
            if (type.Kind == "buf")
            {
                if (!((typedEntry || expanded) && type.ElementType == TirType.Char ||
                    typedEntry && compactBuffer && type.ElementType == TirType.String ||
                    expanded && enableStringArrays && IsStringArray(type) ||
                    expandedV6 && enableStringArrayIdentities && type.ElementType!.IsComplex))
                    CheckType(type.ElementType!);
                usesBuffers = true;
            }
            else if (type.IsText) usesStrings = true;
            else if (!boundedWide && !(expandedV6 && type.IsComplex)) CheckType(type);
            usesFloat |= type.IsFloat || type.ElementType?.IsFloat == true;
            usesRangeFloat |= RangeFloat(type) || (type.ElementType is { } element && RangeFloat(element));
            types.Add(name, type);
            slots.Add(name, nextHome);
            nextHome = checked(nextHome + ValueWords(type));
        }
        foreach (var block in program.Blocks.Values)
        {
            foreach (var parameter in block.Parameters) Define(parameter.Name, parameter.Type);
            foreach (var instruction in block.Instructions)
            {
                if (instruction is PushInPlaceOp or ReserveOp or PushAdaptiveOp or PushManyOp)
                {
                    if (!expanded) throw new NotSupportedException("In-place push and reserve require expanded v5.");
                    continue;
                }
                if (instruction is StoreOp or PrintOp) continue;
                TirType type = instruction switch
                {
                    CapacityAllocOp a when expanded => a.ResultType,
                    PopOp a when expanded => a.ResultType,
                    PopManyOp a when expanded && enableStringArrayBulkMutation &&
                        (IsStringArray(a.ResultType) || IsIdentityArray(a.ResultType)) => a.ResultType,
                    CapacityOp a when expanded => a.ResultType,
                    BufferSnapshotOp a => a.ResultType, BufferCopyOp a => a.ResultType, AllocOp a => a.ResultType, LengthOp a => a.ResultType, LoadOp a => a.ResultType,
                    BufferDeepCopyOp a when expanded && enableStringArrays && IsStringArray(a.ResultType) => a.ResultType,
                    BufferConcatOp a when expanded && IsExpandedArrayOperation(a.ResultType) => a.ResultType,
                    BufferSliceOp a when expanded && IsExpandedArrayOperation(a.ResultType) => a.ResultType,
                    TextConstOp a => a.Value.Type,
                    TextCountOp a => a.ResultType,
                    TextAtOp => TirType.Char,
                    TextCompareOp => TirType.Trit,
                    TextConcatOp or TextSliceOp or TextFormatOp => TirType.String,
                    TextCopyOp when expanded && enableStringOwnership => TirType.String,
                    ConstOp a => a.Value.Type,
                    FloatConstOp a => a.ResultType, FloatSpecialOp a => a.ResultType,
                    FloatBinaryOp a => a.ResultType, FloatConvertOp a => a.ResultType,
                    FloatCompareOp or FloatClassOp => TirType.Bool,
                    ComplexOp a when expandedV6 => a.ResultType,
                    AddOp a => a.ResultType, SubOp a => a.ResultType,
                    MulOp a => a.ResultType, DivOp a => a.ResultType, RemOp a => a.ResultType,
                    NegOp a => a.ResultType, ConvertOp a => a.ResultType,
                    Cmp3Op => TirType.Trit, Select3Op a => a.ResultType,
                    _ => throw new NotSupportedException($"Ternary VM does not support {instruction.GetType().Name}.")
                };
                // Source arrays use ti<40> for index/length bookkeeping. Only accept
                // wide definitions whose value is provably representable in one VM word.
                // General wide arithmetic, storage, block parameters and returns remain rejected.
                bool boundedWide = type == TirType.Ti(40) && (instruction switch
                {
                    ConstOp c => BigInteger.Abs(c.Value.Number) <= MaximumTirBudget,
                    LengthOp or CapacityOp or TextCountOp => true, // bounded by target logical memory
                    ConvertOp when expanded || m1Buffer => true, // all admitted inputs fit one word
                    SubOp when expanded && enableStringArrays => true, // provisional, checked below
                    _ => false
                });
                Define(instruction.Dest!, type, boundedWide);
                if (instruction is TextConstOp literal && literal.Value.Type == TirType.String) literals.Add(literal);
            }
            if (block.Terminator is not (Branch or Switch3 or Return or ReturnVoid))
                throw new NotSupportedException("Unsupported Ternary VM terminator.");
        }

        if (expanded)
        {
            if (enableStringArrays)
                ValidateManagedLengthSubtractions(program, types, expandedV6 && enableStringArrayIdentities);

            foreach (var op in program.Blocks.Values.SelectMany(b => b.Instructions))
            {
                if (!enableStringServices && op is TextCompareOp textCompare && types[textCompare.Left] == TirType.String)
                    throw new NotSupportedException($"{expandedProfile} string comparison requires enabled string services.");
                // Wide values are admitted only as proven word-sized counts, or
                // checked narrowing conversions. No general wide arithmetic.
                if (op is ConvertOp conversion && conversion.ResultType == TirType.Bool && types[conversion.Operand].Width > 27)
                    throw new NotSupportedException($"{expandedProfile} does not support wide-to-bool conversion.");
                // In the identity-enabled v6 profile every admitted ti<40>
                // home is already proven word-sized by Define and the
                // subtraction audit above. CMP preserves its mathematical
                // order without a narrowing conversion or overflow.
                if (op is Cmp3Op cmp && (types[cmp.Left].Width > 27 || types[cmp.Right].Width > 27) &&
                    !(expandedV6 && enableStringArrayIdentities))
                    throw new NotSupportedException($"{expandedProfile} does not support wide comparisons.");
            }
        }

        bool usesExtendedMonitor = program.Blocks.Values.SelectMany(b => b.Instructions)
            .OfType<PrintOp>().Any(p => types[p.Value].Kind is "bool" or "buf");
        int imageVersion = expandedV6 ? 6 : expanded ? 5 : usesRangeFloat ? 4 : typedEntry || usesFloat || usesExtendedMonitor || usesStrings ? 2 : 1;

        usesBuffers |= usesStrings;
        compactText |= compactBuffer;
        compactStaging |= compactText;
        compactReferences |= compactStaging;
        reuseReferenceSlots |= compactReferences;
        reuseScalarSlots |= reuseReferenceSlots;
        optimizeEdges |= reuseScalarSlots;
        moveOwnership |= optimizeEdges;
        optimizeOwnership |= moveOwnership;
        bool managed = (managedMemory || ownershipSlots || lastUseReclamation || optimizeOwnership) && usesBuffers;
        bool owned = (ownershipSlots || lastUseReclamation || optimizeOwnership) && managed;
        bool compact = compactReferences && owned;
        bool nativeText = compact && compactText;
        bool nativeBuffer = compact && compactBuffer;
        bool early = (lastUseReclamation || optimizeOwnership) && owned;
        bool optimize = optimizeOwnership && owned;
        var ownership = owned || reuseScalarSlots ? OwnershipAnalysis.Analyze(validated) : null;
        // Determine whether ownership lowering tracks the specified SSA definition as a
        // reference.
        bool IsReference(string name) => owned && ownership?.Values[name].IsReference == true;
        // Expanded protected roots are independent of the legacy paired ABI.
        // Each string or managed parent home owns one obligation, except null.
        // Literal homes are permanent cache roots; parent aliases do not add
        // child edges. Raw scalar-array homes are never managed roots.
        bool ManagedRootType(TirType type) => enableStringOwnership &&
            (type == TirType.String || enableStringArrays && IsStringArray(type) || IsIdentityArray(type));
        // Identify a named value whose type uses a managed root in the selected runtime mode.
        bool OwnsManagedRoot(string name) => ManagedRootType(types[name]);
        bool hasManagedRoots = types.Values.Any(ManagedRootType);
        var managedLifetimes = expandedStringLastUse && hasManagedRoots
            ? OwnershipAnalysis.Analyze(validated) : null;
        int homeWords = nextHome;
        if (reuseScalarSlots)
            homeWords = ScalarSpillSlots.Assign(ownership!, program, slots, owned, reuseReferenceSlots && owned, compact ? 1 : 2);
        else if (owned)
        {
            homeWords = 0;
            foreach (string name in slots.Keys.ToArray())
            {
                slots[name] = homeWords;
                homeWords += IsReference(name) ? 2 : 1;
            }
        }
        if (managed || m1Buffer) imageVersion = Math.Max(imageVersion, 2);

        // Full fixed-capacity buffers already reject growth. Only programs
        // that can shorten an array need a companion word per buffer SSA
        // value. These are scalars, never roots or guest header fields.
        bool trackLength = fixedLengths && program.Blocks.Values.Any(b =>
            b.Instructions.Any(op => op is PopOp or PopManyOp));
        var lengthFlags = new Dictionary<string, int>(StringComparer.Ordinal);
        if (trackLength)
            foreach (var (name, type) in types)
                if (type.Kind == "buf") lengthFlags.Add(name, checked(homeWords++));
        int flagStage = homeWords;
        if (trackLength)
            homeWords = checked(homeWords + program.Blocks.Values.Max(b =>
                b.Parameters.Count(p => p.Type.Kind == "buf")));

        // Reference homes remain permanent; scalar homes may be colored.
        // Edge staging implements simultaneous copies even on cyclic backedges.
        int staging = program.Blocks.Values.Max(b => expandedV6
            ? b.Parameters.Sum(p => ValueWords(p.Type)) : b.Parameters.Count);
        // Compact handles and scalars each fit in one word. Paired mode
        // and the Phase 3E.3 comparison mode keep their original stride.
        int stagingStride = owned && !(compact && compactStaging) ? 2 : 1;
        const int page = ExpandedMemoryGeometry.PageWords;
        const int m1Base = ((TernaryVmMachine.RamWordCount + page - 1) / page) * page;
        const int m1Capacity = ExpandedMemoryGeometry.LogicalWords - m1Base - page;
        var plans = localM1 ? program.Blocks.ToDictionary(b => b.Key,
            b => new M1LocalPlan(b.Value, m1Base, m1Capacity), StringComparer.Ordinal) : null;
        int scratch = checked(homeWords + staging * stagingStride);
        int frame = checked(scratch + (owned || hasManagedRoots
            ? ValueWords(program.ReturnType) : 0));
        int spillBase = frame;
        if (plans is not null)
            frame = checked(frame + Math.Max(0, plans.Values.SelectMany(p => p.Homes.Values)
                .Select(h => h.Owner).DefaultIfEmpty().Max() - 2));
        // Expanded strings reuse their permanent, unique literal SSA homes
        // as caches. Temporary staging is separate and exists only at a miss.
        var expandedLiterals = expanded && enableStringServices
            ? literals.ToDictionary(l => l.Dest!, l => Utf9TEncoding.Instance.Encode(l.Value.Text!), StringComparer.Ordinal)
            : new Dictionary<string, PackedTernaryText>(StringComparer.Ordinal);
        int maxLiteralStage = expandedLiterals.Count == 0 ? 0 :
            expandedLiterals.Values.Max(p => p.Words.Length);
        long peakStack = (long)frame + maxLiteralStage;
        if (expanded ? peakStack > ExpandedVmMemoryProfile.InstalledWords : frame >= TernaryVmMachine.RamWordCount)
            throw new NotSupportedException(expanded ? $"{expandedProfile} spill frame exceeds default stack window." : "Ternary VM spill frame leaves no room for code.");
        var releases = expandedStaticReclamation
            ? ProtectedArrayLifetimeAnalysis.Analyze(validated).Values
                .Where(a => a.ReleaseAfterInstruction.HasValue)
                .ToLookup(a => (a.ReleaseBlock, a.ReleaseAfterInstruction.GetValueOrDefault()))
            : null;
        var labels = program.Blocks.Keys.Select((n, i) => (n, label: "block" + i))
            .ToDictionary(p => p.n, p => p.label, StringComparer.Ordinal);
        var text = new StringBuilder();
        // Append one VM assembly line.
        void Line(string line) => text.AppendLine(line);
        // Load an SSA home's raw word into the chosen guest register.
        void LoadRaw(string name, int register) => Line($"LDSP r{register}, {slots[name]}");
        // Emit a SYS 13 monitor call with its service selector in r5.
        void CompactCall(int selector) { Line($"LI r5, {selector}"); Line("SYS 13"); }
        // Keep owners out of numeric stack homes. Each home holds only its length.
        Dictionary<string, int>? m1Owners = m1Buffer ? new(StringComparer.Ordinal) : null;

        // Emit the M1 owner move service using the specified source and destination owner
        // registers.
        void MoveM1Owner(int from, int to)
        {
            Line($"LI r3, {from}"); Line($"LI r4, {to}"); CompactCall(4381);
        }
        M1LocalPlan? plan = null;
        // Move a planned M1 local owner from r0 into its assigned home on creation, or take
        // it back and release it on cleanup.
        void TransferLocal(M1LocalPlan.Home home, bool create)
        {
            if (home.Owner > 2)
            {
                Line($"LI r3, {spillBase + home.Owner - 3}");
                CompactCall(create ? 4394 : 4396);
                if (!create) CompactCall(4380);
                return;
            }
            int register = 8 - home.Owner;
            if (create) MoveM1Owner(0, register);
            else { MoveM1Owner(register, 0); CompactCall(4380); }
        }
        // Borrow an M1 buffer from its live register or protected spill home into the service
        // operand register.
        void BorrowLocal(string buffer)
        {
            if (plan is null) { Line($"MOV r0, r{m1Owners![buffer]}"); return; }
            int owner = plan.Homes[buffer].Owner;
            if (owner > 2)
            {
                // Preserve the word index across the stack-relative borrow.
                Line("MOV r1, r3"); Line($"LI r3, {spillBase + owner - 3}");
                CompactCall(4395); Line("MOV r3, r1");
            }
            else if (owner != 0) Line($"MOV r0, r{8 - owner}");
        }
        // Emit checked creation of a local M1 buffer at its planned extent, optionally
        // copying from a live source.
        void CreateLocal(string dest, string? source)
        {
            var home = plan!.Homes[dest];
            if (home.Length < 0) { Line("TRAP 10"); return; }
            if (home.Length > m1Capacity) { Line("TRAP 11"); return; }
            if (home.Length > 0)
            {
                Line("LI r0, 27"); Line($"LI r2, {home.Length}");
                Line($"LI r3, {home.Address}"); CompactCall(4378);
                TransferLocal(home, true);
                if (source is not null)
                {
                    string loop = Fresh();
                    Line($"LI r4, {home.Length}"); Line("LI r3, 0");
                    Line(loop + ":");
                    BorrowLocal(source); CompactCall(4382);
                    BorrowLocal(dest); CompactCall(4383);
                    Line("ADDI r3, r3, 1"); Line("CMP r1, r3, r4"); Line($"BRN r1, {loop}");
                }
            }
            Line($"LI r0, {home.Length}");
        }
        // Emit a checked M1 buffer access, borrowing its owner and calling the protected word
        // load or store service.
        void M1Access(string buffer, string index, string? value)
        {
            LoadRaw(index, 3);
            Line("BRN r3, buffer_index_error");
            LoadRaw(buffer, 1);
            Line("CMP r1, r3, r1");
            Line("BRZ r1, buffer_index_error"); Line("BRP r1, buffer_index_error");
            BorrowLocal(buffer);
            if (value is null) { CompactCall(4382); Line("MOV r0, r2"); }
            else { LoadRaw(value, 2); CompactCall(4383); }
        }
        // Load an SSA operand, decoding compact references for services that require raw
        // address operands.
        void Load(string name, int register)
        {
            if (!compact || !IsReference(name)) { LoadRaw(name, register); return; }
            // Legacy text services expect two raw addresses in r0/r2.
            // Decode clobbers r0/r1/r2/r5; r6 is free at these load sites.
            if (register == 2) Line("MOV r6, r0");
            else if (register != 0) throw new NotSupportedException("Unexpected compact reference operand register.");
            LoadRaw(name, 0); CompactCall(2201);
            if (register == 2) { Line("MOV r2, r0"); Line("MOV r0, r6"); }
        }
        // Store the current r0 result to the SSA value's stack home.
        void Store(string name) => Line($"STSP r0, {slots[name]}");
        // Load the two consecutive words of a complex value into the chosen register pair.
        void LoadPair(string name, int pairBase)
        {
            LoadRaw(name, pairBase);
            Line($"LDSP r{pairBase + 1}, {slots[name] + 1}");
        }
        // Store the current complex result pair into consecutive words of its stack home.
        void StorePair(string name)
        {
            Store(name);
            Line($"STSP r1, {slots[name] + 1}");
        }
        // HREF preserves r0 and r6; r6 is free in the expanded profile
        // (the legacy heap uses it, but that profile cannot reach these paths).
        void ManagedRef(int operation)
        {
            Line($"LI r2, {operation}"); CompactCall(3663);
        }
        // Install a managed root, retaining a borrowed incoming reference before releasing
        // any previous occupant of the home.
        void InstallManagedRoot(string name, bool borrowed)
        {
            // Retain before releasing the previous occupant, even if they
            // are the same handle. Fresh/staged owners transfer with no retain.
            if (borrowed) ManagedRef(1);
            Line("MOV r6, r0");
            LoadRaw(name, 0); ManagedRef(-1);
            Line("MOV r0, r6"); Store(name);
        }
        // Release the managed reference held by a root and replace its home with canonical
        // null.
        void ClearManagedRoot(string name)
        {
            LoadRaw(name, 0); ManagedRef(-1);
            Line("LI r0, 0"); Store(name);
        }
        // Emit cleanup for proven last uses of managed roots, preserving cached literal
        // roots.
        void ClearLastManagedUses(IEnumerable<string> names)
        {
            // Literal definitions are cache roots even after their last TIR
            // use. All other homes are independent counted owners, so a
            // proven-dead home can be cleared regardless of live aliases.
            // HREF drops one root only. The heap owns all parent-child edges.
            foreach (string name in names.Where(n => OwnsManagedRoot(n) && !expandedLiterals.ContainsKey(n))
                         .Distinct(StringComparer.Ordinal).OrderBy(n => slots[n]))
                ClearManagedRoot(name);
        }
        // Load a reference's address and generation into the monitor convention, unpacking
        // compact handles when enabled.
        void LoadReference(string name)
        {
            if (compact) { LoadRaw(name, 0); CompactCall(2201); }
            else { LoadRaw(name, 0); Line($"LDSP r2, {slots[name] + 1}"); }
        }
        // The monitor atomically replaces a paired slot. Borrowed inputs are
        // retained before the old owner is released; fresh inputs transfer ownership.
        void ReplaceReference(string name, bool borrowed, bool packed = false)
        {
            if (compact && !packed) CompactCall(2203);
            Line($"LI r4, {slots[name]}");
            Line($"LI r1, {(borrowed ? 1 : 0)}");
            CompactCall(compact ? 2199 : 2195);
        }
        // Pinned literal homes are also lazy caches. Never clear them early:
        // repeated execution would allocate another permanent literal each time.
        bool CanClearEarly(string name) => IsReference(name) &&
            ownership!.Values[name].Origin != ReferenceOrigin.PinnedLiteral;
        // Enumerate all values that die at an instruction, including its unused definition.
        IEnumerable<string> InstructionClears(InstructionLifetime point) =>
            point.DeadDefinition is { } dead ? point.LastUses.Append(dead) : point.LastUses;
        // Enumerate references ending on a CFG edge except names being installed as
        // destination block parameters.
        IEnumerable<string> EdgeClears(BranchTarget edge, EdgeLifetime lifetime)
        {
            var newHomes = program.Blocks[edge.Block].Parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            return lifetime.EndingNames.Where(n => !newHomes.Contains(n))
                .Concat(ownership!.Blocks[edge.Block].UnusedParameters);
        }
        // Forward may-occupancy analysis. A missing name means its pair is
        // definitely null on every path to this point. Union, never intersection,
        // at joins/backedges. All reference homes start null at VM entry.
        var occupiedEntry = program.Blocks.Keys.ToDictionary(n => n,
            _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        // Unlike the historical parameterless path, the typed prologue
        // installs reference owners before the first TIR block is entered.
        if (typedEntry && optimize)
            occupiedEntry[program.Entry].UnionWith(validated.EntryParameters.Select(p => p.Name).Where(IsReference));
        var occupiedExit = new HashSet<string>(StringComparer.Ordinal);
        // Record a newly defined reference as present in the current ownership-state
        // analysis.
        void ApplyDefinition(HashSet<string> state, TirInstruction op)
        {
            if (op.Dest is { } dest && IsReference(dest)) state.Add(dest);
        }
        // Remove references eligible for early clearing from the analysis state.
        void ApplyClears(HashSet<string> state, IEnumerable<string> names) =>
            state.ExceptWith(names.Where(CanClearEarly));
        // Record reference parameters installed by the selected CFG edge.
        void ApplyParameters(HashSet<string> state, BranchTarget edge) =>
            state.UnionWith(program.Blocks[edge.Block].Parameters.Select(p => p.Name).Where(IsReference));
        if (optimize)
        {
            bool changed;
            do
            {
                changed = false;
                foreach (var (label, block) in program.Blocks)
                {
                    var state = new HashSet<string>(occupiedEntry[label], StringComparer.Ordinal);
                    var life = ownership!.Blocks[label];
                    for (int i = 0; i < block.Instructions.Count; i++)
                    {
                        ApplyDefinition(state, block.Instructions[i]);
                        ApplyClears(state, InstructionClears(life.Instructions[i]));
                    }
                    BranchTarget[] edges = block.Terminator switch
                    {
                        Branch a => [a.Target], Switch3 a => [a.Less, a.Equal, a.Greater], _ => []
                    };
                    for (int i = 0; i < edges.Length; i++)
                    {
                        var edge = edges[i];
                        var outgoing = new HashSet<string>(state, StringComparer.Ordinal);
                        ApplyParameters(outgoing, edge);
                        ApplyClears(outgoing, EdgeClears(edge, life.Edges[i]));
                        int before = occupiedEntry[edge.Block].Count;
                        occupiedEntry[edge.Block].UnionWith(outgoing);
                        changed |= before != occupiedEntry[edge.Block].Count;
                    }
                    if (block.Terminator is Return or ReturnVoid) occupiedExit.UnionWith(state);
                }
            } while (changed);
        }
        // Emit releases and clearing for distinct proven-dead reference homes, avoiding
        // absent or already-cleared owners when tracked.
        void ClearEarly(IEnumerable<string> names, HashSet<string>? state)
        {
            foreach (string name in names.Where(CanClearEarly).Distinct(StringComparer.Ordinal).OrderBy(n => slots[n]))
            {
                if (state is not null && !state.Remove(name)) continue;
                Line("LI r0, 0"); if (!compact) Line("LI r2, 0"); ReplaceReference(name, borrowed: false, packed: compact);
            }
        }
        int serial = 0;
        // Allocate a unique internal VM assembly label.
        string Fresh() => "local" + serial++;
        // Emit the checked TIR instruction budget decrement using reserved r8.
        void Step()
        {
            string ready = Fresh();
            Line($"BRP r8, {ready}");
            Line("TRAP 2");
            Line(ready + ":");
            Line("ADDI r8, r8, -1");
        }
        // Lower a control-flow edge by staging parallel copies and ownership changes, then
        // installing the target block parameters and jumping.
        void Edge(BranchTarget edge, EdgeLifetime? lifetime, HashSet<string>? incomingState,
            EdgeLifetime? managedLifetime = null)
        {
            var parameters = program.Blocks[edge.Block].Parameters;
            if (trackLength)
            {
                // Stage before overwriting any flag on a cyclic backedge.
                int cursor = flagStage;
                for (int i = 0; i < parameters.Count; i++)
                    if (parameters[i].Type.Kind == "buf")
                    {
                        Line($"LDSP r0, {lengthFlags[edge.Arguments[i]]}");
                        Line($"STSP r0, {cursor++}");
                    }
                cursor = flagStage;
                foreach (var parameter in parameters)
                    if (parameter.Type.Kind == "buf")
                    {
                        Line($"LDSP r0, {cursor++}");
                        Line($"STSP r0, {lengthFlags[parameter.Name]}");
                    }
            }
            if (expandedV6)
            {
                // Word-addressed staging is also an owner for each nontrivial
                // managed argument. Retain all incoming owners before any
                // home can release its previous occupant, including aliases,
                // cycles and duplicated arguments. Pairs occupy two words;
                // a protected identity handle still occupies exactly one.
                int stage = homeWords;
                for (int i = 0; i < edge.Arguments.Count; i++)
                {
                    string argument = edge.Arguments[i];
                    int width = ValueWords(types[argument]);
                    if (OwnsManagedRoot(argument))
                    {
                        if (argument != parameters[i].Name)
                        {
                            LoadRaw(argument, 0); ManagedRef(1);
                            Line($"STSP r0, {stage}");
                        }
                    }
                    else for (int word = 0; word < width; word++)
                    {
                        Line($"LDSP r0, {slots[argument] + word}");
                        Line($"STSP r0, {stage + word}");
                    }
                    stage += width;
                }
                stage = homeWords;
                for (int i = 0; i < parameters.Count; i++)
                {
                    var parameter = parameters[i];
                    int width = ValueWords(parameter.Type);
                    if (OwnsManagedRoot(parameter.Name))
                    {
                        if (edge.Arguments[i] != parameter.Name)
                        {
                            Line($"LDSP r0, {stage}");
                            InstallManagedRoot(parameter.Name, borrowed: false);
                            Line("LI r0, 0"); Line($"STSP r0, {stage}");
                        }
                    }
                    else for (int word = 0; word < width; word++)
                    {
                        Line($"LDSP r0, {stage + word}");
                        Line($"STSP r0, {slots[parameter.Name] + word}");
                    }
                    stage += width;
                }
                if (managedLifetime is not null)
                {
                    var successors = parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
                    ClearLastManagedUses(managedLifetime.EndingNames.Where(n => !successors.Contains(n))
                        .Concat(managedLifetimes!.Blocks[edge.Block].UnusedParameters));
                }
                Line($"BR {labels[edge.Block]}");
                return;
            }
            // A permutation of distinct reference homes preserves the complete
            // multiset of owners. Identity copies need no work, even on a
            // mixed edge: any additional destinations still retain their inputs.
            var sourceHomes = new HashSet<string>(StringComparer.Ordinal);
            var destinationHomes = new HashSet<string>(StringComparer.Ordinal);
            bool distinctSources = true;
            if (optimizeEdges && owned)
            {
                for (int i = 0; i < parameters.Count; i++)
                {
                    if (!IsReference(parameters[i].Name)) continue;
                    distinctSources &= sourceHomes.Add(edge.Arguments[i]);
                    destinationHomes.Add(parameters[i].Name);
                }
            }
            bool permutation = optimizeEdges && owned && distinctSources &&
                sourceHomes.Count != 0 && sourceHomes.SetEquals(destinationHomes);
            // Identify self-assignments whose existing reference owner can remain in place
            // during an optimized or managed edge transfer.
            bool Identity(int i) => edge.Arguments[i] == parameters[i].Name &&
                (optimizeEdges && owned && IsReference(parameters[i].Name) || OwnsManagedRoot(parameters[i].Name));
            for (int i = 0; i < edge.Arguments.Count; i++)
            {
                if (Identity(i)) continue;
                string argument = edge.Arguments[i];
                int stage = homeWords + i * stagingStride;
                if (IsReference(argument))
                {
                    if (compact) LoadRaw(argument, 0); else LoadReference(argument);
                    // Non-permutations must retain every non-identity staged
                    // reference before any destination can lose its old owner.
                    // Permutation staging is a borrowed snapshot, not an owner.
                    if (!permutation) CompactCall(compact ? 2197 : 2189);
                    if (!compact) Line($"STSP r2, {stage + 1}");
                }
                else if (OwnsManagedRoot(argument))
                {
                    // Snapshot AND retain every non-identity managed input
                    // before any destination is replaced, including cycles
                    // and duplicate arguments. The staging word is an owner.
                    LoadRaw(argument, 0); ManagedRef(1);
                }
                else Load(argument, 0);
                Line($"STSP r0, {stage}");
            }
            for (int i = 0; i < parameters.Count; i++)
            {
                if (Identity(i)) continue;
                int stage = homeWords + i * stagingStride;
                Line($"LDSP r0, {stage}");
                if (IsReference(parameters[i].Name))
                {
                    if (!compact) Line($"LDSP r2, {stage + 1}");
                    if (permutation)
                    {
                        // All source pairs were captured before any write.
                        // The destination already owned one of the permuted
                        // references, so no retain or release is required.
                        Store(parameters[i].Name);
                        if (!compact) Line($"STSP r2, {slots[parameters[i].Name] + 1}");
                    }
                    else ReplaceReference(parameters[i].Name, borrowed: false, packed: compact);
                    // Clear staging after the transfer (borrowed or owning).
                    Line("LI r0, 0"); Line($"STSP r0, {stage}"); if (!compact) Line($"STSP r0, {stage + 1}");
                }
                else if (OwnsManagedRoot(parameters[i].Name))
                {
                    InstallManagedRoot(parameters[i].Name, borrowed: false);
                    // Staging's obligation transferred to the new home.
                    Line("LI r0, 0"); Line($"STSP r0, {stage}");
                }
                else Store(parameters[i].Name);
            }
            if (managedLifetime is not null)
            {
                // After the transfer, do not clear overwritten successor
                // homes unless the incoming parameter is itself unused.
                var successors = parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
                ClearLastManagedUses(managedLifetime.EndingNames.Where(n => !successors.Contains(n))
                    .Concat(managedLifetimes!.Blocks[edge.Block].UnusedParameters));
            }
            if (early)
            {
                // Copies have already captured and retained incoming handles.
                // Never clear an old name if the same home now holds a live
                // successor parameter (including self-loop swaps/duplicates).
                // Each emitted edge gets its own state; sibling arms must not
                // inherit mutations made while emitting another arm.
                var state = incomingState is null ? null : new HashSet<string>(incomingState, StringComparer.Ordinal);
                if (state is not null) ApplyParameters(state, edge);
                ClearEarly(EdgeClears(edge, lifetime!), state);
            }
            Line($"BR {labels[edge.Block]}");
        }
        // Load the binary operands, emit the register operation and check the result width
        // when requested.
        void Binary(string opcode, string left, string right, TirType? type)
        {
            Load(left, 0); Load(right, 1);
            Line($"{opcode} r0, r0, r1");
            if (type is not null) Line($"CHK r0, {type.Width}");
        }

        // Materialize an already rounded Float27 reference value exactly into a register
        // without a textual round trip.
        void FloatConstant(TernaryFloat value, int register = 0)
        {
            // Pack the already rounded reference value exactly; never round via decimal text.
            var packed = value.Exponent * BigInteger.Pow(3, value.Format.P) + value.Significand;
            Line($"LI r{register}, {packed.ToString(CultureInfo.InvariantCulture)}");
        }

        // Return the legacy monitor's element tag for the given supported scalar or string
        // type.
        static int ElementTag(TirType type) => type.Kind switch
        {
            "bool" => 1, "trit" => 2, "char" => TernaryVmTypedEntry.CharTag, "string" => TernaryVmTypedEntry.StringTag, "ti" => 100 + type.Width,
            "tf" => 10000 + 256 * type.Width + type.ExponentWidth,
            _ => throw new NotSupportedException($"Unsupported buffer element {type}.")
        };
        // Return the expanded protected array element tag for the selected representation.
        static int ExpandedElementTag(TirType element) => element.Kind switch
        {
            "bool" => 29, "trit" => 28, "ti" => element.Width,
            "tf" when RangeFloat(element) => 30,
            "tf" when SupportedFloat(element.FloatFormat) => 31,
            "char" => ExpandedVmMemoryProfile.CharArrayTag,
            "complex" => ProtectedComplexElementCodec.RangeFormatProtectedTag,
            "complexp" => ProtectedComplexElementCodec.PrecisionFormatProtectedTag,
            _ => throw new NotSupportedException($"Unsupported protected array element {element}.")
        };

        // Only protected payload cells use the zero sentinel. Registers and
        // spills always carry the strict canonical scalar encoding.
        void DecodeExpandedFloatCell(TirType element, int register = 0)
        {
            string zero = Fresh(), done = Fresh();
            Line($"BRZ r{register}, {zero}");
            Line($"FCHK{FloatSuffix(element)} r{register}");
            Line($"BR {done}");
            Line(zero + ":");
            FloatConstant(TernaryFloat.Finite(element.FloatFormat, 0, element.FloatFormat.Emin), register);
            Line(done + ":");
        }
        // Validate the canonical scalar float word and translate its zero to the protected
        // payload sentinel while preserving the handle and offset registers.
        void EncodeExpandedFloatCell(TirType element)
        {
            // Validate the scalar first, then replace its unique zero encoding.
            // r0 (handle) and r2 (offset) survive both instructions.
            Line($"FCHK{FloatSuffix(element)} r3");
            var zero = TernaryFloat.Finite(element.FloatFormat, 0, element.FloatFormat.Emin);
            var packed = zero.Exponent * BigInteger.Pow(3, zero.Format.P) + zero.Significand;
            Line($"LI r4, {packed.ToString(CultureInfo.InvariantCulture)}");
            Line("CMP r4, r3, r4");
            string done = Fresh();
            Line($"BRN r4, {done}"); Line($"BRP r4, {done}");
            Line("LI r3, 0");
            Line(done + ":");
        }
        // Check Unicode scalar values loaded from (or written to) protected memory.
        // r5 is scratch here: the next heap call reloads the service selector.
        // In particular r4 (copy end or pending length), r6 and r7 survive.
        void CheckExpandedChar(int register)
        {
            string invalid = Fresh(), valid = Fresh();
            Line($"BRN r{register}, {invalid}");
            Line($"LI r5, {UnicodeScalar.Maximum}"); Line($"CMP r5, r{register}, r5");
            Line($"BRP r5, {invalid}");
            Line("LI r5, 55296"); Line($"CMP r5, r{register}, r5"); Line($"BRN r5, {valid}");
            Line("LI r5, 57343"); Line($"CMP r5, r{register}, r5"); Line($"BRP r5, {valid}");
            Line(invalid + ":"); Line("TRAP 0"); // Existing InvalidEncoding trap in v5.
            Line(valid + ":");
        }
        // Load a legacy buffer reference and validate its stored element tag before access.
        void BufferHeader(string name)
        {
            Load(name, 0);
            Line("LD r2, r0, 1");
            Line($"LI r3, {ElementTag(types[name].ElementType!)}");
            Line("CMP r2, r2, r3");
            string valid = Fresh(); Line($"BRZ r2, {valid}"); Line("TRAP 13"); Line(valid + ":");
        }
        // Validate a legacy buffer index and compute the corresponding payload address.
        void BufferAddress(string buffer, string index)
        {
            BufferHeader(buffer); Load(index, 1);
            Line("BRN r1, buffer_index_error");
            Line("LD r2, r0, 0"); Line("CMP r2, r1, r2");
            string valid = Fresh(); Line($"BRN r2, {valid}"); Line("BR buffer_index_error");
            Line(valid + ":"); Line("ADD r0, r0, r1"); Line("ADDI r0, r0, 2");
        }
        // Read and validate the expanded raw buffer descriptor, leaving its checked logical
        // length available for subsequent operations.
        void ExpandedBufferLength(string buffer)
        {
            LoadRaw(buffer, 0);
            Line("LI r2, 2"); CompactCall(3648);
            var element = types[buffer].ElementType!;
            int tag = ExpandedElementTag(element);
            string validTag = Fresh();
            Line($"LI r4, {tag}"); Line("CMP r4, r3, r4"); Line($"BRZ r4, {validTag}");
            Line($"LI r4, {-tag}"); Line("CMP r4, r3, r4"); Line($"BRZ r4, {validTag}");
            Line("TRAP 13"); Line(validTag + ":");
            Line("LI r2, 0"); CompactCall(3648);
        }
        // Validate the expanded buffer index against its descriptor and compute the protected
        // element offset.
        void ExpandedBufferAddress(string buffer, string index)
        {
            ExpandedBufferLength(buffer);
            LoadRaw(index, 2);
            Line("BRN r2, buffer_index_error");
            Line("CMP r4, r2, r3"); Line("BRZ r4, buffer_index_error"); Line("BRP r4, buffer_index_error");
            Line("ADDI r2, r2, 3");
        }
        // Emit array construction using the enabled expanded representation, respecting the
        // requested length, capacity and fixed-capacity policy.
        void AllocateExpanded(TirType type, string length, string capacity, bool fixedCapacity)
        {
            if (IsStringArray(type))
            {
                // The managed header has an ownership word and cannot be
                // manufactured using the raw protected-array allocation path.
                LoadRaw(length, 0); LoadRaw(capacity, 2);
                int stringTag = ExpandedVmMemoryProfile.StringArrayTag;
                Line($"LI r3, {(fixedCapacity ? -stringTag : stringTag)}"); CompactCall(enableStringArrayIdentities ? 3680 : 3664);
                return;
            }
            if (IsIdentityArray(type))
            {
                LoadRaw(length, 0); LoadRaw(capacity, 2);
                int primitiveTag = ExpandedElementTag(type.ElementType!);
                Line($"LI r3, {(fixedCapacity ? -primitiveTag : primitiveTag)}");
                CompactCall(3680);
                return;
            }
            LoadRaw(capacity, 0);
            Line("BRN r0, buffer_size_error");
            if (length != capacity)
            {
                LoadRaw(length, 3);
                Line("BRN r3, buffer_size_error");
                Line("CMP r2, r3, r0"); Line("BRP r2, buffer_size_error");
            }
            Line($"LI r2, {ExpandedVmMemoryProfile.MaximumSingleWordArrayCapacity}");
            Line("CMP r2, r0, r2"); Line("BRP r2, buffer_memory_error");
            Line("ADDI r0, r0, 3"); CompactCall(3646);
            LoadRaw(length, 3); Line("LI r2, 0"); CompactCall(3649);
            if (length != capacity) LoadRaw(capacity, 3);
            Line("LI r2, 1"); CompactCall(3649);
            var element = type.ElementType!;
            int tag = ExpandedElementTag(element);
            if (fixedCapacity) tag = -tag;
            Line("LI r2, 2"); Line($"LI r3, {tag}"); CompactCall(3649);
        }
        // Select the enabled expanded, M1, native-buffer or legacy allocation sequence for a
        // TIR allocation instruction.
        void Allocate(AllocOp a)
        {
            if (expanded) AllocateExpanded(a.ResultType, a.Count, a.Count, false);
            else if (nativeBuffer)
            {
                LoadRaw(a.Count, 0); Line($"LI r2, {ElementTag(a.ResultType.ElementType!)}"); CompactCall(1459);
            }
            else { Load(a.Count, 1); AllocateBuffer(a.ResultType); }
        }
        // Emit allocation checks and initialization for a legacy buffer using the configured
        // heap mode.
        void AllocateBuffer(TirType type)
        {
            Line("BRN r1, buffer_size_error");
            if (managed)
            {
                Line("LI r2, 4094"); Line("CMP r2, r1, r2"); Line("BRP r2, buffer_memory_error");
                Line("MOV r4, r1"); Line("ADDI r0, r1, 2");
                Line("LI r5, 2188"); Line("SYS 13");
                if (owned) Line($"STSP r2, {scratch}");
                Line("MOV r1, r4"); Line("MOV r4, r0"); Line("MOV r7, r3");
            }
            else
            {
                Line("SUB r2, r6, r7"); Line("ADDI r2, r2, -2");
                Line("CMP r2, r1, r2"); Line("BRP r2, buffer_memory_error");
                Line("MOV r4, r7");
            }
            Line("ST r1, r4, 0");
            Line($"LI r2, {ElementTag(type.ElementType!)}"); Line("ST r2, r4, 1");
            Line("ADDI r3, r4, 2");
            if (!managed) Line("ADD r7, r3, r1");
            if (type.ElementType!.IsFloat)
                FloatConstant(TernaryFloat.Finite(type.ElementType!.FloatFormat, 0, type.ElementType!.FloatFormat.Emin));
            else Line("LI r0, 0");
            string loop = Fresh(), done = Fresh();
            Line(loop + ":"); Line($"BRZ r1, {done}");
            Line("ST r0, r3, 0"); Line("ADDI r3, r3, 1"); Line("ADDI r1, r1, -1");
            Line($"BR {loop}"); Line(done + ":"); Line("MOV r0, r4");
        }

        // Load a compact buffer reference and place its expected element tag in the monitor
        // operand register.
        void CompactBufferOperand(string name)
        {
            LoadRaw(name, 0); Line($"LI r2, {ElementTag(types[name].ElementType!)}");
        }
        // Lower independent buffer copying through the selected runtime representation and
        // its required ownership and allocation services.
        void CopyBuffer(BufferCopyOp a)
        {
            if (expanded)
            {
                if (IsStringArray(a.ResultType))
                {
                    // Shallow construction returns a fresh parent and retains
                    // each occupied child edge inside a single guest service.
                    LoadRaw(a.Buffer, 0); CompactCall(enableStringArrayIdentities ? 3688 : 3672);
                    return;
                }
                if (IsIdentityArray(a.ResultType))
                {
                    LoadRaw(a.Buffer, 0);
                    Line($"LI r4, {ExpandedElementTag(a.ResultType.ElementType!)}");
                    CompactCall(3688);
                    return;
                }
                // r6 holds the unpublished destination; r7 is the payload offset.
                // Heap calls preserve both registers and the TIR budget in r8.
                LoadRaw(a.Buffer, 0); Line("LI r2, 2"); CompactCall(3648);
                var element = a.ResultType.ElementType!;
                int tag = ExpandedElementTag(element);
                string validTag = Fresh();
                Line($"LI r4, {tag}"); Line("CMP r4, r3, r4"); Line($"BRZ r4, {validTag}");
                Line($"LI r4, {-tag}"); Line("CMP r4, r3, r4"); Line($"BRZ r4, {validTag}");
                Line("TRAP 13"); Line(validTag + ":");
                Line("LI r2, 0"); CompactCall(3648); Line("MOV r4, r3");
                Line("BRN r4, buffer_size_error");
                Line("LI r2, 1"); CompactCall(3648);
                Line("BRN r3, buffer_size_error");
                Line("CMP r2, r4, r3"); Line("BRP r2, buffer_size_error");
                Line($"LI r2, {ExpandedVmMemoryProfile.MaximumSingleWordArrayCapacity}");
                Line("CMP r2, r3, r2"); Line("BRP r2, buffer_memory_error");
                Line("ADDI r0, r3, 3"); CompactCall(3646); Line("MOV r6, r0");
                for (int offset = 0; offset < 3; offset++)
                {
                    LoadRaw(a.Buffer, 0); Line($"LI r2, {offset}"); CompactCall(3648);
                    Line("MOV r0, r6"); CompactCall(3649);
                }
                Line("ADDI r4, r4, 3"); Line("LI r7, 3");
                string copyLoop = Fresh(), copyDone = Fresh();
                Line(copyLoop + ":"); Line("CMP r2, r7, r4"); Line($"BRZ r2, {copyDone}");
                LoadRaw(a.Buffer, 0); Line("MOV r2, r7"); CompactCall(3648);
                string? skipZero = element.IsFloat || element == TirType.Char ? Fresh() : null;
                if (skipZero is not null)
                {
                    // A fresh destination already contains zero payload words;
                    // skipping these stores preserves nonresident payload pages.
                    Line($"BRZ r3, {skipZero}");
                    if (element.IsFloat) Line($"FCHK{FloatSuffix(element)} r3");
                    else CheckExpandedChar(3);
                }
                Line("MOV r0, r6"); CompactCall(3649);
                if (skipZero is not null) Line(skipZero + ":");
                Line("ADDI r7, r7, 1"); Line($"BR {copyLoop}");
                Line(copyDone + ":"); Line("MOV r0, r6");
                return;
            }
            if (nativeBuffer) { CompactBufferOperand(a.Buffer); CompactCall(1460); return; }
            BufferHeader(a.Buffer);
            Line(managed ? "MOV r6, r0" : "MOV r5, r0"); Line("LD r1, r0, 0");
            AllocateBuffer(a.ResultType);
            if (managed) Line("MOV r5, r6");
            Line("LD r1, r5, 0"); Line("ADDI r5, r5, 2"); Line("ADDI r3, r4, 2");
            string loop = Fresh(), done = Fresh();
            Line(loop + ":"); Line($"BRZ r1, {done}");
            Line("LD r0, r5, 0"); Line("ST r0, r3, 0");
            Line("ADDI r5, r5, 1"); Line("ADDI r3, r3, 1"); Line("ADDI r1, r1, -1");
            Line($"BR {loop}"); Line(done + ":"); Line("MOV r0, r4");
        }

        Line("; TRIAD scalar VM backend; r8 = TIR budget");
        Line($"LI r8, {maxInstructions.ToString(CultureInfo.InvariantCulture)}");
        // Fail before allocation if scalar ownership is missing. HREF(null)
        // cannot distinguish the array capability: by the approved D7A policy,
        // a missing array profile fails closed at the first HSA call instead.
        if (hasManagedRoots) { Line("LI r0, 0"); ManagedRef(0); }
        if (frame != 0) Line($"ADJSP -{frame}");
        if (managed)
        {
            Line($"LI r0, {TernaryVmMachine.RamWordCount - frame}");
            CompactCall(compact ? 2202 : 2194); Line("MOV r7, r3");
        }
        else if (usesBuffers && !expanded && !m1Buffer)
        {
            Line("LI r7, 0 ; heap-start relocation");
            Line($"LI r6, {TernaryVmMachine.RamWordCount - frame}");
        }
        // Literal SSA homes are initialized to a null pointer, then allocated
        // lazily on first execution. A loop reuses its immutable descriptor.
        if (owned)
        {
            Line("LI r0, 0");
            foreach (string name in slots.Keys.Where(IsReference).DistinctBy(n => slots[n]))
            {
                Store(name); if (!compact) Line($"STSP r0, {slots[name] + 1}");
            }
        }
        else if (literals.Count != 0 && !expanded)
        {
            Line("LI r0, 0");
            foreach (var literal in literals) Store(literal.Dest!);
        }
        // Expanded v5's newly reserved stack is demand-zero. Its permanent
        // literal homes are initially null without eager stores.
        if (monitorEntry)
        {
            // SYS 1 reads a signed decimal into r0, reports transport status in r1.
            // Count first, then one value per line. Frame initialization is not a TIR step.
            void Read() { Line("SYS 1"); Line("BRP r1, entry_parse"); }
            Read(); Line($"LI r2, {validated.EntryParameters.Count}"); Line("CMP r2, r0, r2");
            Line("BRN r2, entry_count"); Line("BRP r2, entry_count");
            foreach (var p in validated.EntryParameters)
            {
                Read();
                Line($"LI r2, {p.Type.MinValue.ToString(CultureInfo.InvariantCulture)}");
                Line("CMP r2, r0, r2"); Line("BRN r2, entry_range");
                Line($"LI r2, {p.Type.MaxValue.ToString(CultureInfo.InvariantCulture)}");
                Line("CMP r2, r0, r2"); Line("BRP r2, entry_range");
                Store(p.Name);
            }
        }
        if (typedEntry)
        {
            // Typed monitor v1: count first, then one token per declared parameter.
            // SYS 13 selector requests the physical value type; the host never
            // substitutes constants or recompiles the image for an invocation.
            void ReadTyped(int tag, string rangeLabel)
            {
                bool referenceInput = tag == TernaryVmTypedEntry.StringTag || tag >= TernaryVmTypedEntry.ArrayTagBase;
                if (referenceInput) Line("MOV r3, r7");
                Line($"LI r2, {tag}");
                Line($"LI r5, {TernaryVmTypedEntry.ReadSelector}"); Line("SYS 13");
                // A managed reference returns its generation in r2. Do not
                // overwrite that identity while checking the transport status.
                string check = referenceInput ? "r4" : "r2";
                Line($"LI {check}, 3"); Line($"CMP {check}, r1, {check}"); Line($"BRZ {check}, entry_limit");
                Line($"LI {check}, 2"); Line($"CMP {check}, r1, {check}"); Line($"BRZ {check}, {rangeLabel}");
                Line("BRP r1, entry_parse");
                if (referenceInput) Line("MOV r7, r3");
            }
            ReadTyped(ElementTag(TirType.Ti(27)), "entry_count");
            Line($"LI r2, {validated.EntryParameters.Count}"); Line("CMP r2, r0, r2");
            Line("BRN r2, entry_count"); Line("BRP r2, entry_count");
            foreach (var p in validated.EntryParameters)
            {
                int tag = p.Type == TirType.Char ? TernaryVmTypedEntry.CharTag :
                    p.Type == TirType.String ? TernaryVmTypedEntry.StringTag :
                    p.Type.Kind == "buf" ? TernaryVmTypedEntry.ArrayTagBase + ElementTag(p.Type.ElementType!) : ElementTag(p.Type);
                ReadTyped(tag, "entry_range");
                if (IsReference(p.Name))
                {
                    if (compact) CompactCall(2203);
                    Store(p.Name);
                    if (!compact) Line($"STSP r2, {slots[p.Name] + 1}");
                }
                else Store(p.Name);
            }
        }
        Line($"BR {labels[program.Entry]}");
        foreach (var (name, block) in program.Blocks)
        {
            plan = plans?[name];
            Line(labels[name] + ":");
            var state = optimize ? new HashSet<string>(occupiedEntry[name], StringComparer.Ordinal) : null;
            int instructionIndex = 0;
            foreach (var instruction in block.Instructions)
            {
                Step();
                // A forwarded string is the same object, not a copy. Move the
                // source slot's existing owner only when its name dies here,
                // the destination is empty, and the source is not a literal cache.
                if (moveOwnership && state is not null && instruction is TextFormatOp forwarded &&
                    ownership!.Values[forwarded.Dest!].Origin == ReferenceOrigin.ForwardedReference &&
                    CanClearEarly(forwarded.Operand) && state.Contains(forwarded.Operand) &&
                    !state.Contains(forwarded.Dest!) && forwarded.Operand != forwarded.Dest &&
                    ownership.Blocks[name].Instructions[instructionIndex].LastUses.Contains(forwarded.Operand))
                {
                    if (compact) LoadRaw(forwarded.Operand, 0); else LoadReference(forwarded.Operand);
                    Store(forwarded.Dest!); if (!compact) Line($"STSP r2, {slots[forwarded.Dest!] + 1}");
                    // Clear the old pair without releasing the transferred owner.
                    Line("LI r0, 0"); Line($"STSP r0, {slots[forwarded.Operand]}");
                    if (!compact) Line($"STSP r0, {slots[forwarded.Operand] + 1}");
                    state.Remove(forwarded.Operand); state.Add(forwarded.Dest!);
                    ClearEarly(InstructionClears(ownership.Blocks[name].Instructions[instructionIndex]), state);
                    instructionIndex++;
                    continue;
                }
                if (instruction.Dest is { } target && lengthFlags.TryGetValue(target, out int flag)
                    && instruction is not Select3Op)
                {
                    string? source = instruction switch
                    {
                        BufferCopyOp copy => copy.Buffer,
                        BufferDeepCopyOp deep => deep.Buffer,
                        BufferSnapshotOp snapshot => snapshot.Buffer,
                        _ => null
                    };
                    if (source is not null) Line($"LDSP r0, {lengthFlags[source]}");
                    else if (instruction is CapacityAllocOp { FixedLength: true }) Line("LI r0, 1");
                    else Line("LI r0, 0"); // slices, concatenations and popped suffixes are growable
                    Line($"STSP r0, {flag}");
                }
                switch (instruction)
                {
                    case CapacityAllocOp a when a.FixedLength:
                        // Validate the initializer prefix before using capacity
                        // as the published length. Missing cells are demand-zero.
                        LoadRaw(a.Length, 3); LoadRaw(a.Capacity, 0);
                        Line("BRN r3, buffer_size_error");
                        Line("CMP r2, r3, r0"); Line("BRP r2, buffer_size_error");
                        AllocateExpanded(a.ResultType, a.Capacity, a.Capacity, true);
                        break;
                    case CapacityAllocOp a:
                        AllocateExpanded(a.ResultType, a.Length, a.Capacity, a.FixedCapacity);
                        break;
                    case CapacityOp a:
                        if (IsStringArray(types[a.Buffer]))
                        { LoadRaw(a.Buffer, 0); CompactCall(enableStringArrayIdentities ? 3681 : 3665); Line("MOV r0, r3"); }
                        else if (IsIdentityArray(types[a.Buffer]))
                        {
                            LoadRaw(a.Buffer, 0);
                            Line($"LI r4, {ExpandedElementTag(types[a.Buffer].ElementType!)}");
                            CompactCall(3681); Line("MOV r0, r3");
                        }
                        else { LoadRaw(a.Buffer, 0); Line("LI r2, 1"); CompactCall(3648); Line("MOV r0, r3"); }
                        if (a.ResultType.Width <= 27) Line($"CHK r0, {a.ResultType.Width}");
                        break;
                    case AllocOp a when localM1: CreateLocal(a.Dest!, null); break;
                    case BufferCopyOp a when localM1: CreateLocal(a.Dest!, a.Buffer); break;
                    case AllocOp a when m1Buffer:
                    {
                        m1Owners!.Add(a.Dest!, 7);
                        string empty = Fresh();
                        LoadRaw(a.Count, 2);
                        Line("BRN r2, buffer_size_error"); Line($"BRZ r2, {empty}");
                        Line($"LI r1, {m1Capacity}");
                        Line("CMP r1, r2, r1"); Line("BRP r1, buffer_memory_error");
                        Line("LI r0, 27"); Line($"LI r3, {m1Base}"); CompactCall(4378);
                        MoveM1Owner(0, 7);
                        Line(empty + ":"); LoadRaw(a.Count, 0);
                        break;
                    }
                    case BufferCopyOp a when m1Buffer:
                    {
                        m1Owners!.Add(a.Dest!, 6);
                        string empty = Fresh(), loop = Fresh();
                        LoadRaw(a.Buffer, 2); Line($"BRZ r2, {empty}");
                        Line($"LI r1, {m1Capacity / 2}");
                        Line("CMP r1, r2, r1"); Line("BRP r1, buffer_memory_error");
                        Line("LI r0, 27"); Line($"LI r3, {m1Base}"); Line("ADD r3, r3, r2");
                        CompactCall(4378); MoveM1Owner(0, 6);
                        // SYS 13 preserves r3 (index) and r4 (length) for both word services.
                        LoadRaw(a.Buffer, 4); Line("LI r3, 0");
                        Line(loop + ":");
                        Line("MOV r0, r7"); CompactCall(4382);
                        Line("MOV r0, r6"); CompactCall(4383);
                        Line("ADDI r3, r3, 1"); Line("CMP r1, r3, r4"); Line($"BRN r1, {loop}");
                        Line(empty + ":"); LoadRaw(a.Buffer, 0);
                        break;
                    }
                    case LoadOp a when m1Buffer: M1Access(a.Buffer, a.Index, null); break;
                    case StoreOp a when m1Buffer: M1Access(a.Buffer, a.Index, a.Value); break;
                    case LengthOp a when m1Buffer:
                        LoadRaw(a.Buffer, 0);
                        if (a.ResultType.Width <= 27) Line($"CHK r0, {a.ResultType.Width}");
                        break;
                    case AllocOp a: Allocate(a); break;
                    case BufferCopyOp a: CopyBuffer(a); break;
                    case BufferSnapshotOp a:
                        if (IsStringArray(a.ResultType))
                        { LoadRaw(a.Buffer, 0); CompactCall(enableStringArrayIdentities ? 3690 : 3672); }
                        else if (IsIdentityArray(a.ResultType))
                        {
                            LoadRaw(a.Buffer, 0);
                            Line($"LI r4, {ExpandedElementTag(a.ResultType.ElementType!)}");
                            CompactCall(3690);
                        }
                        else CopyBuffer(new BufferCopyOp(a.Dest!, a.ResultType, a.Buffer));
                        break;
                    case BufferDeepCopyOp a when expanded && enableStringArrays && IsStringArray(a.ResultType):
                        LoadRaw(a.Buffer, 0); CompactCall(enableStringArrayIdentities ? 3689 : 3675);
                        break;
                    case BufferSliceOp a when expanded && IsExpandedArrayOperation(a.ResultType):
                        LoadRaw(a.Buffer, 0); LoadRaw(a.Start, 2); LoadRaw(a.Count, 3);
                        if (!IsStringArray(a.ResultType))
                            Line($"LI r4, {ExpandedElementTag(a.ResultType.ElementType!)}");
                        CompactCall(enableStringArrayIdentities ? 3693 : 3673); // Fresh parent; guest retains child edges.
                        break;
                    case BufferConcatOp a when expanded && IsExpandedArrayOperation(a.ResultType):
                        LoadRaw(a.Left, 0); LoadRaw(a.Right, 2);
                        if (!IsStringArray(a.ResultType))
                            Line($"LI r4, {ExpandedElementTag(a.ResultType.ElementType!)}");
                        CompactCall(enableStringArrayIdentities ? 3694 : 3674); // Fresh parent, including self-concat.
                        break;
                    case LengthOp a:
                        if (expanded && IsStringArray(types[a.Buffer]))
                        { LoadRaw(a.Buffer, 0); CompactCall(enableStringArrayIdentities ? 3681 : 3665); Line("MOV r0, r2"); }
                        else if (expanded && IsIdentityArray(types[a.Buffer]))
                        {
                            LoadRaw(a.Buffer, 0);
                            Line($"LI r4, {ExpandedElementTag(types[a.Buffer].ElementType!)}");
                            CompactCall(3681); Line("MOV r0, r2");
                        }
                        else if (expanded) { LoadRaw(a.Buffer, 0); Line("LI r2, 0"); CompactCall(3648); Line("MOV r0, r3"); }
                        else if (nativeBuffer) { CompactBufferOperand(a.Buffer); CompactCall(1461); }
                        else { BufferHeader(a.Buffer); Line("LD r0, r0, 0"); }
                        if (a.ResultType.Width <= 27) Line($"CHK r0, {a.ResultType.Width}");
                        break;
                    case ReserveOp a:
                        LoadRaw(a.Buffer, 0); LoadRaw(a.Minimum, 2);
                        if (IsStringArray(types[a.Buffer]))
                        {
                            CompactCall(enableStringArrayIdentities ? 3686 : 3670); // Preserve the existing parent identity.
                            break;
                        }
                        var reserveElement = types[a.Buffer].ElementType!;
                        int reserveTag = ExpandedElementTag(reserveElement);
                        if (IsIdentityArray(types[a.Buffer]))
                        {
                            Line($"LI r4, {reserveTag}"); CompactCall(3686);
                        }
                        else { Line($"LI r3, {reserveTag}"); CompactCall(3651); }
                        break;
                    case PushManyOp a:
                        LoadRaw(a.Buffer, 0); LoadRaw(a.Source, 2);
                        Line($"LI r3, {a.Policy}");
                        if (IsStringArray(types[a.Buffer]))
                            CompactCall(enableStringArrayIdentities ? 3691 : 3676);
                        else if (IsIdentityArray(types[a.Buffer]))
                        {
                            Line($"LI r4, {ExpandedElementTag(types[a.Buffer].ElementType!)}");
                            CompactCall(3691);
                        }
                        else throw new NotSupportedException("Primitive-array bulk mutation requires array identities.");
                        break;
                    case PopManyOp a:
                        if (trackLength)
                        {
                            string allowed = Fresh();
                            LoadRaw(a.Count, 0); Line($"BRZ r0, {allowed}");
                            Line($"LDSP r0, {lengthFlags[a.Buffer]}");
                            Line("BRP r0, buffer_index_error");
                            Line(allowed + ":");
                        }
                        LoadRaw(a.Buffer, 0); LoadRaw(a.Count, 2);
                        if (IsStringArray(types[a.Buffer]))
                            CompactCall(enableStringArrayIdentities ? 3692 : 3677);
                        else if (IsIdentityArray(types[a.Buffer]))
                        {
                            Line($"LI r4, {ExpandedElementTag(types[a.Buffer].ElementType!)}");
                            CompactCall(3692);
                        }
                        else throw new NotSupportedException("Primitive-array bulk mutation requires array identities.");
                        Line("MOV r0, r3");
                        break;
                    case PushAdaptiveOp a:
                        LoadRaw(a.Buffer, 0); LoadRaw(a.Value, 2);
                        if (IsStringArray(types[a.Buffer])) CompactCall(enableStringArrayIdentities ? 3687 : 3671);
                        else if (IsIdentityArray(types[a.Buffer]))
                        {
                            if (types[a.Value].IsComplex) Line($"LDSP r6, {slots[a.Value] + 1}");
                            Line($"LI r4, {ExpandedElementTag(types[a.Buffer].ElementType!)}");
                            CompactCall(3687);
                        }
                        else { Line($"LI r3, {ExpandedElementTag(types[a.Buffer].ElementType!)}"); CompactCall(3653); }
                        break;
                    case PushInPlaceOp a:
                        if (IsStringArray(types[a.Buffer]))
                        {
                            LoadRaw(a.Buffer, 0); LoadRaw(a.Value, 2);
                            CompactCall(enableStringArrayIdentities ? 3684 : 3668); // Borrow child; guest retains the new edge.
                            break;
                        }
                        if (IsIdentityArray(types[a.Buffer]))
                        {
                            LoadRaw(a.Buffer, 0); LoadRaw(a.Value, 2);
                            if (types[a.Value].IsComplex) Line($"LDSP r6, {slots[a.Value] + 1}");
                            Line($"LI r4, {ExpandedElementTag(types[a.Buffer].ElementType!)}");
                            CompactCall(3684);
                            break;
                        }
                        ExpandedBufferLength(a.Buffer);
                        Line("MOV r4, r3");
                        Line("LI r2, 1"); CompactCall(3648);
                        Line("CMP r2, r4, r3");
                        Line("BRZ r2, buffer_index_error"); Line("BRP r2, buffer_index_error");
                        // A first write can exhaust physical frames. Publish length only after it succeeds.
                        Line("ADDI r2, r4, 3"); LoadRaw(a.Value, 3);
                        if (types[a.Value].IsFloat)
                        {
                            Line("MOV r6, r4"); // Encoding uses r4 as scratch.
                            EncodeExpandedFloatCell(types[a.Value]);
                            Line("MOV r4, r6");
                        }
                        else if (types[a.Value] == TirType.Char) CheckExpandedChar(3);
                        CompactCall(3649);
                        Line("ADDI r3, r4, 1"); Line("LI r2, 0"); CompactCall(3649);
                        break;
                    case PopOp a:
                        if (trackLength)
                        {
                            Line($"LDSP r0, {lengthFlags[a.Buffer]}");
                            Line("BRP r0, buffer_index_error");
                        }
                        if (IsStringArray(types[a.Buffer]))
                        {
                            // The removed slot transfers its existing owner to r3.
                            // Do not retain again when installing the result home.
                            LoadRaw(a.Buffer, 0); CompactCall(enableStringArrayIdentities ? 3685 : 3669); Line("MOV r0, r3");
                            break;
                        }
                        if (IsIdentityArray(types[a.Buffer]))
                        {
                            LoadRaw(a.Buffer, 0);
                            Line($"LI r4, {ExpandedElementTag(types[a.Buffer].ElementType!)}");
                            CompactCall(3685); Line("MOV r0, r3");
                            if (a.ResultType.IsComplex) Line("MOV r1, r6");
                            break;
                        }
                        ExpandedBufferLength(a.Buffer);
                        Line("BRZ r3, buffer_index_error");
                        Line("ADDI r4, r3, -1"); Line("ADDI r2, r4, 3"); CompactCall(3648);
                        // Decode or validate before publishing the shorter length, so
                        // malformed typed words cannot partially pop the array.
                        if (a.ResultType.IsFloat) DecodeExpandedFloatCell(a.ResultType, 3);
                        else if (a.ResultType == TirType.Char) CheckExpandedChar(3);
                        // Preserve the popped scalar while updating only the length header.
                        Line("MOV r6, r3"); Line("MOV r3, r4"); Line("LI r2, 0"); CompactCall(3649);
                        Line("MOV r0, r6");
                        break;
                    case LoadOp a:
                        if (expanded && IsStringArray(types[a.Buffer]))
                        {
                            // HSALOAD already retains the child for this result.
                            LoadRaw(a.Buffer, 0); LoadRaw(a.Index, 2);
                            CompactCall(enableStringArrayIdentities ? 3682 : 3666); Line("MOV r0, r3");
                        }
                        else if (expanded && IsIdentityArray(types[a.Buffer]))
                        {
                            LoadRaw(a.Buffer, 0); LoadRaw(a.Index, 2);
                            Line($"LI r4, {ExpandedElementTag(types[a.Buffer].ElementType!)}");
                            CompactCall(3682); Line("MOV r0, r3");
                            if (a.ResultType.IsComplex) Line("MOV r1, r6");
                        }
                        else if (expanded)
                        {
                            ExpandedBufferAddress(a.Buffer, a.Index); CompactCall(3648); Line("MOV r0, r3");
                            if (a.ResultType.IsFloat) DecodeExpandedFloatCell(a.ResultType);
                            else if (a.ResultType == TirType.Char) CheckExpandedChar(0);
                        }
                        else if (nativeBuffer) { CompactBufferOperand(a.Buffer); LoadRaw(a.Index, 4); CompactCall(1462); }
                        else { BufferAddress(a.Buffer, a.Index); Line("LD r0, r0, 0"); }
                        break;
                    case StoreOp a:
                        if (expanded && IsStringArray(types[a.Buffer]))
                        {
                            // Borrow both existing homes; HSASTORE establishes
                            // the separate child edge, including self-store.
                            LoadRaw(a.Buffer, 0); LoadRaw(a.Index, 2); LoadRaw(a.Value, 3);
                            CompactCall(enableStringArrayIdentities ? 3683 : 3667);
                        }
                        else if (expanded && IsIdentityArray(types[a.Buffer]))
                        {
                            LoadRaw(a.Buffer, 0); LoadRaw(a.Index, 2); LoadRaw(a.Value, 3);
                            if (types[a.Value].IsComplex) Line($"LDSP r6, {slots[a.Value] + 1}");
                            Line($"LI r4, {ExpandedElementTag(types[a.Buffer].ElementType!)}");
                            CompactCall(3683);
                        }
                        else if (expanded)
                        {
                            ExpandedBufferAddress(a.Buffer, a.Index); LoadRaw(a.Value, 3);
                            if (types[a.Value].IsFloat) EncodeExpandedFloatCell(types[a.Value]);
                            else if (types[a.Value] == TirType.Char) CheckExpandedChar(3);
                            CompactCall(3649);
                        }
                        else if (nativeBuffer) { CompactBufferOperand(a.Buffer); LoadRaw(a.Index, 4); LoadRaw(a.Value, 1); CompactCall(1463); }
                        else { BufferAddress(a.Buffer, a.Index); Load(a.Value, 1); Line("ST r1, r0, 0"); }
                        break;
                    case PrintOp a:
                        var printType = types[a.Value];
                        if (nativeText && printType == TirType.String)
                        { LoadRaw(a.Value, 0); CompactCall(733); break; }
                        if (nativeBuffer && printType.Kind == "buf")
                        { CompactBufferOperand(a.Value); CompactCall(1464); break; }
                        Load(a.Value, 0);
                        if (printType == TirType.Char) Line("SYS 10");
                        else if (printType == TirType.String)
                        {
                            Line("MOV r3, r7"); Line("SYS 7");
                        }
                        else if (printType.Kind == "buf")
                        {
                            Line($"LI r2, {ElementTag(printType.ElementType!)}");
                            Line("MOV r3, r7"); Line("SYS 6");
                        }
                        else if (RangeFloat(printType)) { Line($"LI r5, {TernaryVmTypedEntry.WriteRangeSelector}"); Line("SYS 13"); }
                        else Line(printType.IsFloat ? "SYS 4" : printType.Kind == "bool" ? "SYS 5" : "SYS 2");
                        break;
                    case TextCompareOp a:
                        if (types[a.Left] == TirType.Char) Binary("CMP", a.Left, a.Right, null);
                        else if (expanded)
                        { LoadRaw(a.Left, 0); LoadRaw(a.Right, 2); CompactCall(3659); Line("MOV r0, r3"); }
                        else if (nativeText) { LoadRaw(a.Left, 0); LoadRaw(a.Right, 2); CompactCall(736); }
                        else { Load(a.Left, 0); Load(a.Right, 2); Line("MOV r3, r7"); Line("SYS 11"); }
                        break;
                    case TextSliceOp a:
                        if (expanded)
                        { LoadRaw(a.Operand, 0); LoadRaw(a.Start, 2); LoadRaw(a.Count, 3); CompactCall(3661); break; }
                        if (nativeText)
                        { LoadRaw(a.Operand, 0); Load(a.Start, 2); Load(a.Count, 4); CompactCall(738); break; }
                        Load(a.Operand, 0); Load(a.Start, 2); Load(a.Count, 4);
                        Line("MOV r3, r7"); Line("LI r5, 730"); Line("SYS 13"); Line("MOV r7, r3"); break;
                    case TextFormatOp a:
                    {
                        var type = types[a.Operand];
                        if (!compact || type != TirType.String || !owned) Load(a.Operand, 0);
                        if (type == TirType.String)
                        {
                            if (owned) LoadReference(a.Operand);
                            break;
                        }
                        if (type.Kind == "buf") throw new NotSupportedException("Ternary VM buffer interpolation is not supported yet.");
                        int tag = type == TirType.Char ? 3 : ElementTag(type);
                        Line($"LI r2, {tag}");
                        if (nativeText) { CompactCall(a.Exact ? 740 : 739); break; }
                        Line("MOV r3, r7"); Line($"LI r5, {(a.Exact ? 732 : 731)}");
                        Line("SYS 13"); Line("MOV r7, r3"); break;
                    }
                    case TextCopyOp a:
                        LoadRaw(a.Operand, 0); CompactCall(3662); break;
                    case TextConcatOp a:
                        if (expanded)
                        { LoadRaw(a.Left, 0); LoadRaw(a.Right, 2); CompactCall(3660); break; }
                        if (nativeText)
                        { LoadRaw(a.Left, 0); LoadRaw(a.Right, 2); CompactCall(737); break; }
                        Load(a.Left, 0); Load(a.Right, 2); Line("MOV r3, r7"); Line("SYS 12");
                        Line("MOV r7, r3"); break;
                    case TextConstOp a when a.Value.Type == TirType.Char:
                        Line($"LI r0, {char.ConvertToUtf32(a.Value.Text!, 0)}"); break;
                    case TextCountOp a:
                        if (expanded) { LoadRaw(a.Operand, 0); CompactCall(3657); Line("MOV r0, r3"); }
                        else if (nativeText) { LoadRaw(a.Operand, 0); CompactCall(734); }
                        else { Load(a.Operand, 0); Line("MOV r3, r7"); Line("SYS 8"); }
                        if (a.ResultType.Width <= 27) Line($"CHK r0, {a.ResultType.Width}");
                        break;
                    case TextAtOp a:
                        if (expanded)
                        { LoadRaw(a.Operand, 0); LoadRaw(a.Index, 2); CompactCall(3658); Line("MOV r0, r3"); break; }
                        if (nativeText)
                        { LoadRaw(a.Operand, 0); Load(a.Index, 2); CompactCall(735); break; }
                        Load(a.Operand, 0); Load(a.Index, 2); Line("MOV r3, r7"); Line("SYS 9"); break;
                    case TextConstOp a when expanded:
                    {
                        var packed = expandedLiterals[a.Dest!];
                        int payloadWords = packed.Words.Length;
                        // Canonical empty text never allocates or needs cache staging.
                        if (payloadWords == 0) { Line("LI r0, 0"); break; }
                        string cached = Fresh();
                        LoadRaw(a.Dest!, 0);
                        // A live packed handle can have either signed polarity.
                        Line($"BRN r0, {cached}"); Line($"BRP r0, {cached}");
                        Line($"ADJSP -{payloadWords}");
                        for (int i = 0; i < payloadWords; i++)
                        {
                            long word = packed.Words[i];
                            // Fresh/reused active stack words are demand-zero.
                            if (word == 0) continue;
                            Line($"LI r4, {word.ToString(CultureInfo.InvariantCulture)}");
                            Line($"STSP r4, {i}");
                        }
                        Line($"LI r0, {packed.ScalarCount}");
                        Line($"LI r2, {packed.CodeUnitCount}");
                        Line("LI r3, 0"); CompactCall(3655);
                        // Restore the permanent frame before the common result
                        // store publishes the handle to its cache/home.
                        Line($"ADJSP {payloadWords}");
                        Line(cached + ":");
                        break;
                    }
                    case TextConstOp a:
                    {
                        var packed = Utf9TEncoding.Instance.Encode(a.Value.Text!);
                        int size = checked(3 + packed.Words.Length);
                        if (size > TernaryVmMachine.RamWordCount)
                            throw new NotSupportedException("UTF-9T literal exceeds VM RAM capacity.");
                        string cached = Fresh();
                        if (owned) LoadReference(a.Dest!); else Load(a.Dest!, 0);
                        Line($"BRP r0, {cached}");
                        if (managed)
                        {
                            Line($"LI r0, {size}"); Line("LI r5, 2191"); Line("SYS 13");
                            Line("MOV r4, r0"); Line("MOV r7, r3");
                        }
                        else
                        {
                            Line("SUB r2, r6, r7"); Line($"LI r1, {size}");
                            Line("CMP r2, r1, r2"); Line("BRP r2, buffer_memory_error");
                            Line("MOV r4, r7");
                        }
                        // Write the given encoded string-literal metadata or payload word at
                        // its preallocated address plus offset.
                        void WriteWord(long value, int offset)
                        {
                            Line($"LI r0, {value.ToString(CultureInfo.InvariantCulture)}");
                            Line($"ST r0, r4, {offset}");
                        }
                        WriteWord(packed.ScalarCount, 0);
                        WriteWord(packed.EncodingId, 1);
                        WriteWord(packed.CodeUnitCount, 2);
                        for (int i = 0; i < packed.Words.Length; i++) WriteWord(packed.Words[i], i + 3);
                        if (!managed) Line($"ADDI r7, r7, {size}");
                        Line("MOV r0, r4"); Line(cached + ":");
                        break;
                    }
                    case ConstOp a: Line($"LI r0, {a.Value.Number.ToString(CultureInfo.InvariantCulture)}"); break;
                    case FloatConstOp a:
                        FloatConstant(FloatRounder.Round(a.Value, a.ResultType.FloatFormat, a.Rounding)); break;
                    case FloatSpecialOp a:
                        FloatConstant(a.Kind switch
                        {
                            FloatKind.NaN => TernaryFloat.NaN(a.ResultType.FloatFormat),
                            FloatKind.PositiveInfinity => TernaryFloat.PositiveInfinity(a.ResultType.FloatFormat),
                            _ => TernaryFloat.NegativeInfinity(a.ResultType.FloatFormat)
                        }); break;
                    case ComplexOp a:
                    {
                        // Values in SSA homes are canonical F27 words, never
                        // protected-array zero sentinels. Pair operations use
                        // r0:r1 and r2:r3; r8 remains the TIR budget.
                        if (a.Operation == ComplexKind.Make)
                        {
                            LoadRaw(a.Left, 0);
                            LoadRaw(a.Right!, 1);
                        }
                        else if (a.Operation is ComplexKind.Real or ComplexKind.Imag)
                        {
                            Line($"LDSP r0, {slots[a.Left] + (a.Operation == ComplexKind.Imag ? 1 : 0)}");
                        }
                        else
                        {
                            LoadPair(a.Left, 0);
                            string suffix = FloatSuffix(types[a.Left].Component);
                            switch (a.Operation)
                            {
                                case ComplexKind.Add or ComplexKind.Sub or ComplexKind.Mul or ComplexKind.Div:
                                    LoadPair(a.Right!, 2);
                                    string mnemonic = a.Operation switch
                                    {
                                        ComplexKind.Add => "CADD", ComplexKind.Sub => "CSUB",
                                        ComplexKind.Mul => "CMUL", _ => "CDIV"
                                    };
                                    Line($"{mnemonic}{suffix} r0, r0, r2, {a.Rounding}");
                                    break;
                                case ComplexKind.Neg:
                                    Line($"CNEG{suffix} r0, r0"); break;
                                case ComplexKind.Conj:
                                    Line($"CCONJ{suffix} r0, r0"); break;
                                case ComplexKind.Abs2:
                                    Line($"CABS2{suffix} r0, r0, {a.Rounding}"); break;
                                case ComplexKind.Eq or ComplexKind.Ne:
                                    LoadPair(a.Right!, 2);
                                    Line($"CCMP{suffix} r0, r0, r2, {(a.Operation == ComplexKind.Eq ? "equal" : "notEqual")}");
                                    break;
                                default:
                                    throw new NotSupportedException($"Unsupported complex operation {a.Operation}.");
                            }
                        }
                        break;
                    }
                    case FloatBinaryOp a:
                        Load(a.Left, 0); Load(a.Right, 1);
                        string opcode = a.Operation switch
                        {
                            FloatBinaryKind.Add => "FADD", FloatBinaryKind.Subtract => "FSUB",
                            FloatBinaryKind.Multiply => "FMUL", _ => "FDIV"
                        };
                        Line($"{opcode}{FloatSuffix(a.ResultType)} r0, r0, r1, {a.Rounding}"); break;
                    case FloatCompareOp a:
                        Load(a.Left, 0); Load(a.Right, 1);
                        Line($"FCMP{FloatSuffix(types[a.Left])} r0, r0, r1, {a.Predicate}"); break;
                    case FloatClassOp a:
                        Load(a.Operand, 0); Line($"FCLASS{FloatSuffix(types[a.Operand])} r0, r0, {a.Class}"); break;
                    case FloatConvertOp a:
                        Load(a.Operand, 0);
                        if (a.Conversion == FloatConversion.FromInteger)
                            Line($"ITOF{FloatSuffix(a.ResultType)} r0, r0, {a.Rounding}");
                        else if (a.Conversion == FloatConversion.ToInteger)
                        {
                            Line($"FTOI{FloatSuffix(types[a.Operand])} r0, r0"); Line($"CHK r0, {a.ResultType.Width}");
                        }
                        else if (types[a.Operand] != a.ResultType)
                            Line($"FCVT{FloatSuffix(a.ResultType)} r0, r0, {a.Rounding}");
                        // Same-format conversions preserve their bits.
                        break;
                    case AddOp a: Binary("ADD", a.Left, a.Right, a.ResultType); break;
                    case SubOp a:
                        // The only wide subtraction admitted by this target has
                        // passed ValidateManagedLengthSubtractions; SUB and CHK
                        // therefore preserve its exact ti<40> mathematical value.
                        Binary("SUB", a.Left, a.Right, a.ResultType.Width == 40 ? TirType.Ti(27) : a.ResultType);
                        break;
                    case MulOp a: Binary("MUL", a.Left, a.Right, a.ResultType); break;
                    case DivOp a: Binary("DIV", a.Left, a.Right, a.ResultType); break;
                    case RemOp a: Binary("REM", a.Left, a.Right, a.ResultType); break;
                    case NegOp a:
                        Load(a.Operand, 0); Line("NEG r0, r0"); Line($"CHK r0, {a.ResultType.Width}"); break;
                    case ConvertOp a:
                        Load(a.Operand, 0);
                        if ((!expanded && !m1Buffer) || a.ResultType.Width <= 27) Line($"CHK r0, {a.ResultType.Width}");
                        break;
                    case Cmp3Op a: Binary("CMP", a.Left, a.Right, null); break;
                    case Select3Op a:
                        string negative = Fresh(), zero = Fresh(), done = Fresh();
                        Load(a.Condition, 0);
                        Line($"BRN r0, {negative}"); Line($"BRZ r0, {zero}");
                        // Load the selected scalar, reference or pair and propagate the
                        // associated length-state flag when present.
                        void LoadChoice(string name)
                        {
                            if (lengthFlags.TryGetValue(a.Dest!, out int choiceFlag))
                            {
                                Line($"LDSP r0, {lengthFlags[name]}");
                                Line($"STSP r0, {choiceFlag}");
                            }
                            if (types[name].IsComplex) LoadPair(name, 0);
                            else if (IsReference(name)) LoadReference(name); else Load(name, 0);
                        }
                        LoadChoice(a.Positive); Line($"BR {done}");
                        Line(negative + ":"); LoadChoice(a.Negative); Line($"BR {done}");
                        Line(zero + ":"); LoadChoice(a.Zero); Line(done + ":");
                        break;
                }
                if (instruction.Dest is { } dest)
                {
                    if (IsReference(dest))
                    {
                        if (!nativeBuffer && instruction is (AllocOp or BufferCopyOp)) Line($"LDSP r2, {scratch}");
                        var origin = ownership!.Values[dest].Origin;
                        bool packedResult = (nativeBuffer && instruction is (AllocOp or BufferCopyOp)) ||
                            (nativeBuffer && instruction is LoadOp loaded && loaded.ResultType == TirType.String) ||
                            (nativeText && (instruction is TextConcatOp or TextSliceOp ||
                            instruction is TextFormatOp format && types[format.Operand] != TirType.String));
                        if (origin is not (ReferenceOrigin.FreshAllocation or ReferenceOrigin.PinnedLiteral or ReferenceOrigin.ForwardedReference or ReferenceOrigin.Selection or ReferenceOrigin.LoadedReference))
                            throw new NotSupportedException($"Unsupported ownership origin {origin}.");
                        // Fresh monitor allocations already own one validated handle.
                        // A definitely empty home has no outgoing owner to release.
                        // Keep the conservative monitor path for borrowed/pinned
                        // results and for homes that might still hold an owner.
                        if (state is not null && !state.Contains(dest) && origin == ReferenceOrigin.FreshAllocation)
                        {
                            if (compact && !packedResult) CompactCall(2203);
                            Store(dest); if (!compact) Line($"STSP r2, {slots[dest] + 1}");
                        }
                        else ReplaceReference(dest, origin != ReferenceOrigin.FreshAllocation, packed: packedResult);
                        state?.Add(dest);
                    }
                    else if (OwnsManagedRoot(dest) && instruction is not TextConstOp)
                    {
                        // Construction, managed load and transferred pop return
                        // an owner. Select3 borrows, so retain before replacement.
                        bool supportedOrigin = IsStringArray(types[dest]) || IsIdentityArray(types[dest])
                            ? instruction is AllocOp or CapacityAllocOp or BufferCopyOp or BufferSnapshotOp or BufferDeepCopyOp or BufferSliceOp or BufferConcatOp or PopManyOp or Select3Op
                            : instruction is TextConcatOp or TextSliceOp or TextCopyOp or Select3Op or LoadOp or PopOp;
                        if (!supportedOrigin)
                            throw new NotSupportedException("Unsupported expanded managed ownership origin.");
                        InstallManagedRoot(dest, borrowed: instruction is Select3Op);
                    }
                    // A literal miss already owns the result; a cache hit
                    // keeps that same root. Neither needs a count adjustment.
                    else if (types[dest].IsComplex) StorePair(dest);
                    else Store(dest);
                }
                if (managedLifetimes is not null)
                    ClearLastManagedUses(InstructionClears(managedLifetimes.Blocks[name].Instructions[instructionIndex]));
                if (early)
                {
                    var point = ownership!.Blocks[name].Instructions[instructionIndex];
                    // The result owner has been installed before any operand
                    // owner is dropped, including forwarded or selected aliases.
                    ClearEarly(InstructionClears(point), state);
                }
                if (releases is not null)
                {
                    // Results are already stored; heap calls may clobber registers.
                    foreach (var release in releases[(name, instructionIndex)].OrderBy(a => a.DefinitionIndex))
                    {
                        LoadRaw(release.Allocation, 0); CompactCall(3647);
                    }
                }
                if (plan is not null && plan.Releases.TryGetValue(instructionIndex, out var finished))
                    foreach (var home in finished) TransferLocal(home, false);
                instructionIndex++;
            }
            Step();
            if (m1Buffer && !localM1)
            {
                var allocation = block.Instructions.OfType<AllocOp>().Single();
                string done = Fresh();
                LoadRaw(allocation.Dest!, 0); Line($"BRZ r0, {done}");
                if (m1Owners!.Count == 2) { MoveM1Owner(6, 0); CompactCall(4380); }
                MoveM1Owner(7, 0); CompactCall(4380);
                Line(done + ":");
            }
            switch (block.Terminator)
            {
                case Return a:
                    if (types[a.Value].IsComplex) LoadPair(a.Value, 0); else Load(a.Value, 0);
                    Line("BR finish"); break;
                case ReturnVoid: Line("LI r0, 0"); Line("BR finish"); break;
                case Branch a: Edge(a.Target, early ? ownership!.Blocks[name].Edges[0] : null, state,
                    managedLifetimes?.Blocks[name].Edges[0]); break;
                case Switch3 a:
                    string negative = Fresh(), zero = Fresh();
                    Load(a.Condition, 0);
                    Line($"BRN r0, {negative}"); Line($"BRZ r0, {zero}");
                    Edge(a.Greater, early ? ownership!.Blocks[name].Edges[2] : null, state,
                        managedLifetimes?.Blocks[name].Edges[2]);
                    Line(negative + ":"); Edge(a.Less, early ? ownership!.Blocks[name].Edges[0] : null, state,
                        managedLifetimes?.Blocks[name].Edges[0]);
                    Line(zero + ":"); Edge(a.Equal, early ? ownership!.Blocks[name].Edges[1] : null, state,
                        managedLifetimes?.Blocks[name].Edges[1]); break;
            }
        }
        Line("finish:");
        if (hasManagedRoots)
        {
            // Preserve both result words across HREF (which overwrites r1).
            Line($"STSP r0, {scratch}");
            if (program.ReturnType.IsComplex) Line($"STSP r1, {scratch + 1}");
            foreach (string name in slots.Keys.Where(OwnsManagedRoot).OrderBy(n => slots[n]))
                ClearManagedRoot(name);
            Line($"LDSP r0, {scratch}");
            if (program.ReturnType.IsComplex) Line($"LDSP r1, {scratch + 1}");
        }
        if (owned)
        {
            // All VM return types currently supported are scalar. Preserve r0
            // while dropping the remaining slot owners at normal function exit.
            Line($"STSP r0, {scratch}");
            foreach (string name in slots.Keys.Where(n => IsReference(n) && (!optimize || occupiedExit.Contains(n)))
                .DistinctBy(n => slots[n]))
            {
                Line("LI r0, 0"); if (!compact) Line("LI r2, 0"); ReplaceReference(name, borrowed: false, packed: compact);
            }
            Line($"LDSP r0, {scratch}");
        }
        if (frame != 0) Line($"ADJSP {frame}");
        Line("HALT");
        if (monitorEntry || typedEntry)
        {
            foreach (var (label, status) in new[] { ("entry_parse", RegisterEntryAbi.ArgumentParseStatus),
                ("entry_count", RegisterEntryAbi.ArgumentCountStatus), ("entry_range", RegisterEntryAbi.ArgumentRangeStatus) })
            {
                Line(label + ":");
                if (typedEntry) ClearEarly(validated.EntryParameters.Select(p => p.Name), null);
                if (frame != 0) Line($"ADJSP {frame}");
                Line($"LI r0, {status}"); Line("SYS 3");
            }
        }
        if (typedEntry)
        {
            Line("entry_limit:");
            ClearEarly(validated.EntryParameters.Select(p => p.Name), null);
            if (frame != 0) Line($"ADJSP {frame}");
            Line("LI r0, 17"); Line("SYS 3");
        }
        if (usesBuffers)
        {
            Line("buffer_size_error:"); Line("TRAP 10");
            Line("buffer_memory_error:"); Line("TRAP 11");
            Line("buffer_index_error:"); Line("TRAP 12");
        }
        string assembly = text.ToString();
        TernaryVmImage image;
        try
        {
            image = new TernaryVmAssembler().Assemble(assembly, imageVersion);
            if (usesBuffers && !managed && !expanded && !m1Buffer)
            {
                // RAM addresses <=4096 always fit a single LI; relocation cannot change code size.
                assembly = assembly.Replace("LI r7, 0 ; heap-start relocation",
                    $"LI r7, {image.Words.Count} ; heap start", StringComparison.Ordinal);
                image = new TernaryVmAssembler().Assemble(assembly, imageVersion);
            }
        }
        catch (FormatException e) { throw new NotSupportedException(expanded ? $"{expandedProfile} image cannot be encoded." : "VM image cannot be encoded within the 4096-word envelope.", e); }
        if (!expanded && image.Words.Count + frame > TernaryVmMachine.RamWordCount)
            throw new NotSupportedException("VM code and spill frame exceed 4096 RAM words.");
        if (program.ReturnType.IsComplex)
            image = new TernaryVmImage(image.Words, image.EntryPoint, image.Version,
                program.ReturnType == TirType.Complex ? TernaryVmResultFormat.Complex : TernaryVmResultFormat.ComplexP);
        else if (program.ReturnType.IsFloat)
            image = new TernaryVmImage(image.Words, image.EntryPoint, image.Version, RangeFloat(program.ReturnType) ? TernaryVmResultFormat.F27Range : TernaryVmResultFormat.F27);
        return new(assembly, image, (int)peakStack);
    }
}
