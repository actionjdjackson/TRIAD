using System.Text.Json;
using Triad.Language;
using Triad.Float;
using Triad.Tir;
using Triad.Tir.Text;

// Main TRIAD command-line interface: accept source or textual TIR, validate the
// requested target, then interpret, emit a target artifact, or build an executable.
// The run command uses the reference interpreter, not the selected simulator.
if(args.Length<2 || args[0] is not ("run" or "check" or "emit-tir" or "emit-asm" or "emit-native" or "emit-r2r" or "emit-c" or "emit-csharp" or "emit-llvm" or "build"))
{
    Console.Error.WriteLine("Usage: triad run|check|emit-tir|emit-asm|emit-native|emit-r2r|emit-c|emit-csharp|emit-llvm|build file.triad [max-steps] [--target REBEL6|RV32I|MacOS_ARM64] [-o executable] [--tir] [--max-cells N] [--max-allocations N] [--float-format decimal|fraction] [--max-input-text-scalars N] [--json-diagnostics] [--dynamic-arrays] [--float27] [--optimize-float27] [--register-entry] [--native-entry] [-- arg1 arg2 ...]");
    return 2;
}
// Only options before the separator can enable diagnostics. Runtime values
// resembling flags are passed through unchanged.
int separator=Array.IndexOf(args,"--",2);
int optionEnd=separator<0?args.Length:separator;
bool jsonDiagnostics=args.Skip(2).Take(optionEnd-2).Contains("--json-diagnostics",StringComparer.Ordinal);
// Report a compiler or runtime diagnostic to stderr in the requested human-readable or
// structured JSON format, including argument/element positions when available.
void Diagnostic(string code,string stage,string message,int? argumentIndex=null,int? elementIndex=null)
{
    if(jsonDiagnostics)Console.Error.WriteLine(JsonSerializer.Serialize(new {code,stage,argumentIndex,elementIndex,message}));
    else Console.Error.WriteLine(message);
}
try
{
    int limit=100_000;
    TriadTarget? requested=null;
    string? output=null;
    string? floatFormat=null;
    bool float27=false,optimizeFloat27=false,dynamicArrays=false,hasLimit=false,tir=false,hasCells=false,hasAllocations=false,hasText=false,hasDiagnostics=false,registerEntry=false,nativeEntry=false;
    long maxCells=1_000_000,maxAllocations=10_000,maxTextScalars=1_000_000;
    if(separator>=0&&args[0]!="run")throw new ArgumentException("Runtime arguments are supported only by run.");
    for(int i=2;i<optionEnd;i++)
    {
        if(args[i]=="--float27")
        {
            if(float27)throw new ArgumentException("Specify --float27 only once.");
            float27=true;
        }
        else if(args[i]=="--optimize-float27")
        {
            if(optimizeFloat27)throw new ArgumentException("Specify --optimize-float27 only once.");
            optimizeFloat27=true;
        }
        else if(args[i]=="--dynamic-arrays")
        {
            if(dynamicArrays)throw new ArgumentException("Specify --dynamic-arrays only once.");
            dynamicArrays=true;
        }
        else if(args[i]=="--native-entry")
        {
            if(nativeEntry)throw new ArgumentException("Specify --native-entry only once.");
            nativeEntry=true;
        }
        else if(args[i]=="--register-entry")
        {
            if(registerEntry)throw new ArgumentException("Specify --register-entry only once.");
            registerEntry=true;
        }
        else if(args[i]=="--json-diagnostics")
        {
            if(hasDiagnostics)throw new ArgumentException("Specify --json-diagnostics only once.");
            hasDiagnostics=true;
        }
        else if(args[i]=="--max-input-text-scalars")
        {
            if(hasText||++i>=optionEnd||!long.TryParse(args[i],out maxTextScalars)||maxTextScalars<0)
                throw new ArgumentException("Specify a nonnegative --max-input-text-scalars once.");
            hasText=true;
        }
        else if(args[i]=="--float-format")
        {
            if(floatFormat is not null||++i>=optionEnd||args[i] is not ("decimal" or "fraction"))
                throw new ArgumentException("Specify --float-format decimal|fraction exactly once.");
            floatFormat=args[i];
        }
        else if(args[i]=="--tir")
        {
            if(tir)throw new ArgumentException("Specify --tir only once.");tir=true;
        }
        else if(args[i] is "--max-cells" or "--max-allocations")
        {
            bool cells=args[i]=="--max-cells";
            if((cells?hasCells:hasAllocations)||++i>=optionEnd||!long.TryParse(args[i],out long value)||value<0)
                throw new ArgumentException("Memory budgets must be nonnegative 64-bit integers, specified once.");
            if(cells){maxCells=value;hasCells=true;}else{maxAllocations=value;hasAllocations=true;}
        }
        else if(args[i]=="--target")
        {
            if(requested is not null||++i>=optionEnd||!TriadTargets.TryParse(args[i],out var parsed))
                throw new ArgumentException("Specify --target REBEL6|RV32I|MacOS_ARM64 exactly once.");
            requested=parsed;
        }
        else if(args[i]=="-o")
        {
            if(output is not null||++i>=optionEnd)throw new ArgumentException("Specify -o executable exactly once.");
            output=args[i];
        }
        else
        {
            if(hasLimit||!int.TryParse(args[i],out limit))throw new ArgumentException("max-steps must be a positive 32-bit integer.");
            hasLimit=true;
        }
    }
    if(nativeEntry&&args[0] is not ("build" or "emit-csharp"))
        throw new ArgumentException("--native-entry requires build or emit-csharp.");
    if(registerEntry&&args[0] is not ("emit-native" or "emit-r2r"))
        throw new ArgumentException("--register-entry requires emit-native or emit-r2r.");
    if(hasText&&args[0]!="run")throw new ArgumentException("--max-input-text-scalars is supported only by run.");
    if(floatFormat is not null&&args[0]!="run")throw new ArgumentException("--float-format is supported only by run.");
    if(limit<1)throw new ArgumentException("max-steps must be positive.");
    if(args[0]=="build" && output is null)throw new ArgumentException("build requires -o executable.");
    if(args[0]!="build" && output is not null)throw new ArgumentException("-o is supported only by build; redirect textual output to save it.");
    if(output is not null && Path.GetFullPath(output)==Path.GetFullPath(args[1]))throw new ArgumentException("The executable output must differ from the source file.");
    if(optimizeFloat27 && !float27)throw new ArgumentException("--optimize-float27 requires --float27.");
    if(float27 && (registerEntry || nativeEntry || args[0]!="emit-native"))
        throw new ArgumentException("--float27 requires standalone emit-native.");
    if(dynamicArrays && (registerEntry || nativeEntry || args[0] is not ("run" or "emit-tir" or "emit-native")))
        throw new ArgumentException("--dynamic-arrays requires standalone emit-native, emit-tir or run.");
    // Normalize source and textual TIR into one validated compilation. The dynamic
    // array mode also selects the source compiler's identity-aware lowering.
    Compilation compilation;
    if(tir){string source=File.ReadAllText(args[1]);var program=TirParser.Parse(source);compilation=new(program,TirValidator.Validate(program),source);}
    else if(dynamicArrays)
    {
        string file=Path.GetFullPath(args[1]);
        compilation=TriadCompiler.CompileWithArrayIdentities(File.ReadAllText(file),file,
            name=>File.ReadAllText(Path.Combine(Path.GetDirectoryName(file)!,name+".triad")));
    }
    else compilation=TriadCompiler.CompileFile(args[1]);
    // Shorthand emission commands imply a target; reject conflicting requests
    // before emitting anything, and apply the source annotation via Resolve.
    TriadTarget? implied=args[0] switch { "emit-native"=>TriadTarget.REBEL6,"emit-r2r"=>TriadTarget.RV32I,"emit-c" or "emit-csharp" or "emit-llvm"=>TriadTarget.MacOS_ARM64,_=>null };
    if(implied is not null&&requested is not null&&implied!=requested)
        throw new ArgumentException("The emission command conflicts with --target.");
    requested??=implied;
    var selected=TriadTargets.Resolve(compilation,requested);
    if((hasCells||hasAllocations)&&selected is not (null or TriadTarget.MacOS_ARM64))
        throw new NotSupportedException("Memory budgets apply to the interpreter and MacOS_ARM64.");
    // Explicit entry modes and experimental direct Float27 emission bypass the
    // default parameterless emitter only after their dedicated checks.
    if(registerEntry)
    {
        Console.Write(args[0]=="emit-native"
            ? NativeRebel6Backend.EmitRegisterEntry(compilation.Validated,limit)
            : R2RBackend.EmitRegisterEntry(compilation.Validated,limit));
        return 0;
    }
    if(nativeEntry)
    {
        if(selected!=TriadTarget.MacOS_ARM64)throw new ArgumentException("--native-entry requires MacOS_ARM64.");
        if(args[0]=="emit-csharp")Console.Write(NativeAotBackend.EmitCSharp(compilation.Validated,limit,maxCells,maxAllocations,withEntry:true));
        else
        {
            MacOSArm64Backend.Build(compilation.Validated,output!,limit,maxCells,maxAllocations,withEntry:true);
            Console.WriteLine($"Built {Path.GetFullPath(output!)} for MacOS_ARM64.");
        }
        return 0;
    }
    if(float27)
    {
        Console.Write(Rebel6Float27.Emit(compilation.Validated,limit,dynamicArrays,optimizeFloat27));
        return 0;
    }
    if(dynamicArrays && selected is not (null or TriadTarget.REBEL6))
        throw new ArgumentException("--dynamic-arrays targets REBEL6.");
    if(dynamicArrays && selected==TriadTarget.REBEL6)
    {
        string assembly=NativeRebel6Backend.EmitDynamic(compilation.Validated,limit);
        if(args[0]=="emit-native"){Console.Write(assembly);return 0;}
    }
    else TriadTargets.Validate(compilation,selected,limit);
    switch(args[0])
    {
        case "run":
            var inputs=EntryArgumentText.Parse(compilation.Validated,separator<0?Array.Empty<string>():args[(separator+1)..],maxCells,maxAllocations,maxTextScalars);
            var value=new TirInterpreter().RunWithArguments(compilation.Validated,inputs,limit,maxCells,maxAllocations,maxInputTextScalars:maxTextScalars);
            if(value.Type!=TirType.Void)Console.WriteLine($"{(value.Float is not null && floatFormat!="fraction"?FloatDisplay.Decimal(value.Float):value.DisplayValue(exact:floatFormat=="fraction"))} : {value.Type}");break;
        case "check":Console.WriteLine("TRIAD and generated TIR validated.");break;
        case "emit-tir":Console.Write(compilation.TirText);break;
        case "emit-csharp":Console.Write(NativeAotBackend.EmitCSharp(compilation.Validated,limit,maxCells,maxAllocations));break;
        case "emit-c":Console.Write(MacOSArm64Backend.EmitC(compilation.Validated,limit,maxCells,maxAllocations));break;
        case "emit-llvm":Console.Write(MacOSArm64Backend.EmitLlvm(compilation.Validated,limit,maxCells,maxAllocations));break;
        case "build":
            if(selected!=TriadTarget.MacOS_ARM64)throw new NotSupportedException("build currently requires the MacOS_ARM64 target (in source or --target).");
            MacOSArm64Backend.Build(compilation.Validated,output!,limit,maxCells,maxAllocations);
            Console.WriteLine($"Built {Path.GetFullPath(output!)} for MacOS_ARM64.");break;
        case "emit-asm":
        case "emit-native":
        case "emit-r2r":Console.Write(selected==TriadTarget.MacOS_ARM64?MacOSArm64Backend.EmitAssembly(compilation.Validated,limit,maxCells,maxAllocations):TriadTargets.EmitAssembly(compilation,selected,limit));break;
    }
    return 0;
}
catch(EntryArgumentException e)
{Diagnostic(e.Code,e.Stage,e.Message,e.ArgumentIndex,e.ElementIndex);return 2;}
catch(Exception e) when(e is TriadException or TirParseException or TirValidationException or ArgumentException or FormatException or NotSupportedException or IOException or System.ComponentModel.Win32Exception)
{Diagnostic(e.Message.Contains("UnsupportedEntryTarget:",StringComparison.Ordinal)?"UnsupportedEntryTarget":"SetupError","setup",e.Message);return 2;}
catch(Exception e) when(e is OverflowException or DivideByZeroException or ExecutionLimitExceededException or InvalidToleranceException or InvalidRangeException or DigitTrapException or MemoryTrapException or InvalidFloatConversionException or InvalidEnumValueException)
{Diagnostic(e is OverflowException?"ExecutionOverflow":"ExecutionTrap","execution",e.Message);return 1;}
