using Triad.Language;
using Triad.Tir;

if(args.Length is <2 or >3 || args[0] is not ("run" or "check" or "emit-tir" or "emit-native" or "emit-r2r"))
{
    Console.Error.WriteLine("Usage: triad run|check|emit-tir|emit-native|emit-r2r file.triad [max-steps]");
    return 2;
}
try
{
    int limit=100_000;
    if(args.Length==3 && !int.TryParse(args[2],out limit))throw new ArgumentException("max-steps must be a positive 32-bit integer.");
    if(limit<1)throw new ArgumentException("max-steps must be positive.");
    var compilation=TriadCompiler.Compile(File.ReadAllText(args[1]),args[1]);
    switch(args[0])
    {
        case "run":var value=new TirInterpreter().Run(compilation.Validated,limit);Console.WriteLine($"{value.Number} : {value.Type}");break;
        case "check":Console.WriteLine("TRIAD and generated TIR validated.");break;
        case "emit-tir":Console.Write(compilation.TirText);break;
        case "emit-native":Console.Write(NativeRebel6Backend.Emit(compilation.Validated,limit));break;
        case "emit-r2r":Console.Write(R2RBackend.Emit(compilation.Validated,limit));break;
    }
    return 0;
}
catch(Exception e) when(e is TriadException or TirValidationException or ArgumentException or FormatException or NotSupportedException or IOException)
{Console.Error.WriteLine(e.Message);return 2;}
catch(Exception e) when(e is OverflowException or DivideByZeroException or ExecutionLimitExceededException)
{Console.Error.WriteLine(e.Message);return 1;}
