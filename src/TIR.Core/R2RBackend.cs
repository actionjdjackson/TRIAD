namespace Triad.Tir;

/// <summary>Shared RV32I emission with the standalone program wrapper; no interpreter execution.</summary>
public static class R2RBackend
{
    /// <summary>
    /// Validate TIR and emit the bounded RV32I assembly dialect consumed by the R2R
    /// translation path.
    /// </summary>
    /// <param name="program">Unvalidated single-entry TIR program.</param>
    /// <param name="maxInstructions">Positive guest TIR instruction/terminator budget.</param>
    /// <param name="maxCells">Cumulative guest allocation cell budget, subject to RV32I limits.</param>
    /// <param name="maxAllocations">Cumulative guest allocation count budget.</param>
    /// <returns>Standalone RV32I assembly text, not a translated or executed REBEL-6 program.</returns>
    public static string Emit(TirProgram program,int maxInstructions=100_000,long maxCells=6_384,long maxAllocations=10_000)=>
        Emit(TirValidator.Validate(program),maxInstructions,maxCells,maxAllocations);
    /// <summary>
    /// Delegate validated TIR to the shared RV32I emitter using the requested execution and
    /// allocation limits.
    /// </summary>
    /// <param name="program">Validated TIR restricted to the shared emitter's supported subset.</param>
    /// <param name="maxInstructions">Positive TIR step budget embedded in the wrapper.</param>
    /// <param name="maxCells">Cumulative allocation cell limit for the emitted runtime.</param>
    /// <param name="maxAllocations">Cumulative allocation count limit.</param>
    /// <returns>RV32I assembly in the R2R-compatible dialect.</returns>
    public static string Emit(ValidatedProgram program,int maxInstructions=100_000,long maxCells=6_384,long maxAllocations=10_000)=>
        Rv32Emitter.Emit(program,maxInstructions,maxCells:maxCells,maxAllocations:maxAllocations);

    /// <summary>Experimental scalar register entry, not an invocation of R2R.</summary>
    /// <param name="program">Validated bounded scalar register-entry program.</param>
    /// <param name="maxInstructions">Positive guest TIR step budget.</param>
    /// <returns>Experimental TABI RV32I assembly; caller supplies arguments, not an interpreter oracle.</returns>
    public static string EmitRegisterEntry(ValidatedProgram program,int maxInstructions=100_000)=>
        Rv32Emitter.Emit(program,maxInstructions,registerEntry:true);
}
