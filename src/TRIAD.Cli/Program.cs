using Triad.Language;
using Triad.Tir;

if(args.Length<2 || args[0] is not ("run" or "check" or "emit-tir" or "emit-asm" or "emit-native" or "emit-r2r" or "emit-c" or "emit-llvm" or "build"))
{
    Console.Error.WriteLine("Usage: triad run|check|emit-tir|emit-asm|emit-native|emit-r2r|emit-c|emit-llvm|build file.triad [max-steps] [--target REBEL6|RV32I|MacOS_ARM64] [-o executable]");
    return 2;
}
try
{
    int limit=100_000;
    TriadTarget? requested=null;
    string? output=null;
    bool hasLimit=false;
    for(int i=2;i<args.Length;i++)
    {
        if(args[i]=="--target")
        {
            if(requested is not null||++i>=args.Length||!TriadTargets.TryParse(args[i],out var parsed))
                throw new ArgumentException("Specify --target REBEL6|RV32I|MacOS_ARM64 exactly once.");
            requested=parsed;
        }
        else if(args[i]=="-o")
        {
            if(output is not null||++i>=args.Length)throw new ArgumentException("Specify -o executable exactly once.");
            output=args[i];
        }
        else
        {
            if(hasLimit||!int.TryParse(args[i],out limit))throw new ArgumentException("max-steps must be a positive 32-bit integer.");
            hasLimit=true;
        }
    }
    if(limit<1)throw new ArgumentException("max-steps must be positive.");
    if(args[0]=="build" && output is null)throw new ArgumentException("build requires -o executable.");
    if(args[0]!="build" && output is not null)throw new ArgumentException("-o is supported only by build; redirect textual output to save it.");
    if(output is not null && Path.GetFullPath(output)==Path.GetFullPath(args[1]))throw new ArgumentException("The executable output must differ from the source file.");
    var compilation=TriadCompiler.Compile(File.ReadAllText(args[1]),args[1]);
    TriadTarget? implied=args[0] switch { "emit-native"=>TriadTarget.REBEL6,"emit-r2r"=>TriadTarget.RV32I,"emit-c" or "emit-llvm"=>TriadTarget.MacOS_ARM64,_=>null };
    if(implied is not null&&requested is not null&&implied!=requested)
        throw new ArgumentException("The emission command conflicts with --target.");
    requested??=implied;
    var selected=TriadTargets.Resolve(compilation,requested);
    TriadTargets.Validate(compilation,selected,limit);
    switch(args[0])
    {
        case "run":var value=new TirInterpreter().Run(compilation.Validated,limit);Console.WriteLine($"{(value.Type == TirType.Bool ? (value.Number.IsZero ? "false" : "true") : value.Number.ToString())} : {value.Type}");break;
        case "check":Console.WriteLine("TRIAD and generated TIR validated.");break;
        case "emit-tir":Console.Write(compilation.TirText);break;
        case "emit-c":Console.Write(MacOSArm64Backend.EmitC(compilation.Validated,limit));break;
        case "emit-llvm":Console.Write(MacOSArm64Backend.EmitLlvm(compilation.Validated,limit));break;
        case "build":
            if(selected!=TriadTarget.MacOS_ARM64)throw new NotSupportedException("build currently requires the MacOS_ARM64 target (in source or --target).");
            MacOSArm64Backend.Build(compilation.Validated,output!,limit);
            Console.WriteLine($"Built {Path.GetFullPath(output!)} for MacOS_ARM64.");break;
        case "emit-asm":
        case "emit-native":
        case "emit-r2r":Console.Write(TriadTargets.EmitAssembly(compilation,selected,limit));break;
    }
    return 0;
}
catch(Exception e) when(e is TriadException or TirValidationException or ArgumentException or FormatException or NotSupportedException or IOException or System.ComponentModel.Win32Exception)
{Console.Error.WriteLine(e.Message);return 2;}
catch(Exception e) when(e is OverflowException or DivideByZeroException or ExecutionLimitExceededException or InvalidToleranceException)
{Console.Error.WriteLine(e.Message);return 1;}
