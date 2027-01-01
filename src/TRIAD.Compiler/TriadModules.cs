namespace Triad.Language;

/// <summary>
/// File-based compilation entry points and explicit source-module dependency loading.
/// </summary>
public static partial class TriadCompiler
{
    /// <summary>Compile an entry file and explicitly imported sibling Name.triad files.</summary>
    /// <param name="path">Entry TRIAD file path, resolved to an absolute path.</param>
    /// <returns>Compilation of the entry and its explicitly imported sibling modules.</returns>
    /// <exception cref="IOException">Reading the entry file fails.</exception>
    public static Compilation CompileFile(string path)
    {
        string fullPath=Path.GetFullPath(path),directory=Path.GetDirectoryName(fullPath)!;
        return Compile(File.ReadAllText(fullPath),fullPath,
            name=>File.ReadAllText(Path.Combine(directory,name+".triad")));
    }

    /// <summary>Compile an entry file and sibling modules with experimental growing push.</summary>
    /// <param name="path">Entry file path.</param>
    /// <param name="policy">Fixed-factor growable append lowering policy.</param>
    /// <returns>Compilation using the selected growth factor, bulk string mutation disabled.</returns>
    public static Compilation CompileFileWithGrowingPush(string path, ArrayGrowthPolicy policy) =>
        CompileFileWithGrowingPush(path, policy, false);

    /// <summary>
    /// Read an entry file and sibling imports with the selected growth policy and optional
    /// bulk string-array mutation.
    /// </summary>
    /// <param name="path">Entry file path.</param>
    /// <param name="policy">Fixed-factor growable append lowering policy.</param>
    /// <param name="enableStringArrayBulkMutation">Whether to enable bulk string-array mutations.</param>
    /// <returns>Compilation of the entry and resolved sibling modules.</returns>
    public static Compilation CompileFileWithGrowingPush(string path, ArrayGrowthPolicy policy, bool enableStringArrayBulkMutation)
    {
        string fullPath=Path.GetFullPath(path),directory=Path.GetDirectoryName(fullPath)!;
        return CompileWithGrowingPush(File.ReadAllText(fullPath),policy,enableStringArrayBulkMutation,fullPath,
            name=>File.ReadAllText(Path.Combine(directory,name+".triad")));
    }

    /// <summary>
    /// Read an entry file using adaptive push lowering with the default bulk-mutation
    /// setting.
    /// </summary>
    /// <param name="path">Entry file path.</param>
    /// <returns>Compilation with adaptive growth and bulk string mutation disabled.</returns>
    public static Compilation CompileFileWithAdaptivePush(string path) =>
        CompileFileWithAdaptivePush(path, false);

    /// <summary>
    /// Resolve sibling module text from the entry directory and enable the requested
    /// adaptive/bulk mutation profile.
    /// </summary>
    /// <param name="path">Entry file path.</param>
    /// <param name="enableStringArrayBulkMutation">Whether to enable bulk string-array mutation.</param>
    /// <returns>Compilation with the selected adaptive lowering profile.</returns>
    public static Compilation CompileFileWithAdaptivePush(string path, bool enableStringArrayBulkMutation)
    {
        string fullPath=Path.GetFullPath(path),directory=Path.GetDirectoryName(fullPath)!;
        return CompileWithAdaptivePush(File.ReadAllText(fullPath),enableStringArrayBulkMutation,fullPath,
            name=>File.ReadAllText(Path.Combine(directory,name+".triad")));
    }

    /// <summary>
    /// Compiler-session module graph, active defining-module context and qualified-name
    /// resolution.
    /// </summary>
    private sealed partial class Compiler
    {
        private Compiler? activeModule;
        /// <summary>
        /// Currently active defining module, falling back to the root compiler session.
        /// </summary>
        private Compiler Context=>activeModule??this;
        private readonly List<Token> importDeclarations=[];
        private readonly Dictionary<string,Compiler> imports=new(StringComparer.Ordinal);

