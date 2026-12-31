using Triad.Language;
using Triad.Tir;

// Compatibility tool: compile TRIAD source to validated TIR, emit RV32I
// assembly for R2R and report the reference result or expected trap.
// Actual REBEL-6 execution is a separate verification step.
if(args.Length is <2 or >3)
{
    Console.Error.WriteLine("Usage: Rebel6Compat input.triad output.s [max-steps]");return 2;
}
try
{
    string input=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);
    if(!string.Equals(Path.GetExtension(output),".s",StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException("Output must be an .s assembly file.");
    if(string.Equals(input,output,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Input and output must differ.");
    int maxSteps=100_000;
    if(args.Length==3 && (!int.TryParse(args[2],out maxSteps)||maxSteps is <1 or >1_000_000))throw new ArgumentException("max-steps must be 1..1,000,000.");
    var compilation=TriadCompiler.CompileFile(input);
    if(compilation.Target is not null && compilation.Target!=TriadTarget.RV32I)
        throw new ArgumentException("Compatibility emission requires an unannotated source or @target(RV32I).");
    var artifact=Rebel6Rv32CompatBackend.Compile(compilation.Validated,maxSteps);
    File.WriteAllText(output,artifact.Assembly);
    Console.WriteLine(artifact.ExpectedExecutionLimit?$"Reference outcome: execution limit of {maxSteps} TIR steps (expected trap).":artifact.ExpectedOverflow?"Reference outcome: checked integer overflow (expected trap).":artifact.ExpectedStatus!=0?$"Reference outcome: runtime trap status {artifact.ExpectedStatus} (expected trap).":artifact.ExpectedValue!.Value.Type==TirType.Void?"Reference result: void":$"Reference result: {artifact.ExpectedValue!.Value.DisplayValue()}");
    Console.WriteLine($"Wrote {output}");return 0;
}
catch(Exception e) when(e is TriadException or TirValidationException or NotSupportedException or ArgumentException or IOException or UnauthorizedAccessException)
{Console.Error.WriteLine(e.Message);return 2;}
