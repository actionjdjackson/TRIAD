namespace Triad.Tir;

/// <summary>
/// Combines emitted RV32I assembly with the reference interpreter's expected result or status
/// for compatibility testing.
/// </summary>
/// <param name="Assembly">Generated RV32I assembly text.</param>
/// <param name="ExpectedValue">Reference result on successful execution, otherwise null.</param>
/// <param name="ExpectedOverflow">Whether the reference execution trapped on integer overflow.</param>
/// <param name="ExpectedExecutionLimit">Whether the reference exhausted the TIR step budget.</param>
/// <param name="ExpectedTrapStatus">Explicit reference trap status, zero if none specified.</param>
public sealed record Rebel6CompatArtifact(string Assembly,TirValue? ExpectedValue,bool ExpectedOverflow,bool ExpectedExecutionLimit=false,int ExpectedTrapStatus=0)
{
    /// <summary>
    /// Explicit nonzero trap status if supplied; otherwise budget status 2, overflow status 1,
    /// or success 0.
    /// </summary>
    public int ExpectedStatus=>ExpectedTrapStatus!=0?ExpectedTrapStatus:ExpectedExecutionLimit?2:ExpectedOverflow?1:0;
}

/// <summary>
/// Produces RV32I compatibility artifacts for execution comparisons through the R2R
/// toolchain.
/// </summary>
public static class Rebel6Rv32CompatBackend
{
    /// <summary>
    /// Validate TIR and return the compatibility artifact's RV32I assembly.
    /// </summary>
    /// <param name="program">Raw TIR to validate prior to compilation.</param>
    /// <param name="maxInstructions">Positive TIR step limit shared by oracle and guest.</param>
    /// <param name="maxCells">Cumulative cell allocation limit shared by oracle and guest.</param>
    /// <param name="maxAllocations">Cumulative allocation count limit.</param>
    /// <returns>RV32I assembly emitted alongside a reference result; no simulator invocation.</returns>
    public static string Emit(TirProgram program,int maxInstructions=100_000,long maxCells=6_384,long maxAllocations=10_000)=>
        Compile(TirValidator.Validate(program),maxInstructions,maxCells,maxAllocations).Assembly;
    /// <summary>
    /// Generate RV32I assembly from validated TIR using the compatibility oracle path.
    /// </summary>
    /// <param name="program">Validated TIR in supported RV32I subset.</param>
    /// <param name="maxInstructions">Positive instruction/terminator budget.</param>
    /// <param name="maxCells">Cumulative allocated-cell limit.</param>
    /// <param name="maxAllocations">Cumulative allocation count limit.</param>
    /// <returns>Compatibility assembly generated after reference execution.</returns>
    public static string Emit(ValidatedProgram program,int maxInstructions=100_000,long maxCells=6_384,long maxAllocations=10_000)=>
        Compile(program,maxInstructions,maxCells,maxAllocations).Assembly;
    /// <summary>
    /// Validate emission capabilities, run the reference interpreter under matching limits
    /// and generate an artifact with expected result and trap status.
    /// </summary>
    /// <param name="validated">Validated program admitted by RV32I capability checks.</param>
    /// <param name="maxInstructions">Positive instruction and terminator budget for both executions.</param>
    /// <param name="maxCells">Cumulative cell budget.</param>
    /// <param name="maxAllocations">Cumulative allocation count budget.</param>
    /// <returns>Assembly plus the interpreter's expected value or mapped trap status; does not execute the simulator.</returns>
    /// <exception cref="InvalidOperationException">Reference produces an unrecognized memory trap code.</exception>
    public static Rebel6CompatArtifact Compile(ValidatedProgram validated,int maxInstructions=100_000,
        long maxCells=6_384,long maxAllocations=10_000)
    {
        // Validate capabilities/allocation before running the reference oracle.
        _=Rv32Emitter.Emit(validated,maxInstructions,maxCells:maxCells,maxAllocations:maxAllocations);
        TirValue? expected=null;int status=0;
        try{expected=new TirInterpreter().Run(validated,maxInstructions,maxCells,maxAllocations);}
        catch(OverflowException){status=1;}
        catch(ExecutionLimitExceededException){status=2;}
        catch(InvalidToleranceException){status=3;}
        catch(InvalidRangeException){status=4;}
        catch(DigitTrapException e){status=e.Code=="InvalidDigitCount"?5:6;}
        catch(DivideByZeroException){status=7;}
        catch(MemoryTrapException e)
        {
            status=e.Code switch
            {
                "InvalidAllocationSize"=>8,
                "MemoryLimitExceeded"=>9,
                "IndexOutOfBounds"=>10,
                _=>throw new InvalidOperationException($"Unknown memory trap code '{e.Code}'.",e)
            };
        }
        catch(InvalidEnumValueException){status=13;}
        var artifact=new Rebel6CompatArtifact("",expected,status==1,status==2,status);
        return artifact with {Assembly=Rv32Emitter.Emit(validated,maxInstructions,artifact,maxCells,maxAllocations)};
    }
}
