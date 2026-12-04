using Triad.Tir;

namespace Triad.Language;

public enum TriadTarget { REBEL6, RV32I, MacOS_ARM64 }

public static class TriadTargets
{
    public static bool TryParse(string name, out TriadTarget target)
    {
        target=default;
        if(name=="REBEL6"){target=TriadTarget.REBEL6;return true;}
        if(name=="RV32I"){target=TriadTarget.RV32I;return true;}
        if(name=="MacOS_ARM64"){target=TriadTarget.MacOS_ARM64;return true;}
        return false;
    }

    public static TriadTarget? Resolve(Compilation compilation,TriadTarget? requested=null)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        if(requested is not null && compilation.Target is not null && requested!=compilation.Target)
            throw new ArgumentException($"Requested target {requested} conflicts with source target {compilation.Target}.");
        var target=requested??compilation.Target;
        if(target is not null&&!Enum.IsDefined(target.Value))throw new ArgumentException("Unknown target.");
        return target;
    }
    // Validation is toolchain-independent. Native compilation is explicit.
    public static void Validate(Compilation compilation,TriadTarget? requested=null,int maxInstructions=100_000)
    {
        var target=Resolve(compilation,requested);
        if(target==TriadTarget.MacOS_ARM64)
        {
            if(NativeAotBackend.RequiresNativeAot(compilation.Validated))_=NativeAotBackend.EmitCSharp(compilation.Validated,maxInstructions);
            else _=MacOSArm64Backend.EmitC(compilation.Validated,maxInstructions);
        }
        else if(target is not null)_=EmitAssembly(compilation,target,maxInstructions);
    }
    public static string EmitAssembly(Compilation compilation,TriadTarget? requested=null,int maxInstructions=100_000)
    {
        var target=Resolve(compilation,requested)??throw new ArgumentException("Assembly emission requires @target(Name); or --target REBEL6|RV32I|MacOS_ARM64.");
        try
        {
            return target switch
            {
                TriadTarget.REBEL6=>NativeRebel6Backend.Emit(compilation.Validated,maxInstructions),
                TriadTarget.RV32I=>R2RBackend.Emit(compilation.Validated,maxInstructions),
                TriadTarget.MacOS_ARM64=>MacOSArm64Backend.EmitAssembly(compilation.Validated,maxInstructions),
                _=>throw new ArgumentException("Unknown target.")
            };
        }
        catch(NotSupportedException e)
        {
            throw new NotSupportedException($"Target {target}: {e.Message}",e);
        }
    }
}
