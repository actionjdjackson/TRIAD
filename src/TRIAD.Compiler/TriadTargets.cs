using Triad.Tir;

namespace Triad.Language;

/// <summary>
/// Source-selectable backend targets; the enum identifies lowering paths rather than
/// execution or hardware guarantees.
/// </summary>
public enum TriadTarget { REBEL6, RV32I, MacOS_ARM64 }

/// <summary>
/// Resolve source/command-line target selection and dispatch validated compilations to
/// target-specific emission and capability checks.
/// </summary>
public static class TriadTargets
{
    /// <summary>
    /// Parse an exact supported target name without accepting arbitrary numeric enum values.
    /// </summary>
    /// <param name="name">Exact case-sensitive source or command-line target name.</param>
    /// <param name="target">Parsed target on success; default enum value otherwise.</param>
    /// <returns>True only for a recognized target spelling.</returns>
    public static bool TryParse(string name, out TriadTarget target)
    {
        target=default;
        if(name=="REBEL6"){target=TriadTarget.REBEL6;return true;}
        if(name=="RV32I"){target=TriadTarget.RV32I;return true;}
        if(name=="MacOS_ARM64"){target=TriadTarget.MacOS_ARM64;return true;}
        return false;
    }

    /// <summary>
    /// Resolve the requested target against any source annotation, rejecting conflicts and
    /// unknown enumeration values; null retains portable compilation.
    /// </summary>
    /// <param name="compilation">Compilation carrying an optional source target annotation.</param>
    /// <param name="requested">Optional externally selected target.</param>
    /// <returns>Resolved target, or null for portable TIR.</returns>
    /// <exception cref="ArgumentException">The target is unknown or conflicts with the source annotation.</exception>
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
    /// <summary>
    /// Check whether the validated compilation can be emitted for its resolved target without
    /// building or running a native executable.
    /// </summary>
    /// <param name="compilation">Validated compilation to check.</param>
    /// <param name="requested">Optional command-line target override, subject to source annotation agreement.</param>
    /// <param name="maxInstructions">Instruction budget passed to the selected emission backend.</param>
    /// <exception cref="NotSupportedException">The selected backend cannot emit the validated program.</exception>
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
    /// <summary>
    /// Request assembly from the selected backend and wrap unsupported-feature diagnostics
    /// with the target name.
    /// </summary>
    /// <param name="compilation">Validated compilation to lower.</param>
    /// <param name="requested">Optional externally selected target.</param>
    /// <param name="maxInstructions">Instruction budget passed to the selected backend.</param>
    /// <returns>Target-specific assembly text; emission alone does not establish execution equivalence.</returns>
    /// <exception cref="ArgumentException">No target is specified, the target is unknown or source and requested targets conflict.</exception>
    /// <exception cref="NotSupportedException">The selected backend does not support the program.</exception>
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