        /// <summary>
        /// Flatten qualified declaration/member names while leaving property accesses on
        /// in-scope local values as receiver expressions.
        /// </summary>
        /// <param name="expression">Parsed member syntax potentially representing a qualified name.</param>
        /// <param name="env">Current bindings used to distinguish local receiver access.</param>
        /// <returns>Flattened qualified name where possible, otherwise the original access tree.</returns>
        private Expr QualifiedMember(Expr expression,Dictionary<string,Binding> env)
        {
            // Flatten qualified names such as Direction.one and Chemistry.Direction.one.
            // Do not flatten property accesses on an in-scope local value.
            if(expression.At.Text.StartsWith(".",StringComparison.Ordinal) &&
               expression.Left is not null)
            {
                var receiver=QualifiedMember(expression.Left,env);
                if(receiver.Left is null && receiver.Right is null && receiver.Arguments is null &&
                   receiver.Choices is null && !IsTextLiteral(receiver.At) &&
                   !env.ContainsKey(receiver.At.Text) &&
                   !char.IsAsciiDigit(receiver.At.Text[0]))
                    return expression with {At=expression.At with {Text=receiver.At.Text+expression.At.Text},Left=null};
            }
            return expression;
        }

        // Preload dependencies before parsing declarations so imported enum types
        // are available in parameter and return type annotations.
        /// <summary>
        /// Scan the token stream at brace depth zero for explicit imports before full
        /// declaration parsing.
        /// </summary>
        /// <returns>Tokens following top-level import keywords.</returns>
        private IEnumerable<Token> ScanImports()
        {
            int braces=0;
            for(int i=0;i<tokens.Count-1;i++)
            {
                string text=tokens[i].Text;
                if(braces==0 && text=="import" && i+1<tokens.Count-1)
                    yield return tokens[i+1];
                if(text=="{")braces++;
                else if(text=="}")braces--;
            }
        }

        /// <summary>
        /// Load explicitly imported modules through the supplied resolver and establish their
        /// dependency order before declaration parsing.
        /// </summary>
        /// <param name="resolver">Optional callback resolving a module name to source text.</param>
        /// <returns>Loaded compiler modules in the traversal order used for declaration preparation.</returns>
        /// <exception cref="TriadException">Import resolution, depth, file count or cycle validation fails.</exception>
        private List<Compiler> LoadModules(Func<string,string>? resolver)
        {
            var all=new List<Compiler>();
            var loaded=new Dictionary<string,Compiler>(StringComparer.Ordinal);
            var visiting=new HashSet<string>(StringComparer.Ordinal);
            string rootName=Path.GetFileNameWithoutExtension(source);
            loaded[rootName]=this;
            // Visit an imported module with depth and cycle checks, reuse already loaded
            // modules, and make its declarations available before a dependent module is
            // parsed.
            void Visit(string name,Compiler module,int depth)
            {
                if(depth>32)throw module.Error(module.Current,"Import depth exceeds 32.");
                visiting.Add(name);all.Add(module);
                
                foreach(var declaration in module.ScanImports())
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
                        dependency=new Compiler(text,moduleSource) { ArrayIdentities = ArrayIdentities };loaded.Add(imported,dependency);
                        Visit(imported,dependency,depth+1);
                    }
                    if(module.imports.ContainsKey(imported))
                        throw module.Error(declaration,$"Duplicate import '{imported}'.");
                    module.imports.Add(imported,dependency);
                }
                module.ParseDeclarations();

                // Imported modules cannot select the compilation target.
                // Check after parsing, when module.target is populated.
                if (module != this && module.target is not null)
                    throw module.Error(
                        module.tokens[0],
                        "@target belongs in the entry file, not an imported module.");

                visiting.Remove(name);

            }
            Visit(rootName,this,0);
            // A sized buffer can flow across function and module boundaries.
            if(all.Any(m=>m.capacitySyntax))
                foreach(var module in all)module.capacitySyntax=true;
            return all;
        }
    }
}
