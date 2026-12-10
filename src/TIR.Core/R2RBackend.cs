namespace Triad.Tir;

/// <summary>Shared RV32I emission with the standalone program wrapper; no interpreter execution.</summary>
public static class R2RBackend
{
    public static string Emit(TirProgram program,int maxInstructions=100_000)=>Emit(TirValidator.Validate(program),maxInstructions);
    public static string Emit(ValidatedProgram program,int maxInstructions=100_000)=>Rv32Emitter.Emit(program,maxInstructions);
}
