namespace Triad.Tir;

/// <summary>Shared RV32I emission with the standalone program wrapper; no interpreter execution.</summary>
public static class R2RBackend
{
    /// <summary>
    /// Validate TIR and emit the bounded RV32I assembly dialect consumed by the R2R
    /// translation path.
    /// </summary>
    public static string Emit(TirProgram program,int maxInstructions=100_000,long maxCells=6_384,long maxAllocations=10_000)=>
        Emit(TirValidator.Validate(program),maxInstructions,maxCells,maxAllocations);
    /// <summary>
    /// Delegate validated TIR to the shared RV32I emitter using the requested execution and
    /// allocation limits.
    /// </summary>
    public static string Emit(ValidatedProgram program,int maxInstructions=100_000,long maxCells=6_384,long maxAllocations=10_000)=>
        Rv32Emitter.Emit(program,maxInstructions,maxCells:maxCells,maxAllocations:maxAllocations);

    /// <summary>Experimental scalar register entry, not an invocation of R2R.</summary>
    public static string EmitRegisterEntry(ValidatedProgram program,int maxInstructions=100_000)=>
        Rv32Emitter.Emit(program,maxInstructions,registerEntry:true);
}
