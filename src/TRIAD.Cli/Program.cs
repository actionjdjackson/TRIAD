using Triad.Language;
using Triad.Tir;

if(args.Length is <2 or >5 || args[0] is not ("run" or "check" or "emit-tir" or "emit-asm" or "emit-native" or "emit-r2r"))
{
    Console.Error.WriteLine("Usage: triad run|check|emit-tir|emit-asm|emit-native|emit-r2r file.triad [max-steps] [--target REBEL6|RV32I]");
    return 2;
}
try
{
    int limit=100_000;
    TriadTarget? requested=null;
    bool hasLimit=false;
    for(int i=2;i<args.Length;i++)
    {
        if(args[i]=="--target")
        {
            if(requested is not null||++i>=args.Length||!TriadTargets.TryParse(args[i],out var parsed))
                throw new ArgumentException("Specify --target REBEL6|RV32I exactly once.");
            requested=parsed;
        }
        else
        {
            if(hasLimit||!int.TryParse(args[i],out limit))throw new ArgumentException("max-steps must be a positive 32-bit integer.");
            hasLimit=true;
        }
    }
    if(limit<1)throw new ArgumentException("max-steps must be positive.");
    var compilation=TriadCompiler.Compile(File.ReadAllText(args[1]),args[1]);
    TriadTarget? legacy=args[0] switch { "emit-native"=>TriadTarget.REBEL6,"emit-r2r"=>TriadTarget.RV32I,_=>null };
    if(legacy is not null&&requested is not null&&legacy!=requested)
        throw new ArgumentException("The emission command conflicts with --target.");
    requested??=legacy;
    string? assembly=null;
    if(requested is not null||args[0]=="emit-asm")assembly=TriadTargets.EmitAssembly(compilation,requested,limit);
    switch(args[0])
    {
        case "run":var value=new TirInterpreter().Run(compilation.Validated,limit);Console.WriteLine($"{(value.Type == TirType.Bool ? (value.Number.IsZero ? "false" : "true") : value.Number.ToString())} : {value.Type}");break;
        case "check":Console.WriteLine("TRIAD and generated TIR validated.");break;
        case "emit-tir":Console.Write(compilation.TirText);break;
        case "emit-asm":
        case "emit-native":
        case "emit-r2r":Console.Write(assembly);break;
    }
    return 0;
}
catch(Exception e) when(e is TriadException or TirValidationException or ArgumentException or FormatException or NotSupportedException or IOException)
{Console.Error.WriteLine(e.Message);return 2;}
catch(Exception e) when(e is OverflowException or DivideByZeroException or ExecutionLimitExceededException or InvalidToleranceException)
{Console.Error.WriteLine(e.Message);return 1;}
