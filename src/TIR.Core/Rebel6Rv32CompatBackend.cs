namespace Triad.Tir;

public sealed record Rebel6CompatArtifact(string Assembly,TirValue? ExpectedValue,bool ExpectedOverflow,bool ExpectedExecutionLimit=false,int ExpectedTrapStatus=0)
{
    public int ExpectedStatus=>ExpectedTrapStatus!=0?ExpectedTrapStatus:ExpectedExecutionLimit?2:ExpectedOverflow?1:0;
}

public static class Rebel6Rv32CompatBackend
{
    public static string Emit(TirProgram program,int maxInstructions=100_000)=>Compile(TirValidator.Validate(program),maxInstructions).Assembly;
    public static string Emit(ValidatedProgram program,int maxInstructions=100_000)=>Compile(program,maxInstructions).Assembly;
    public static Rebel6CompatArtifact Compile(ValidatedProgram validated,int maxInstructions=100_000)
    {
        // Validate capabilities/allocation before running the reference oracle.
        _=Rv32Emitter.Emit(validated,maxInstructions);
        TirValue? expected=null;int status=0;
        try{expected=new TirInterpreter().Run(validated,maxInstructions);}
        catch(OverflowException){status=1;}
        catch(ExecutionLimitExceededException){status=2;}
        catch(InvalidToleranceException){status=3;}
        catch(InvalidRangeException){status=4;}
        catch(DigitTrapException e){status=e.Code=="InvalidDigitCount"?5:6;}
        catch(DivideByZeroException){status=7;}
        catch(InvalidEnumValueException){status=13;}
        var artifact=new Rebel6CompatArtifact("",expected,status==1,status==2,status);
        return artifact with {Assembly=Rv32Emitter.Emit(validated,maxInstructions,artifact)};
    }
}
