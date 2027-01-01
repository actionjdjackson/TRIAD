using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Triad.Tir;

/// <summary>Validated scalar and buffer TIR to C11, LLVM, and native arm64 macOS code via Apple Clang.</summary>
public static class MacOSArm64Backend
{
    /// <summary>
    /// Validate an unverified TIR program before generating portable C11 for the macOS
    /// target.
    /// </summary>
    /// <param name="program">Unvalidated TIR module to validate and lower.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions.</param>
    /// <param name="maxCells">Maximum allocated buffer cells.</param>
    /// <param name="maxAllocations">Maximum buffer allocations.</param>
    /// <returns>Standalone C source for the supported target subset.</returns>
    public static string EmitC(TirProgram program,int maxInstructions=100_000,long maxCells=1_000_000,long maxAllocations=10_000)=>EmitC(TirValidator.Validate(program),maxInstructions,maxCells,maxAllocations);
    /// <summary>
    /// Check the C11 backend's supported operation and type subset and generate a bounded
    /// execution program.
    /// </summary>
    /// <param name="validated">Validated TIR module; entry must be parameterless.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions.</param>
    /// <param name="maxCells">Maximum allocated buffer cells.</param>
    /// <param name="maxAllocations">Maximum buffer allocations.</param>
    /// <returns>Standalone C source with checked operations and runtime limits.</returns>
    public static string EmitC(ValidatedProgram validated,int maxInstructions=100_000,long maxCells=1_000_000,long maxAllocations=10_000)
    {
        ArgumentNullException.ThrowIfNull(validated);
        validated.RequireParameterlessEntry("MacOS_ARM64",allowComplex:true);
        TirValidator.RejectAdaptivePush(validated);
        TirValidator.RejectBulkMutation(validated);
        if (validated.Program.Blocks.Values.Any(b => b.Instructions.Any(op => op is ReserveOp)))
            throw new NotSupportedException("mem.reserve requires the interpreter or expanded v5.");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxInstructions);
        ArgumentOutOfRangeException.ThrowIfNegative(maxCells);
        ArgumentOutOfRangeException.ThrowIfNegative(maxAllocations);
        if(NativeAotBackend.RequiresNativeAot(validated))throw new NotSupportedException("MacOS_ARM64 float/complex/text/array/output programs use NativeAOT: use build or emit-csharp. C/LLVM/Clang assembly emission supports integer/bool programs only.");
        return new Emitter(validated.Program,maxInstructions,maxCells,maxAllocations).Emit();
    }
    /// <summary>
    /// Generate C11 and invoke Apple Clang to produce LLVM IR for the selected macOS target.
    /// </summary>
    /// <param name="program">Validated C-backend-compatible TIR module.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions.</param>
    /// <param name="maxCells">Maximum allocated buffer cells.</param>
    /// <param name="maxAllocations">Maximum buffer allocations.</param>
    /// <returns>Clang-generated LLVM IR for arm64 macOS.</returns>
    public static string EmitLlvm(ValidatedProgram program,int maxInstructions=100_000,long maxCells=1_000_000,long maxAllocations=10_000)=>CompileText(EmitC(program,maxInstructions,maxCells,maxAllocations),true);
    /// <summary>
    /// Generate C11 and invoke Apple Clang to produce ARM64 assembly.
    /// </summary>
    /// <param name="program">Validated C-backend-compatible TIR module.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions.</param>
    /// <param name="maxCells">Maximum allocated buffer cells.</param>
    /// <param name="maxAllocations">Maximum buffer allocations.</param>
    /// <returns>Clang-generated ARM64 assembly for macOS.</returns>
    public static string EmitAssembly(ValidatedProgram program,int maxInstructions=100_000,long maxCells=1_000_000,long maxAllocations=10_000)=>CompileText(EmitC(program,maxInstructions,maxCells,maxAllocations),false);
    /// <summary>
    /// Compile generated C source in an isolated temporary directory and return the selected
    /// textual output.
    /// </summary>
    /// <param name="source">Generated C translation unit.</param>
    /// <param name="llvm">True to emit LLVM IR rather than assembly.</param>
    /// <returns>Text produced by Clang from the temporary C file.</returns>
    private static string CompileText(string source,bool llvm)
    {
        using var files=new TemporaryFiles();
        string input=Path.Combine(files.Directory,"program.c"),output=Path.Combine(files.Directory,llvm?"program.ll":"program.s");
        File.WriteAllText(input,source);
        var args=new List<string>{"-std=c11","-O2","-target","arm64-apple-macos11","-S"};
        if(llvm)args.Add("-emit-llvm");
        args.AddRange([input,"-o",output]);Clang(args);
        return File.ReadAllText(output);
    }
    /// <summary>
    /// Build a macOS ARM64 executable, selecting NativeAOT for typed entry or features not
    /// covered by the C11 route.
    /// </summary>
    /// <param name="program">Validated TIR module to build.</param>
    /// <param name="output">Destination executable path; its parent must exist.</param>
    /// <param name="maxInstructions">Maximum executed TIR instructions.</param>
    /// <param name="maxCells">Maximum allocated buffer cells.</param>
    /// <param name="maxAllocations">Maximum buffer allocations.</param>
    /// <param name="withEntry">True to use the typed entry protocol through NativeAOT.</param>
    public static void Build(ValidatedProgram program,string output,int maxInstructions=100_000,long maxCells=1_000_000,long maxAllocations=10_000,bool withEntry=false)
    {
        ArgumentNullException.ThrowIfNull(program);
        if(!withEntry)program.RequireParameterlessEntry("MacOS_ARM64",allowComplex:true);
        if(withEntry||NativeAotBackend.RequiresNativeAot(program))
        {
            NativeAotBackend.Build(program,output,maxInstructions,maxCells,maxAllocations,withEntry);return;
        }
        string source=EmitC(program,maxInstructions,maxCells,maxAllocations);
        output=Path.GetFullPath(output);
        string parent=Path.GetDirectoryName(output)!;
        if(!System.IO.Directory.Exists(parent))throw new DirectoryNotFoundException(parent);
        // Compile beside the destination; only publish after Clang succeeds.
        using var files=new TemporaryFiles(parent);
        string input=Path.Combine(files.Directory,"program.c"),binary=Path.Combine(files.Directory,"program");
        File.WriteAllText(input,source);
        Clang(["-std=c11","-O2","-target","arm64-apple-macos11",input,"-o",binary]);
        File.Move(binary,output,true);
    }
    /// <summary>
    /// Run xcrun clang on macOS and surface compiler diagnostics and failures to the caller.
    /// </summary>
    /// <param name="arguments">Ordered argument tokens passed to xcrun clang without shell interpretation.</param>
    /// <exception cref="IOException">Clang fails or does not complete within its timeout.</exception>
    private static void Clang(IEnumerable<string> arguments)
    {
        if(!OperatingSystem.IsMacOS())throw new NotSupportedException("MacOS_ARM64 native compilation requires macOS with Xcode or Command Line Tools (xcrun clang).");
        var info=new ProcessStartInfo("/usr/bin/xcrun") { RedirectStandardError=true,RedirectStandardOutput=true,UseShellExecute=false };
        info.ArgumentList.Add("clang");foreach(string arg in arguments)info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("Could not start Apple Clang.");
        var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
        if(!process.WaitForExit(60_000)){process.Kill(true);process.WaitForExit();throw new IOException("Apple Clang timed out after 60 seconds.");}
        string diagnostics=stderr.GetAwaiter().GetResult()+stdout.GetAwaiter().GetResult();
        if(process.ExitCode!=0)throw new IOException($"Apple Clang failed ({process.ExitCode}): {diagnostics.Trim()}");
    }
    /// <summary>
    /// Owns a temporary compiler workspace and removes it when disposed.
    /// </summary>
    private sealed class TemporaryFiles : IDisposable
    {
        /// <summary>
        /// Absolute path to the owned temporary directory.
        /// </summary>
        public string Directory { get; }
        /// <summary>
        /// Create an isolated build directory under the requested parent or the system
        /// temporary directory.
        /// </summary>
        /// <param name="parent">Optional directory under which temporary files are created.</param>
        public TemporaryFiles(string? parent=null)
        {
            Directory=Path.Combine(parent??Path.GetTempPath(),"triad-arm64-"+Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(Directory);
        }
        /// <summary>
        /// Remove the temporary compiler workspace and its contents.
        /// </summary>
        public void Dispose()=>System.IO.Directory.Delete(Directory,true);
    }
    /// <summary>
    /// Maintains emitted C source, SSA-to-local names, block labels and guest execution
    /// limits during C11 lowering.
    /// </summary>
    /// <param name="program">TIR module whose blocks are emitted as C.</param>
    /// <param name="budget">Maximum executed TIR instructions.</param>
    /// <param name="maxCells">Maximum allocated buffer cells.</param>
    /// <param name="maxAllocations">Maximum buffer allocations.</param>
    private sealed class Emitter(TirProgram program,int budget,long maxCells,long maxAllocations)
    {
        private readonly Dictionary<string,string> values=new(StringComparer.Ordinal);
        private readonly Dictionary<string,TirType> types=new(StringComparer.Ordinal);
        private readonly Dictionary<string,string> blocks=new(StringComparer.Ordinal);
        private readonly StringBuilder text=new();
        private int serial;
        /// <summary>
        /// Append one source line to the generated C translation unit.
        /// </summary>
        /// <param name="s">C source line to append.</param>
        private void Line(string s)=>text.AppendLine(s);
        /// <summary>
        /// Format a bounded integer literal in invariant culture with the C long-long suffix.
        /// </summary>
        /// <param name="n">Integer to express as a signed C long long literal.</param>
        /// <returns>Culture-independent decimal C literal.</returns>
        private static string N(System.Numerics.BigInteger n)=>n.ToString(CultureInfo.InvariantCulture)+"LL";
        /// <summary>
        /// Look up the C local corresponding to an SSA value.
        /// </summary>
        /// <param name="name">SSA value name.</param>
        /// <returns>Generated C local identifier.</returns>
        private string V(string name)=>values[name];
        /// <summary>
        /// Reject unsupported scalar types and recursively validate buffer element types.
        /// </summary>
        /// <param name="t">TIR type to check against the supported C subset.</param>
        private static void Type(TirType t)
        {
            if(t.Kind=="buf" && t.ElementType is not null){Type(t.ElementType);return;}
            if(!t.IsScalar||t.Width>12)throw new NotSupportedException($"MacOS_ARM64 supports bool, trit, ti<1..12> and buffers of those elements; found {t}.");
        }
        /// <summary>
        /// Determine the result type of a supported instruction so its C local can be
        /// declared.
        /// </summary>
        /// <param name="op">Instruction defining an SSA result.</param>
        /// <returns>Declared TIR result type.</returns>
        private static TirType Result(TirInstruction op)=>op switch
        {
            AllocOp a=>a.ResultType,LengthOp a=>a.ResultType,LoadOp a=>a.ResultType,
            ConstOp a=>a.Value.Type,AddOp a=>a.ResultType,SubOp a=>a.ResultType,
            MulOp a=>a.ResultType,DivOp a=>a.ResultType,RemOp a=>a.ResultType,
            NegOp a=>a.ResultType,ConvertOp a=>a.ResultType,EnumCheckOp a=>a.ResultType,Select3Op a=>a.ResultType,
            Cmp3Op or CmpBandOp or RangeOp or TritExtractOp=>TirType.Trit,
            AbsOp a=>a.ResultType,MinOp a=>a.ResultType,MaxOp a=>a.ResultType,
            TritwiseOp a=>a.ResultType,TritwiseNegOp a=>a.ResultType,
            TritShiftOp a=>a.ResultType,TritInsertOp a=>a.ResultType,
            _=>throw new NotSupportedException($"MacOS_ARM64 does not support {op.GetType().Name}.")
        };
        /// <summary>
        /// Validate a TIR type and assign a unique C local to its SSA name.
        /// </summary>
        /// <param name="name">SSA name to register.</param>
        /// <param name="t">Validated C-compatible TIR type.</param>
        private void Define(string name,TirType t){Type(t);values.Add(name,"v"+values.Count);types.Add(name,t);}
        /// <summary>
        /// Emit one instruction-budget check and decrement for a TIR execution step.
        /// </summary>
        private void Step()=>Line("if (remaining == 0) return 2; --remaining;");
        /// <summary>
        /// Emit a scalar result bounds check; buffer references are not scalar arithmetic
        /// values.
        /// </summary>
        /// <param name="value">C expression containing the computed value.</param>
        /// <param name="type">TIR type defining the checked inclusive range; buffers are excluded.</param>
        private void Check(string value,TirType type){if(type.Kind=="buf")return;Line($"if ({value} < {N(type.MinValue)} || {value} > {N(type.MaxValue)}) return 1;");}
        /// <summary>
        /// Select the C representation of a scalar or buffer reference.
        /// </summary>
        /// <param name="type">Supported TIR type.</param>
        /// <returns>C pointer type for buffers or int64_t for scalars.</returns>
        private static string CType(TirType type)=>type.Kind=="buf"?"Buffer *":"int64_t";
        /// <summary>
        /// Emit a signed array-index check against the referenced buffer's logical length.
        /// </summary>
        /// <param name="buffer">SSA buffer name.</param>
        /// <param name="index">SSA index name; generated code checks the live length.</param>
        private void Index(string buffer,string index)=>Line($"if ({V(index)} < 0 || {V(index)} >= {V(buffer)}->length) return 10;");
        /// <summary>
        /// Capture the parallel branch arguments before assigning destination block locals
        /// and jumping.
        /// </summary>
        /// <param name="edge">Target block and its outgoing SSA arguments, copied in parallel.</param>
        private void Edge(BranchTarget edge)
        {
            // Locals represent SSA definitions across dynamic block visits. Capture
            // every edge argument before overwriting any destination block parameter.
            Line("{");var captured=new List<string>();
            foreach(string arg in edge.Arguments){string temp="e"+serial++;captured.Add(temp);Line($"{CType(types[arg])} {temp} = {V(arg)};");}
            var parameters=program.Blocks[edge.Block].Parameters;
            for(int i=0;i<parameters.Count;i++)Line($"{V(parameters[i].Name)} = {captured[i]};");
            Line($"goto {blocks[edge.Block]};");Line("}");
        }
        /// <summary>
        /// Declare locals and buffer support, lower the validated CFG and emit return and
        /// trap handling as C11.
        /// </summary>
        /// <returns>Complete standalone C translation unit.</returns>
        public string Emit()
        {
            if(program.ReturnType!=TirType.Void)Type(program.ReturnType);
            foreach(var (name,b) in program.Blocks)
            {
                blocks.Add(name,"b"+blocks.Count);
                foreach(var p in b.Parameters)Define(p.Name,p.Type);
                foreach(var op in b.Instructions)if(op is not StoreOp)Define(op.Dest!,Result(op));
            }
            Line(Runtime);
            Line("static int triad_body(int64_t *out, Heap *heap) {");Line("*out = 0;");
            Line($"int64_t remaining = {budget.ToString(CultureInfo.InvariantCulture)}LL;");
            foreach(var (name,value) in values)Line($"{CType(types[name])} {value};");
            Line($"goto {blocks[program.Entry]};");
            foreach(var (name,b) in program.Blocks)
            {
                Line(blocks[name]+": ;");
                foreach(var op in b.Instructions)
                {
                    Step();
                    if(op is StoreOp store)
                    {
                        Index(store.Buffer,store.Index);
                        Line($"{V(store.Buffer)}->cells[{V(store.Index)}] = {V(store.Value)};");continue;
                    }
                    string d=V(op.Dest!);string expression;
                    switch(op)
                    {
                        case AllocOp a:
                            Line($"if ({V(a.Count)} < 0) return 8;");
                            Line($"if (heap->allocations >= {N(maxAllocations)} || {V(a.Count)} > {N(maxCells)} - heap->cells) return 9;");
                            Line($"{d} = allocate(heap, {V(a.Count)}); if (!{d}) return 11;");continue;
                        case LengthOp a:expression=$"{V(a.Buffer)}->length";break;
                        case LoadOp a:Index(a.Buffer,a.Index);expression=$"{V(a.Buffer)}->cells[{V(a.Index)}]";break;
                        case ConstOp a:expression=N(a.Value.Number);break;
                        case AddOp a:expression=$"{V(a.Left)} + {V(a.Right)}";break;
                        case SubOp a:expression=$"{V(a.Left)} - {V(a.Right)}";break;
                        case MulOp a:expression=$"{V(a.Left)} * {V(a.Right)}";break;
                        case DivOp a:Line($"if ({V(a.Right)} == 0) return 7;");expression=$"{V(a.Left)} / {V(a.Right)}";break;
                        case RemOp a:Line($"if ({V(a.Right)} == 0) return 7;");expression=$"{V(a.Left)} % {V(a.Right)}";break;
                        case NegOp a:expression=$"-{V(a.Operand)}";break;
                        case TritwiseNegOp a:expression=$"-{V(a.Operand)}";break;
                        case ConvertOp a:expression=V(a.Operand);break;
                        case EnumCheckOp a:
                            Line($"if (!({string.Join(" || ",a.AllowedValues.Select(n=>$"{V(a.Operand)} == {N(n)}"))})) return 13;");
                            expression=V(a.Operand);break;
                        case Cmp3Op a:expression=$"({V(a.Left)} > {V(a.Right)}) - ({V(a.Left)} < {V(a.Right)})";break;
                        case CmpBandOp a:
                            Line($"if ({V(a.Tolerance)} < 0) return 3;");
                            expression=$"band({V(a.Left)}, {V(a.Right)}, {V(a.Tolerance)})";break;
                        case RangeOp a:
                            Line($"if ({V(a.Minimum)} > {V(a.Maximum)}) return 4;");
                            expression=$"({V(a.Value)} < {V(a.Minimum)} ? -1 : ({V(a.Value)} > {V(a.Maximum)} ? 1 : 0))";break;
                        case AbsOp a:expression=$"({V(a.Operand)} < 0 ? -{V(a.Operand)} : {V(a.Operand)})";break;
                        case MinOp a:expression=$"min64({V(a.Left)}, {V(a.Right)})";break;
                        case MaxOp a:expression=$"max64({V(a.Left)}, {V(a.Right)})";break;
                        case Select3Op a:expression=$"({V(a.Condition)} < 0 ? {V(a.Negative)} : ({V(a.Condition)} == 0 ? {V(a.Zero)} : {V(a.Positive)}))";break;
                        case TritwiseOp a:expression=$"tritwise({(int)a.Operation}, {V(a.Left)}, {V(a.Right)}, {a.ResultType.Width})";break;
                        case TritShiftOp a:
                            Line($"if ({V(a.Count)} < 0) return 5;");
                            expression=$"shift({(int)a.Operation}, {V(a.Value)}, {V(a.Count)}, {a.ResultType.Width})";break;
                        case TritExtractOp a:
                            Line($"if ({V(a.Index)} < 0 || {V(a.Index)} >= {types[a.Value].Width}) return 6;");
                            expression=$"extract({V(a.Value)}, (int){V(a.Index)})";break;
                        case TritInsertOp a:
                            Line($"if ({V(a.Index)} < 0 || {V(a.Index)} >= {a.ResultType.Width}) return 6;");
                            expression=$"{V(a.Value)} + ({V(a.Digit)} - extract({V(a.Value)}, (int){V(a.Index)})) * pow3((int){V(a.Index)})";break;
                        default:throw new NotSupportedException(op.GetType().Name);
                    }
                    Line($"{d} = {expression};");Check(d,types[op.Dest!]);
                }
                Step();
                switch(b.Terminator)
                {
                    case ReturnVoid:Line("*out = 0; return 0;");break;
                    case Return r:Line($"*out = {V(r.Value)}; return 0;");break;
                    case Branch a:Edge(a.Target);break;
                    case Switch3 a:
                        Line($"if ({V(a.Condition)} < 0)");Edge(a.Less);
                        Line($"else if ({V(a.Condition)} == 0)");Edge(a.Equal);Line("else");Edge(a.Greater);break;
                }
            }
            Line("}");
            Line("int triad_run(int64_t *out) { Heap heap = {0}; int status = triad_body(out, &heap); release(&heap); return status; }");
            Line("#ifndef TRIAD_NO_MAIN\nint main(void) { int64_t value; int status = triad_run(&value);");
            Line("if (status) { fprintf(stderr, \"TRIAD runtime error: %s (status %d)\\n\", errors[status], status); return status; }");
            if(program.ReturnType==TirType.Bool)Line("printf(\"%s : bool\\n\", value ? \"true\" : \"false\");");
            else if(program.ReturnType!=TirType.Void)Line($"printf(\"%lld : {program.ReturnType}\\n\", (long long)value);");
            Line("return 0; }\n#endif");return text.ToString();
        }
    }
    // With width <= 12, all raw products and shift intermediates fit signed i64.
    // Left shifts at/above width use an out-of-range sentinel, checked by caller.
    private const string Runtime="""
        #include <stdint.h>
        #include <stdio.h>
        #include <stdlib.h>
        static const char *errors[] = {"success", "checked overflow", "execution limit", "negative tolerance", "invalid range", "negative digit count", "digit index out of bounds", "division by zero", "invalid allocation size", "memory limit exceeded", "memory index out of bounds", "host allocation failed"};
        typedef struct Buffer { int64_t length; int64_t *cells; struct Buffer *next; } Buffer;
        typedef struct Heap { Buffer *head; int64_t cells, allocations; } Heap;
        static Buffer *allocate(Heap *heap,int64_t length) {
            Buffer *buffer = malloc(sizeof(*buffer));
            if(!buffer) return NULL;
            buffer->cells = length ? calloc((size_t)length,sizeof(int64_t)) : NULL;
            if(length && !buffer->cells) {free(buffer);return NULL;}
            buffer->length=length;buffer->next=heap->head;heap->head=buffer;
            heap->cells+=length;++heap->allocations;return buffer;
        }
        static void release(Heap *heap) {
            Buffer *buffer=heap->head;
            while(buffer) {Buffer *next=buffer->next;free(buffer->cells);free(buffer);buffer=next;}
        }
        static int64_t min64(int64_t a,int64_t b) { return a<b?a:b; }
        static int64_t max64(int64_t a,int64_t b) { return a>b?a:b; }
        static int64_t pow3(int n) { int64_t p=1; while(n--) p*=3; return p; }
        static int64_t band(int64_t a,int64_t b,int64_t e) { int64_t d=a-b; return d < -e ? -1 : d > e ? 1 : 0; }
        static int digit(int64_t *v) {
            int d=(int)(*v % 3); *v/=3;
            if(d>1) {d-=3; ++*v;} else if(d < -1) {d+=3; --*v;}
            return d;
        }
        static int extract(int64_t v,int i) { while(i--) digit(&v); return digit(&v); }
        static int64_t tritwise(int op,int64_t a,int64_t b,int width) {
            int64_t result=0,place=1;
            for(int i=0;i<width;++i) {
                int x=digit(&a),y=digit(&b),z=0;
                switch(op) {
                    case 0:z=(int)min64(x,y);break; case 1:z=(int)max64(x,y);break;
                    case 2:z=-x*y;break; case 3:z=x==y?x:0;break;
                    case 4:z=x+y; if(z==2)z=-1;else if(z==-2)z=1;break;
                    case 5:z=x*y;break; case 6:z=(int)max64(-x,y);break;
                }
                result+=z*place;place*=3;
            }
            return result;
        }
        static int64_t shift(int op,int64_t value,int64_t count,int width) {
            if(op==0) return count>=width ? (value==0?0:pow3(width)) : value*pow3((int)count);
            if(op==1 && count>=width) return 0;
            int n=(int)(count%width),digits[12];
            for(int i=0;i<width;++i)digits[i]=digit(&value);
            int64_t result=0,place=1;
            for(int i=0;i<width;++i) {
                int d=op==1?(i+n<width?digits[i+n]:0):op==2?digits[(i-n+width)%width]:digits[(i+n)%width];
                result+=d*place;place*=3;
            }
            return result;
        }
        """;
}
