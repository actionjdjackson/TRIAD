using System.Text.Json;
using Triad.Float;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;
// Converts a finite or special Float27 result into the pair used by the R6D comparison.
static (int,int) Pair(TernaryFloat f) =>
    (f.Kind switch
    {
        FloatKind.NaN=>0, FloatKind.PositiveInfinity=>(int)f.Format.H,
        FloatKind.NegativeInfinity=>-(int)f.Format.H, _=>(int)f.Significand
    },f.Kind==FloatKind.Finite?f.Exponent:f.Format.Emax+1);

bool optimize=args.Length==2 && args[1]=="--optimize-float27";
if(args.Length!=1 && !optimize)throw new ArgumentException("Expected manifest [--optimize-float27].");

foreach(string line in File.ReadLines(args[0]))
{
    string[] parts=line.Split(' ');
    string folder=Path.Combine(Path.GetDirectoryName(args[0])!,parts[0]);
    int budget=int.Parse(parts[1]);
    string input=File.ReadAllText(Path.Combine(folder,"input."+parts[2]));
    bool arrays=parts.Length>3 && parts[3]=="arrays";
    var p=parts[2]=="tir"?TirParser.ParseAndValidate(input):
        (arrays?TriadCompiler.CompileWithArrayIdentities(input):TriadCompiler.Compile(input)).Validated;
    File.WriteAllText(Path.Combine(folder,optimize?"optimized.tas":"native.tas"),Rebel6Float27.Emit(p,budget,arrays,optimize));
    int m=0,e=0,status=0,im=0,ie=0;
    try
    {
        var result=new TirInterpreter().Run(p,budget);
        if(result.Complex is {} z)
        {
            (m,e)=Pair(z.Real);
            (im,ie)=Pair(z.Imaginary);
        }
        else if(result.Float is {} f) (m,e)=Pair(f);
        else m=(int)result.Number;
    }
    catch(ExecutionLimitExceededException){status=2;}
    catch(OverflowException){status=1;}
    catch(MemoryTrapException ex)
    {
        status=ex.Code switch
        {
            "InvalidAllocationSize"=>8, "MemoryLimitExceeded"=>9, "IndexOutOfBounds"=>10,
            _=>throw new InvalidOperationException(ex.Code)
        };
    }
    int[] expected=parts.Length>3?[m,e,status,im,ie]:[m,e,status];
    File.WriteAllText(Path.Combine(folder,"oracle.json"),JsonSerializer.Serialize(expected));
}
