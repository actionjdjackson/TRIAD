// Extract the real TRIAD lexer tokens for source-size comparisons, rather than approximating syntax.
// Inputs: compiler assembly path followed by source filenames. Resolve dependencies beside the assembly.
// Output: JSON mapping each input filename to token text, excluding the end-of-file sentinel.
// This reflection-based tool depends on the compiler's internal token representation.
using System.Reflection;
using System.Collections;
using System.Runtime.Loader;
using System.Text.Json;
var path = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (ctx,name) => {
    var dll=Path.Combine(Path.GetDirectoryName(path)!, name.Name+".dll");
    return File.Exists(dll)? ctx.LoadFromAssemblyPath(dll) : null;
};
var compiler = Assembly.LoadFrom(path).GetType("Triad.Language.TriadCompiler+Compiler",true)!;
var field=compiler.GetField("tokens",BindingFlags.Instance|BindingFlags.NonPublic)!;
var result=new Dictionary<string,string[]>();
foreach(var file in args.Skip(1)){
    var obj=Activator.CreateInstance(compiler,File.ReadAllText(file),file,1,1);
    var tokens=((IEnumerable)field.GetValue(obj)!).Cast<object>().Select(t=>(string)t.GetType().GetProperty("Text")!.GetValue(t)!).ToArray();
    if(tokens.Last()!="<eof>")throw new InvalidDataException(file);
    result.Add(file,tokens[..^1]);
}
Console.WriteLine(JsonSerializer.Serialize(result));
