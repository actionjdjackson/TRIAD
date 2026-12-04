using Triad.Tir;

namespace Triad.Language;

public enum TriadTarget { REBEL6, RV32I }

public static class TriadTargets
{
    public static bool TryParse(string name, out TriadTarget target)
    {
        target=default;
        if(name=="REBEL6"){target=TriadTarget.REBEL6;return true;}
        if(name=="RV32I"){target=TriadTarget.RV32I;return true;}
        return false;
    }

    // Use the emitter itself for capability checks, including register/branch limits.
    // Target selection never rewrites arithmetic or relaxes checked semantics.
    public static string EmitAssembly(Compilation compilation, TriadTarget? requested=null, int maxInstructions=100_000)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        if(requested is not null && compilation.Target is not null && requested!=compilation.Target)
            throw new ArgumentException($"Requested target {requested} conflicts with source target {compilation.Target}.");
        var target=requested??compilation.Target??throw new ArgumentException("Assembly emission requires @target(Name); or --target REBEL6|RV32I.");
        try
        {
            return target switch
            {
                TriadTarget.REBEL6=>NativeRebel6Backend.Emit(compilation.Validated,maxInstructions),
                TriadTarget.RV32I=>R2RBackend.Emit(compilation.Validated,maxInstructions),
                _=>throw new ArgumentException("Unknown target.")
            };
        }
        catch(NotSupportedException e)
        {
            throw new NotSupportedException($"Target {target}: {e.Message}",e);
        }
    }
}
