using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;

namespace Triad.Tir;

/// <summary>Direct TIR control-flow lowering to C# for NativeAOT, with exact numeric runtime helpers.</summary>
public static class NativeAotBackend
{
    /// <summary>
    /// Determine whether the program uses features routed to NativeAOT rather than the
    /// bounded C11 emitter.
    /// </summary>
    /// <param name="validated">Validated TIR module to inspect.</param>
    /// <returns>True if the module requires features implemented only by the NativeAOT route.</returns>
    public static bool RequiresNativeAot(ValidatedProgram validated)=>UsesFloats(validated)||validated.UsesComplex||UsesText(validated)||validated.Program.Blocks.Values.Any(b=>b.Instructions.Any(i=>i is BufferCopyOp or BufferSnapshotOp or BufferDeepCopyOp or BufferConcatOp or BufferSliceOp or PrintOp));
    /// <summary>
    /// Inspect result, parameter and instruction types and text operations for text-dependent
    /// code.
    /// </summary>
    /// <param name="validated">Validated TIR module to inspect for text types or operations.</param>
    /// <returns>True if text support is required.</returns>
    private static bool UsesText(ValidatedProgram validated)
    {
        // Recognize a text scalar or a buffer with a text element type.
        static bool TextType(TirType t)=>t.IsText||t.ElementType is {IsText:true};
        var p=validated.Program;
        return TextType(p.ReturnType)||p.Blocks.Values.Any(b=>b.Parameters.Any(p=>TextType(p.Type))||b.Instructions.Any(i=>i switch
        {TextCopyOp or TextSliceOp or TextConstOp or TextConcatOp or TextFormatOp or TextCountOp or TextAtOp or TextCompareOp=>true,AllocOp a=>TextType(a.ResultType),LoadOp a=>TextType(a.ResultType),Select3Op a=>TextType(a.ResultType),_=>false}));
    }
    /// <summary>
    /// Determine whether program operands, results or operations require floating-point
    /// runtime support.
    /// </summary>
    /// <param name="validated">Validated TIR module to inspect for floating-point types or instructions.</param>
    /// <returns>True if floating-point support is required.</returns>
    public static bool UsesFloats(ValidatedProgram validated)
    {
        ArgumentNullException.ThrowIfNull(validated);
        var p=validated.Program;
        // Recognize a float scalar or a buffer whose elements are floats.
        static bool FloatType(TirType t)=>t.IsFloat||t.ElementType is { IsFloat:true };
        return FloatType(p.ReturnType)||p.Blocks.Values.Any(b=>b.Parameters.Any(p=>FloatType(p.Type))||b.Instructions.Any(i=>i switch
        {
            FloatConstOp or FloatSpecialOp or FloatBinaryOp or FloatCompareOp or FloatClassOp or FloatConvertOp=>true,
            AllocOp a=>FloatType(a.ResultType),LoadOp a=>FloatType(a.ResultType),Select3Op a=>FloatType(a.ResultType),_=>false
        }));
    }
    /// <summary>
    /// Generate a standalone C# program using the validated TIR runtime semantics and
    /// optional typed entry.
    /// </summary>
    /// <param name="validated">Validated TIR module to lower.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions.</param>
    /// <param name="maxCells">Maximum allocated buffer cells.</param>
    /// <param name="maxAllocations">Maximum buffer allocations.</param>
    /// <param name="withEntry">True to generate typed input handling.</param>
    /// <returns>Complete C# source for the native executable.</returns>
    public static string EmitCSharp(ValidatedProgram validated,int maxInstructions=100_000,long maxCells=1_000_000,long maxAllocations=10_000,bool withEntry=false)
    {
        ArgumentNullException.ThrowIfNull(validated);
        if(!withEntry)validated.RequireParameterlessEntry("NativeAOT",allowComplex:true);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxInstructions);
        ArgumentOutOfRangeException.ThrowIfNegative(maxCells);
        ArgumentOutOfRangeException.ThrowIfNegative(maxAllocations);
        return new Emitter(validated.Program,maxInstructions,maxCells,maxAllocations,withEntry).Emit();
    }
    // Export everything needed to compile independently of the repository. Runtime
    // sources are embedded at build time, so installed CLI binaries also work.
    /// <summary>
    /// Write an isolated NativeAOT project with generated entry code and embedded runtime
    /// sources.
    /// </summary>
    /// <param name="program">Validated TIR module.</param>
    /// <param name="directory">Directory for the generated source and project files.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions.</param>
    /// <param name="maxCells">Maximum allocated buffer cells.</param>
    /// <param name="maxAllocations">Maximum buffer allocations.</param>
    /// <param name="withEntry">True to generate typed input handling.</param>
    public static void WriteProject(ValidatedProgram program,string directory,int maxInstructions=100_000,long maxCells=1_000_000,long maxAllocations=10_000,bool withEntry=false)
    {
        string source=EmitCSharp(program,maxInstructions,maxCells,maxAllocations,withEntry);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory,"Program.cs"),source);
        var assembly=typeof(NativeAotBackend).Assembly;
        foreach(string resource in assembly.GetManifestResourceNames())
        {
            string? prefix=resource.StartsWith("Triad.NativeRuntime.",StringComparison.Ordinal) ? "Triad.NativeRuntime." :
                withEntry && resource.StartsWith("Triad.NativeEntryRuntime.",StringComparison.Ordinal) ? "Triad.NativeEntryRuntime." : null;
            if(prefix is null)continue;
            using var stream=assembly.GetManifestResourceStream(resource)!;
            using var reader=new StreamReader(stream);
            File.WriteAllText(Path.Combine(directory,resource[prefix.Length..]),reader.ReadToEnd());
        }
        // Explicit imports isolate generated projects from a destination's Directory.Build.*.
        var project=new XElement("Project",
            new XElement("PropertyGroup",new XElement("ImportDirectoryBuildProps","false"),new XElement("ImportDirectoryBuildTargets","false")),
            new XElement("Import",new XAttribute("Project","Sdk.props"),new XAttribute("Sdk","Microsoft.NET.Sdk")),
            new XElement("PropertyGroup",
                new XElement("OutputType","Exe"),new XElement("TargetFramework","net10.0"),
                new XElement("AssemblyName","triad-native"),new XElement("ImplicitUsings","enable"),new XElement("Nullable","enable"),
                new XElement("CheckForOverflowUnderflow","true"),new XElement("PublishAot","true"),
                new XElement("RuntimeIdentifier","osx-arm64"),new XElement("InvariantGlobalization","true"),
                new XElement("UseSharedCompilation","false"),new XElement("NuGetAudit","false")),
            new XElement("Import",new XAttribute("Project","Sdk.targets"),new XAttribute("Sdk","Microsoft.NET.Sdk")));
        new XDocument(project).Save(Path.Combine(directory,"Native.csproj"));
    }
    /// <summary>
    /// Publish generated C# as a native ARM64 executable on a supported Apple Silicon host.
    /// </summary>
    /// <param name="program">Validated TIR module to build.</param>
    /// <param name="output">Destination executable path.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions.</param>
    /// <param name="maxCells">Maximum allocated buffer cells.</param>
    /// <param name="maxAllocations">Maximum buffer allocations.</param>
    /// <param name="withEntry">True to generate typed input handling.</param>
    public static void Build(ValidatedProgram program,string output,int maxInstructions=100_000,long maxCells=1_000_000,long maxAllocations=10_000,bool withEntry=false)
    {
        ArgumentNullException.ThrowIfNull(program);
        if(!withEntry)program.RequireParameterlessEntry("NativeAOT",allowComplex:true);
        if(!OperatingSystem.IsMacOS()||RuntimeInformation.ProcessArchitecture!=global::System.Runtime.InteropServices.Architecture.Arm64)
            throw new NotSupportedException("NativeAOT builds require an ARM64 .NET 10 SDK on macOS and Xcode Command Line Tools.");
        output=Path.GetFullPath(output);
        string parent=Path.GetDirectoryName(output)!;
        if(!Directory.Exists(parent))throw new DirectoryNotFoundException(parent);
        string directory=Path.Combine(parent,"triad-aot-"+Guid.NewGuid().ToString("N"));
        try
        {
            WriteProject(program,directory,maxInstructions,maxCells,maxAllocations,withEntry);
            // The running runtime locates its corresponding dotnet host, not a guessed PATH entry.
            string host=Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(),"..","..","..","dotnet"));
            var info=new ProcessStartInfo(host){RedirectStandardError=true,RedirectStandardOutput=true,UseShellExecute=false,WorkingDirectory=directory};
            foreach(string arg in new[]{"publish","Native.csproj","-c","Release","-m:1","--disable-build-servers","-o",Path.Combine(directory,"publish")})info.ArgumentList.Add(arg);
            using var process=Process.Start(info)??throw new IOException("Could not start .NET NativeAOT compiler.");
            var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(300_000)){process.Kill(true);process.WaitForExit();throw new IOException("NativeAOT compilation timed out after 300 seconds.");}
            string diagnostics=stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult();
            if(process.ExitCode!=0)throw new IOException($"NativeAOT compilation failed ({process.ExitCode}). A .NET 10 SDK, its NativeAOT packages, and Apple Command Line Tools are required.\n{diagnostics.Trim()}");
            File.Move(Path.Combine(directory,"publish","triad-native"),output,true);
        }
        finally {if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    /// <summary>
    /// Lowers validated TIR into C# with per-value representations, block labels and explicit
    /// runtime budget checks.
    /// </summary>
    /// <param name="program">TIR module to emit.</param>
    /// <param name="budget">Maximum executed TIR instructions.</param>
    /// <param name="maxCells">Maximum allocated buffer cells.</param>
    /// <param name="maxAllocations">Maximum buffer allocations.</param>
    /// <param name="withEntry">Whether typed entry handling is enabled.</param>
    private sealed class Emitter(TirProgram program,int budget,long maxCells,long maxAllocations,bool withEntry)
    {
        private readonly Dictionary<string,string> values=new(StringComparer.Ordinal);
        private readonly Dictionary<string,string> blocks=new(StringComparer.Ordinal);
        private readonly StringBuilder text=new();
        private int serial;
        /// <summary>
        /// Append one line to the generated C# source.
        /// </summary>
        /// <param name="s">C# source line to append.</param>
        private void Line(string s)=>text.AppendLine(s);
        /// <summary>
        /// Resolve an SSA name to its generated local.
        /// </summary>
        /// <param name="name">SSA value name.</param>
        /// <returns>Generated C# local identifier.</returns>
        private string V(string name)=>values[name];
        /// <summary>
        /// Generate an expression for a scalar's numerical value, widening a specialized
        /// native local as needed.
        /// </summary>
        /// <param name="name">SSA scalar name.</param>
        /// <returns>C# expression yielding the numeric value as a BigInteger.</returns>
        private string N(string name)=>Native(name) ? $"((BigInteger){V(name)})" : V(name)+".Number";
        private readonly HashSet<string> inlineValues = new(StringComparer.Ordinal);
        /// <summary>
        /// Generate an expression yielding the TIR scalar object from a native, inline or
        /// boxed representation.
        /// </summary>
        /// <param name="name">SSA scalar name.</param>
        /// <returns>C# expression yielding its typed scalar value, boxing a specialized native local if necessary.</returns>
        private string S(string name)=>Native(name) ? Create(nativeTypes[name],V(name)) : inlineValues.Contains(name) ? V(name) : V(name)+".Scalar";

        // Keep buffers as handles. A large method uses the original representation
        // to avoid unbounded growth in stack space for value-type locals.
        /// <summary>
        /// Select bounded eligible SSA scalar locals for inline representation and native
        /// integer specialization while retaining buffer handles.
        /// </summary>
        private void SelectValueLocals()
        {
            if (values.Count > 256) return;
            foreach (var block in program.Blocks.Values)
            {
                foreach (var parameter in block.Parameters)
                    if (parameter.Type.Kind != "buf") inlineValues.Add(parameter.Name);
                foreach (var op in block.Instructions)
                {
                    if (op.Dest is null || op is AllocOp or CapacityAllocOp or BufferCopyOp or BufferSnapshotOp or BufferDeepCopyOp or BufferConcatOp or BufferSliceOp or PopManyOp)
                        continue;
                    if (op is Select3Op selection && selection.ResultType.Kind == "buf") continue;
                    inlineValues.Add(op.Dest);
                }
            }
        }
        // R2: use a homogeneous native scalar representation only for a verified
        // subset of integer programs. Unsupported programs retain OPT1D lowering.
        private readonly Dictionary<string,TirType> nativeTypes = new(StringComparer.Ordinal);
        /// <summary>
        /// Test whether the named value is assigned a specialized native integer local.
        /// </summary>
        /// <param name="name">SSA value name.</param>
        /// <returns>True if the name has a specialized native integer representation.</returns>
        private bool Native(string name)=>nativeTypes.ContainsKey(name);
        /// <summary>
        /// Identify scalar types whose full semantic range fits the native-local
        /// specialization.
        /// </summary>
        /// <param name="t">TIR scalar type.</param>
        /// <returns>True for bool, trit or a signed integer of at most 27 trits.</returns>
        private static bool Eligible(TirType t)=>t.Kind is "bool" or "trit" || (t.Kind=="ti" && t.Width<=27);
        /// <summary>
        /// Select compatible native scalar locals without changing the representation
        /// required by their consumers.
        /// </summary>
        private void SelectNativeLocals()
        {
            if (values.Count>256) return;
            var types=new Dictionary<string,TirType>(StringComparer.Ordinal);
            foreach(var block in program.Blocks.Values)
            {
                foreach(var p in block.Parameters)
                {
                    if(p.Type.Kind=="buf") continue;
                    if(!Eligible(p.Type)) return;
                    types.Add(p.Name,p.Type);
                }
                foreach(var op in block.Instructions)
                {
                    if(op is PrintOp or StoreOp or AllocOp or CapacityAllocOp or BufferCopyOp or BufferSnapshotOp or BufferDeepCopyOp or BufferConcatOp or BufferSliceOp) continue;
                    if(op is Select3Op sel && sel.ResultType.Kind=="buf") continue;
                    TirType? t=op switch {
                        ConstOp a=>a.Value.Type, AddOp a=>a.ResultType, SubOp a=>a.ResultType,
                        MulOp a=>a.ResultType, DivOp a=>a.ResultType, RemOp a=>a.ResultType,
                        NegOp a=>a.ResultType, ConvertOp a=>a.ResultType, Cmp3Op=>TirType.Trit,
                        Select3Op a=>a.ResultType, AbsOp a=>a.ResultType, MinOp a=>a.ResultType,
                        MaxOp a=>a.ResultType, LoadOp a=>a.ResultType, LengthOp a=>a.ResultType,
                        _=>null
                    };
                    if(t is null || !Eligible(t)) return;
                    types.Add(op.Dest!,t);
                }
            }
            foreach(var pair in types) nativeTypes.Add(pair.Key,pair.Value);
        }
        /// <summary>
        /// Format an invariant culture C# long literal.
        /// </summary>
        /// <param name="n">Integer representable as a signed long.</param>
        /// <returns>Invariant decimal C# long literal.</returns>
        private static string LongLiteral(BigInteger n)=>n.ToString(CultureInfo.InvariantCulture)+"L";
        /// <summary>
        /// Generate a native checked-result helper call with the exact TIR type bounds and
        /// diagnostic type name.
        /// </summary>
        /// <param name="t">TIR type defining checked bounds.</param>
        /// <param name="expression">C# expression to range-check.</param>
        /// <param name="wide">True for the wider intermediate helper.</param>
        /// <returns>C# expression invoking the selected checked helper.</returns>
        private string Bound(TirType t,string expression,bool wide=false)=>
            $"{(wide?"NativeWide":"NativeChecked")}({expression}, {LongLiteral(t.MinValue)}, {LongLiteral(t.MaxValue)}, \"{t}\")";
        /// <summary>
        /// Produce a specialized integer expression for an eligible operation, including
        /// checked bounds where required.
        /// </summary>
        /// <param name="op">Instruction selected for native integer specialization.</param>
        /// <returns>C# expression implementing its checked result.</returns>
        private string NativeInstruction(TirInstruction op)=>op switch
        {
            ConstOp a=>LongLiteral(a.Value.Number),
            AddOp a=>Bound(a.ResultType,$"{V(a.Left)} + {V(a.Right)}"),
            SubOp a=>Bound(a.ResultType,$"{V(a.Left)} - {V(a.Right)}"),
            MulOp a=>Bound(a.ResultType,$"(Int128){V(a.Left)} * {V(a.Right)}",true),
            DivOp a=>Bound(a.ResultType,$"{V(a.Left)} / {V(a.Right)}"),
            RemOp a=>Bound(a.ResultType,$"{V(a.Left)} % {V(a.Right)}"),
            NegOp a=>Bound(a.ResultType,$"-{V(a.Operand)}"),
            ConvertOp a=>Bound(a.ResultType,V(a.Operand)),
            Cmp3Op a=>$"{V(a.Left)}.CompareTo({V(a.Right)})",
            Select3Op a=>$"({V(a.Condition)} < 0 ? {V(a.Negative)} : ({V(a.Condition)} == 0 ? {V(a.Zero)} : {V(a.Positive)}))",
            AbsOp a=>Bound(a.ResultType,$"Math.Abs({V(a.Operand)})"),
            MinOp a=>Bound(a.ResultType,$"Math.Min({V(a.Left)}, {V(a.Right)})"),
            MaxOp a=>Bound(a.ResultType,$"Math.Max({V(a.Left)}, {V(a.Right)})"),
            LoadOp or LengthOp=>$"(long)({Instruction(op)}).Number",
            _=>throw new NotSupportedException(op.GetType().Name)
        };
        /// <summary>
        /// Generate an expression extracting a floating-point value from its TIR scalar
        /// representation.
        /// </summary>
        /// <param name="name">SSA floating-point value name.</param>
        /// <returns>C# expression accessing its floating value.</returns>
        private string F(string name)=>S(name)+".Float!";
        /// <summary>
        /// Generate a BigInteger parsing expression for an arbitrary-width constant without
        /// culture-dependent formatting.
        /// </summary>
        /// <param name="n">Arbitrary-precision integer.</param>
        /// <returns>C# expression parsing its invariant decimal representation.</returns>
        private static string B(BigInteger n)=>$"BigInteger.Parse(\"{n.ToString(CultureInfo.InvariantCulture)}\", CultureInfo.InvariantCulture)";
        /// <summary>
        /// Generate a compact BigInteger literal when possible, preserving the full value for
        /// wide constants and the minimum host integer.
        /// </summary>
        /// <param name="n">Arbitrary-precision integer.</param>
        /// <returns>C# expression representing the integer without precision loss.</returns>
        private static string IntegerLiteral(BigInteger n)
        {
            if (n < long.MinValue || n > long.MaxValue) return B(n);
            if (n == long.MinValue) return "new BigInteger(long.MinValue)";
            return $"new BigInteger({n.ToString(CultureInfo.InvariantCulture)}L)";
        }
        /// <summary>
        /// Translate a TIR scalar type into a C# expression constructing its runtime type
        /// descriptor.
        /// </summary>
        /// <param name="t">TIR type to encode.</param>
        /// <returns>C# expression constructing or selecting that type.</returns>
        private static string T(TirType t)=>t.Kind switch {"complex"=>"TirType.Complex","complexp"=>"TirType.ComplexP","tf"=>$"TirType.Tf({t.Width},{t.ExponentWidth})","ti"=>$"TirType.Ti({t.Width})","char"=>"TirType.Char","string"=>"TirType.String","bool"=>"TirType.Bool","trit"=>"TirType.Trit","buf"=>$"TirType.Buffer({T(t.ElementType!)})",_=>throw new NotSupportedException(t.ToString())};
        /// <summary>
        /// Generate a TIR value constructor expression around the given typed scalar
        /// expression.
        /// </summary>
        /// <param name="t">TIR result type.</param>
        /// <param name="expression">C# expression providing the value.</param>
        /// <returns>C# expression constructing the typed TIR value.</returns>
        private static string Create(TirType t,string expression)=>$"TirValue.Create({T(t)}, {expression})";
        /// <summary>
        /// Emit the per-instruction execution-budget guard.
        /// </summary>
        private void Step()=>Line("if(remaining-- == 0) throw new ExecutionLimitExceededException(limit);");
        /// <summary>
        /// Capture all edge operands before assigning block parameters and transferring
        /// control.
        /// </summary>
        /// <param name="target">Target block and outgoing SSA arguments; capture them before assigning block locals.</param>
        private void Edge(BranchTarget target)
        {
            Line("{");var captures=new List<string>();
            foreach(string arg in target.Arguments){string name="edge"+serial++;captures.Add(name);Line($"var {name} = {V(arg)};");}
            var parameters=program.Blocks[target.Block].Parameters;
            for(int i=0;i<parameters.Count;i++)Line($"{V(parameters[i].Name)} = {captures[i]};");
            Line($"goto {blocks[target.Block]};");Line("}");
        }
        /// <summary>
        /// Translate an instruction to its C# runtime expression, preserving checked
        /// arithmetic, text, buffer and ownership semantics.
        /// </summary>
        /// <param name="op">TIR instruction to lower.</param>
        /// <returns>Generated C# expression implementing it through the selected runtime helpers.</returns>
        private string Instruction(TirInstruction op)=>op switch
        {
            BufferCopyOp a=>$"memory.Copy({V(a.Buffer)})",
            BufferSnapshotOp a=>$"memory.Copy({V(a.Buffer)})",
            BufferDeepCopyOp a=>$"memory.DeepCopy({V(a.Buffer)})",
            BufferConcatOp a=>$"memory.Concat({V(a.Left)}, {V(a.Right)})",
            BufferSliceOp a=>$"memory.Slice({V(a.Buffer)}, {N(a.Start)}, {N(a.Count)})",
            TextCopyOp a=>$"TextOperations.Copy({S(a.Operand)})",
            TextSliceOp a=>$"TextOperations.Slice({S(a.Operand)}, {N(a.Start)}, {N(a.Count)})",
            TextConcatOp a=>$"TextOperations.Concat({S(a.Left)}, {S(a.Right)})",
            TextFormatOp a=>$"TextOperations.Format({V(a.Operand)}, {(a.Exact?"true":"false")})",
            TextCountOp a=>$"TextOperations.Count({S(a.Operand)}, {T(a.ResultType)})",
            TextAtOp a=>$"TextOperations.At({S(a.Operand)}, {N(a.Index)})",
            TextCompareOp a=>$"TextOperations.Compare({S(a.Left)}, {S(a.Right)})",
            TextConstOp a=>$"TirValue.FromText({T(a.Value.Type)}, \"{System.Text.Json.JsonEncodedText.Encode(a.Value.Text!)}\")",
            ConstOp a=>Create(a.Value.Type,IntegerLiteral(a.Value.Number)),
            ComplexOp a=>$"ComplexExecution.Run(new(\"\", {T(a.ResultType)}, ComplexKind.{a.Operation}, \"\", {(a.Right is null?"null":"\"\"")}, TieMode.{a.Rounding}), {S(a.Left)}, {(a.Right is null?"default":S(a.Right))})",
            FloatConstOp a=>$"FloatExecution.Constant(new(\"\", {T(a.ResultType)}, new Rational({B(a.Value.Numerator)}, {B(a.Value.Denominator)}), TieMode.{a.Rounding}))",
            FloatSpecialOp a=>$"FloatExecution.Special(new(\"\", {T(a.ResultType)}, FloatKind.{a.Kind}))",
            FloatBinaryOp a=>$"FloatExecution.Binary(new(\"\", {T(a.ResultType)}, FloatBinaryKind.{a.Operation}, \"\", \"\", TieMode.{a.Rounding}), {F(a.Left)}, {F(a.Right)})",
            FloatCompareOp a=>$"FloatExecution.Compare(FloatPredicate.{a.Predicate}, {F(a.Left)}, {F(a.Right)})",
            FloatClassOp a=>$"FloatExecution.Classify(FloatClass.{a.Class}, {F(a.Operand)})",
            FloatConvertOp a=>$"FloatExecution.Convert(new(\"\", {T(a.ResultType)}, FloatConversion.{a.Conversion}, \"\", TieMode.{a.Rounding}), {S(a.Operand)})",
            AllocOp a=>$"memory.Allocate({T(a.ResultType)}, {N(a.Count)})",
            CapacityAllocOp a=>$"memory.Allocate({T(a.ResultType)}, {N(a.Length)}, {N(a.Capacity)}, {(a.FixedCapacity?"true":"false")}, {(a.FixedLength?"true":"false")})",
            CapacityOp a=>$"TirValue.Create({T(a.ResultType)}, {V(a.Buffer)}.Buffer!.Cells.Length)",
            LengthOp a=>$"MemoryState.Length({V(a.Buffer)}, {T(a.ResultType)})",
            LoadOp a=>$"MemoryState.Load({V(a.Buffer)}, {N(a.Index)})",
            PopOp a=>$"{V(a.Buffer)}.Buffer!.Pop()",
            PopManyOp a=>$"memory.PopMany({V(a.Buffer)}, {N(a.Count)})",
            AddOp a=>Create(a.ResultType,$"{N(a.Left)} + {N(a.Right)}"),
            SubOp a=>Create(a.ResultType,$"{N(a.Left)} - {N(a.Right)}"),
            MulOp a=>Create(a.ResultType,$"{N(a.Left)} * {N(a.Right)}"),
            DivOp a=>Create(a.ResultType,$"{N(a.Left)} / {N(a.Right)}"),
            RemOp a=>Create(a.ResultType,$"{N(a.Left)} % {N(a.Right)}"),
            NegOp a=>Create(a.ResultType,$"-{N(a.Operand)}"),
            ConvertOp a=>Create(a.ResultType,N(a.Operand)),
            EnumCheckOp a=>$"EnumRuntime.Check({S(a.Operand)}, {T(a.ResultType)}, new BigInteger[] {{ {string.Join(", ",a.AllowedValues.Select(B))} }})",
            Select3Op a=>$"({N(a.Condition)}.Sign < 0 ? {V(a.Negative)} : ({N(a.Condition)}.IsZero ? {V(a.Zero)} : {V(a.Positive)}))",
            Cmp3Op a=>Create(TirType.Trit,$"{N(a.Left)}.CompareTo({N(a.Right)})"),
            CmpBandOp a=>$"CompareBand({S(a.Left)}, {S(a.Right)}, {S(a.Tolerance)})",
            RangeOp a=>$"CompareRange({S(a.Value)}, {S(a.Minimum)}, {S(a.Maximum)})",
            AbsOp a=>Create(a.ResultType,$"BigInteger.Abs({N(a.Operand)})"),
            MinOp a=>Create(a.ResultType,$"BigInteger.Min({N(a.Left)}, {N(a.Right)})"),
            MaxOp a=>Create(a.ResultType,$"BigInteger.Max({N(a.Left)}, {N(a.Right)})"),
            TritwiseOp a=>$"Tritwise.Apply(TritwiseKind.{a.Operation}, {T(a.ResultType)}, {N(a.Left)}, {N(a.Right)})",
            TritwiseNegOp a=>Create(a.ResultType,$"-{N(a.Operand)}"),
            TritShiftOp a=>$"Tritwise.Shift(TritShiftKind.{a.Operation}, {T(a.ResultType)}, {N(a.Value)}, {N(a.Count)})",
            TritExtractOp a=>$"Tritwise.Extract({S(a.Value)}, {N(a.Index)})",
            TritInsertOp a=>$"Tritwise.Insert({S(a.Value)}, {N(a.Index)}, {N(a.Digit)})",
            _=>throw new NotSupportedException($"NativeAOT does not support {op.GetType().Name}.")
        };
        /// <summary>
        /// Generate the C# entry flow, local declarations, block execution and result/trap
        /// reporting.
        /// </summary>
        /// <returns>Complete generated C# entry program.</returns>
        public string Emit()
        {
            foreach(var (name,b) in program.Blocks)
            {
                blocks.Add(name,"block"+blocks.Count);
                foreach(var p in b.Parameters)values.Add(p.Name,"v"+values.Count);
                foreach(var op in b.Instructions)if(op.Dest is not null)values.Add(op.Dest,"v"+values.Count);
            }
            Line("using System; using System.Numerics; using System.Globalization; using Triad.Float; using Triad.Tir;");
            Line("internal static class NativeProgram {");
            SelectValueLocals();
            SelectNativeLocals();
            if(nativeTypes.Count>0) Line(NativeHelpers);
            var parameters=program.Blocks[program.Entry].Parameters;
            if(withEntry)
            {
                Line("private static readonly BlockParameter[] Signature = new BlockParameter[] {");
                foreach(var p in parameters)Line($"new(\"{V(p.Name)}\", {T(p.Type)}),");
                Line("};");
                Line("private static int Main(string[] args) {");
                Line($"try {{ var inputs=Triad.Tir.Text.EntryArgumentText.ParseSignature(Signature,args,{maxCells}L,{maxAllocations}L); var value=Run(inputs); if(value.Type!=TirType.Void)Console.WriteLine(value.ToString()); return 0; }}");
                Line("catch(EntryArgumentException e) { Console.Error.WriteLine(e.Message); return e.Code switch { \"ArgumentRange\"=>14, \"ArgumentCount\"=>15, \"ArgumentParse\"=>16, _=>17 }; }");
                Line("catch(Exception e) when (Status(e) != 0) { int status=Status(e); Console.Error.WriteLine($\"TRIAD runtime error: {e.Message} (status {status})\"); return status; } }");
                Line(MainAndHelpers[MainAndHelpers.IndexOf("private static int Status",StringComparison.Ordinal)..]);
                Line($"internal static TirValue Run(System.Collections.Generic.IReadOnlyList<EntryArgument> inputs) {{ const long limit = {budget}; long remaining=limit;");
            }
            else
            {
                Line(MainAndHelpers);
                Line($"internal static TirValue Run() {{ const long limit = {budget}; long remaining=limit;");
            }
            Line($"var memory = new MemoryState({maxCells}L, {maxAllocations}L);");

            foreach (var pair in values)
                Line(Native(pair.Key) ? $"long {pair.Value} = default;" : inlineValues.Contains(pair.Key)
                    ? $"TirValue {pair.Value} = default;"
                    : $"RuntimeValue {pair.Value} = null!;");
            if(withEntry)
            {
                Line($"var incoming=EntryBinding.Prepare(Signature,inputs,memory,{maxCells}L,{maxAllocations}L,1_000_000L);");
                for (int i=0;i<parameters.Count;i++)
                {
                    var parameterName=parameters[i].Name;
                    var suffix=inlineValues.Contains(parameterName) ? ".Scalar" : "";
                    Line(Native(parameterName) ? $"{V(parameterName)}=(long)incoming[{i}].Number;" : $"{V(parameterName)}=incoming[{i}]{suffix};");
                }
            }
            Line($"goto {blocks[program.Entry]};");
            foreach(var (name,b) in program.Blocks)
            {
                Line(blocks[name]+": ;");
                foreach(var op in b.Instructions)
                {
                    Step();
                    if(op is PrintOp print)Line($"MemoryState.Print({(Native(print.Value)?S(print.Value):V(print.Value))}, Console.Out);");
                    else if(op is ReserveOp reserve)Line($"memory.Reserve({V(reserve.Buffer)}, {N(reserve.Minimum)});");
                    else if(op is PushAdaptiveOp adaptive)Line($"memory.PushAdaptive({V(adaptive.Buffer)}, {S(adaptive.Value)});");
                    else if(op is PushManyOp many)
                        Line($"memory.PushMany({V(many.Buffer)}, {V(many.Source)}, {many.Policy});");
                    else if(op is PushInPlaceOp push)Line($"{V(push.Buffer)}.Buffer!.PushInPlace({S(push.Value)});");
                    else if(op is StoreOp store)Line($"MemoryState.Store({V(store.Buffer)}, {N(store.Index)}, {S(store.Value)});");
                    else Line($"{V(op.Dest!)} = {(Native(op.Dest!)?NativeInstruction(op):Instruction(op))};");
                }
                Step();
                switch(b.Terminator)
                {
                    case ReturnVoid:Line("return TirValue.Void;");break;
                    case Return r:Line($"return {S(r.Value)};");break;
                    case Branch branch:Edge(branch.Target);break;
                    case Switch3 branch:
                        Line($"if({(Native(branch.Condition)?V(branch.Condition):N(branch.Condition)+".Sign")} < 0)");Edge(branch.Less);
                        Line($"else if({(Native(branch.Condition)?V(branch.Condition)+" == 0":N(branch.Condition)+".IsZero")})");Edge(branch.Equal);
                        Line("else");Edge(branch.Greater);break;
                }
            }
            Line("} }");return text.ToString();
        }
    }
    private const string NativeHelpers="""
        private static long NativeChecked(long n,long min,long max,string type) {
            if(n<min || n>max) throw new OverflowException($"Value {n} does not fit {type}.");
            return n;
        }
        private static long NativeWide(Int128 n,long min,long max,string type) {
            if(n<min || n>max) throw new OverflowException($"Value {n} does not fit {type}.");
            return (long)n;
        }
        """;
    private const string MainAndHelpers="""
        private static int Main() {
            try { var value=Run(); if(value.Type!=TirType.Void)Console.WriteLine(value.ToString()); return 0; }
            catch(Exception e) when (Status(e) != 0) { int status=Status(e); Console.Error.WriteLine($"TRIAD runtime error: {e.Message} (status {status})"); return status; }
        }
        private static int Status(Exception e)=>e switch {
            OverflowException=>1,ExecutionLimitExceededException=>2,InvalidToleranceException=>3,InvalidRangeException=>4,
            DigitTrapException d=>d.Code=="InvalidDigitCount"?5:6,DivideByZeroException=>7,
            MemoryTrapException m=>m.Code=="InvalidAllocationSize"?8:m.Code=="MemoryLimitExceeded"?9:10,
            OutOfMemoryException=>11,InvalidFloatConversionException=>12,InvalidEnumValueException=>13,_=>0
        };
        private static TirValue CompareBand(TirValue a,TirValue b,TirValue t) {
            if(t.Number.Sign<0)throw new InvalidToleranceException();
            var difference=a.Number-b.Number;
            return TirValue.Create(TirType.Trit,BigInteger.Abs(difference)<=t.Number?0:difference.Sign);
        }
        private static TirValue CompareRange(TirValue v,TirValue min,TirValue max) {
            if(min.Number>max.Number)throw new InvalidRangeException();
            return TirValue.Create(TirType.Trit,v.Number<min.Number?-1:v.Number>max.Number?1:0);
        }
        """;
}
