namespace Triad.Language;

public static partial class TriadCompiler
{
    /// <summary>Compile an entry file and explicitly imported sibling Name.triad files.</summary>
    public static Compilation CompileFile(string path)
    {
        string fullPath=Path.GetFullPath(path),directory=Path.GetDirectoryName(fullPath)!;
        return Compile(File.ReadAllText(fullPath),fullPath,
            name=>File.ReadAllText(Path.Combine(directory,name+".triad")));
    }

    private sealed partial class Compiler
    {
        private Compiler? activeModule;
        private Compiler Context=>activeModule??this;
        private readonly List<Token> importDeclarations=[];
        private readonly Dictionary<string,Compiler> imports=new(StringComparer.Ordinal);

        private Expr QualifiedCall(Expr expression,Dictionary<string,Binding> env)
        {
            // An in-scope value is a receiver; an otherwise bare name denotes a module.
            if(expression.At.Text.StartsWith(".",StringComparison.Ordinal) && expression.Arguments is not null &&
                expression.Left is {Left:null,Right:null,Arguments:null,Choices:null} receiver &&
                !IsTextLiteral(receiver.At) && !env.ContainsKey(receiver.At.Text))
                return expression with {At=expression.At with {Text=receiver.At.Text+expression.At.Text},Left=null};
            return expression;
        }

        private List<Compiler> LoadModules(Func<string,string>? resolver)
        {
            var all=new List<Compiler>();
            var loaded=new Dictionary<string,Compiler>(StringComparer.Ordinal);
            var visiting=new HashSet<string>(StringComparer.Ordinal);
            string rootName=Path.GetFileNameWithoutExtension(source);
            loaded[rootName]=this;
            void Visit(string name,Compiler module,int depth)
            {
                if(depth>32)throw module.Error(module.Current,"Import depth exceeds 32.");
                visiting.Add(name);all.Add(module);module.ParseDeclarations();
                if(module!=this&&module.target is not null)
                    throw module.Error(module.tokens[0],"@target belongs in the entry file, not an imported module.");
                foreach(var declaration in module.importDeclarations)
                {
                    string imported=declaration.Text;
                    if(visiting.Contains(imported))throw module.Error(declaration,$"Circular import involving '{imported}'.");
                    if(!loaded.TryGetValue(imported,out var dependency))
                    {
                        if(resolver is null)throw module.Error(declaration,"Imports require CompileFile or an explicit module resolver.");
                        if(loaded.Count>=64)throw module.Error(declaration,"A program may contain at most 64 source files.");
                        string text;
                        try {text=resolver(imported);}
                        catch(Exception error) when(error is IOException or UnauthorizedAccessException or KeyNotFoundException)
                        {throw module.Error(declaration,$"Cannot load module '{imported}': {error.Message}");}
                        if(text is null)throw module.Error(declaration,$"Cannot load module '{imported}'.");
                        string moduleSource=Path.Combine(Path.GetDirectoryName(source)??"",imported+".triad");
                        dependency=new Compiler(text,moduleSource);loaded.Add(imported,dependency);
                        Visit(imported,dependency,depth+1);
                    }
                    module.imports.Add(imported,dependency);
                }
                visiting.Remove(name);
            }
            Visit(rootName,this,0);
            return all;
        }
    }
}
