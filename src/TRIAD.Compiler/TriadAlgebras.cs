using Triad.Tir;

namespace Triad.Language;

/// <summary>
/// Algebra selection, declaration parsing and bounded function expansion for the TRIAD
/// frontend.
/// </summary>
public static partial class TriadCompiler
{
    /// <summary>
    /// Declared function parameter with its source name, lowered TIR type and optional
    /// nominal or protocol constraints.
    /// </summary>
    /// <param name="Name">Source parameter name.</param>
    /// <param name="Type">Lowered static type.</param>
    /// <param name="Nominal">Optional nominal enum identity.</param>
    /// <param name="Constraint">Optional protocol constraint.</param>
    private sealed record Parameter(string Name,TirType Type,EnumDefinition? Nominal = null,ProtocolDefinition? Constraint = null);
    /// <summary>
    /// Compiler-side callable definition retaining syntax, signature, lexical
    /// algebra/rounding context, owner, mutability, visibility and specialization metadata.
    /// </summary>
    /// <param name="At">Source token for location-aware diagnostics.</param>
    /// <param name="Name">Local function or operator name.</param>
    /// <param name="Parameters">Ordered signature, including self where applicable.</param>
    /// <param name="ReturnType">Declared result type or void.</param>
    /// <param name="Body">Parsed statement body.</param>
    /// <param name="Algebra">Defining lexical algebra name.</param>
    /// <param name="Override">Whether an operator explicitly overrides an inherited definition.</param>
    /// <param name="Rounding">Defining rounding mode.</param>
    /// <param name="Public">Whether the declaration is exported.</param>
    /// <param name="ReturnNominal">Optional nominal enum result identity.</param>
    /// <param name="Mutating">Whether the receiver is updated by the call.</param>
    /// <param name="Static">Whether the member is invoked on its type rather than an instance.</param>
    /// <param name="Computed">Whether the member is a computed property.</param>
    /// <param name="Initializer">Whether the method implements a struct initializer.</param>
    private sealed record Function(Token At,string Name,Parameter[] Parameters,TirType ReturnType,
        List<Statement> Body,string Algebra,bool Override=false,string Rounding="evenrank", bool Public=false,EnumDefinition? ReturnNominal=null, bool Mutating=false, bool Static=false, bool Computed=false, bool Initializer=false)
    {
        /// <summary>
        /// Defining compiler module used for imports and private-name resolution during
        /// expansion.
        /// </summary>
        public Compiler Owner { get; init; } = null!;
        /// <summary>
        /// Declared generic type parameters and their protocol constraints.
        /// </summary>
        public GenericTypeParameter[] TypeParameters { get; init; }=[];
        /// <summary>
        /// Optional source-level constraint on the returned type parameter.
        /// </summary>
        public ProtocolDefinition? ReturnConstraint { get; init; }
        /// <summary>
        /// Whether the function has already been specialized to concrete types.
        /// </summary>
        public bool GenericSpecialization { get; init; }
    }
    /// <summary>
    /// Identifies an overload by operator spelling, operand count and exact target type.
    /// </summary>
    /// <param name="Symbol">Source operator spelling.</param>
    /// <param name="Arity">Operand count.</param>
    /// <param name="Type">Exact operand target type.</param>
    private sealed record OperatorKey(string Symbol,int Arity,TirType Type);
    /// <summary>
    /// A named algebra declaration with an optional parent and type-specific operator
    /// implementations.
    /// </summary>
    /// <param name="At">Source declaration token.</param>
    /// <param name="Name">Name used in lexical algebra selection.</param>
    /// <param name="Parent">Parent algebra name, or null for no parent.</param>
    /// <param name="Type">Type targeted by this algebra.</param>
    /// <param name="Operators">Explicit operator implementations keyed by spelling, arity and type.</param>
    private sealed record Algebra(Token At,string Name,string? Parent,TirType Type,
        Dictionary<OperatorKey,Function> Operators);

    /// <summary>
    /// Compilation-session state for functions, lexical operator resolution and inlining.
    /// </summary>
    private sealed partial class Compiler
    {
        private readonly List<Statement> topLevelStatements=[];
        private string entryAlgebra="std",entryRounding="evenrank";
        private readonly Dictionary<string,Function> functions=new(StringComparer.Ordinal);
        private readonly Dictionary<string,TypedConstant> constants=new(StringComparer.Ordinal);
        private readonly Dictionary<string,Algebra> algebras=new(StringComparer.Ordinal);
        private readonly Dictionary<string,EnumDefinition> enums=new(StringComparer.Ordinal);
        private readonly Dictionary<string,ProtocolDefinition> protocols=new(StringComparer.Ordinal);
        private readonly HashSet<Function> expanding=[];
        private string activeAlgebra="std";
        private string activeRounding="evenrank";
        private TriadTarget? target;
        private Block? returnJoin;
        private int work;
        private readonly List<(string Name,Token At)> moduleAnnotations=[];

        /// <summary>
        /// Charge a compilation work unit for emitted instructions/blocks and definition
        /// checking; reject runaway expansion independently of guest execution budgets.
        /// </summary>
        private void Work()
        {
            if(++work>100_000)throw Error(Current,"Compilation expansion exceeds 100,000 instructions/blocks, including definition checking.");
        }
        /// <summary>
        /// Parse a declaration annotation and normalize accepted rounding names to TIR
        /// tokens; reject unsupported or misplaced annotations.
        /// </summary>
        /// <returns>Parsed annotation name and normalized argument.</returns>
        private (string Kind,string Value) Annotation()
        {
            Expect("@");var name=Take();
            if(name.Text is not ("algebra" or "rounding" or "derive"))throw Error(name,$"Unknown attribute '@{name.Text}'. Expected @algebra(Name), @rounding(Mode), or @derive(equality); @target is file-level only.");
            Expect("(");var value=Name();Expect(")");
            if(name.Text=="algebra")return (name.Text,value.Text);
            if(name.Text=="derive")
            {
                if(value.Text!="equality")throw Error(value,"Unknown derivation; expected equality.");
                return (name.Text,value.Text);
            }
            return (name.Text,value.Text switch
            {
                "evenRank"=>"evenrank",
                "nearestTiesTowardZero"=>"towardzero",
                _=>throw Error(value,"Unknown rounding mode; expected evenRank or nearestTiesTowardZero.")
            });
        }
        /// <summary>
        /// Parse positional parameter names and types, preserving nominal identity and
        /// rejecting duplicate names.
        /// </summary>
        /// <returns>Ordered parameter signature with source names and nominal types.</returns>
        private Parameter[] Parameters()
        {
            Expect("(");var result=new List<Parameter>();
            if(!Match(")"))
            {
                do
                {
                    var name=Name();Expect(":");var type=Type(out var nominal);
                    if(result.Any(p=>p.Name==name.Text))throw Error(name,"Duplicate parameter name.");
                    result.Add(new(name.Text,type,nominal));
                }while(Match(","));
                Expect(")");
            }
            return result.ToArray();
        }
        /// <summary>
        /// Parse module-level imports, attributes, constants, declarations and executable
        /// statements; record callable ownership and lexical defaults before lowering.
        /// </summary>
        private void ParseDeclarations()
        {
            string moduleAlgebra="std",moduleRounding="evenrank";
            string? implicitAlgebra=null,implicitRounding=null;
            while(Current.Text!="<eof>")
            {
                string? annotation=null,rounding=null,derivation=null;
                bool fileDefault=false;
                if(Match("import"))
                {
                    var name=Name();EndStatement();
                    if(importDeclarations.Any(t=>t.Text==name.Text))throw Error(name,$"Duplicate import '{name.Text}'.");
                    importDeclarations.Add(name);continue;
                }
                if(Current.Text=="@" && tokens[position+1].Text=="target")
                {
                    var at=Take();Take();Expect("(");var name=Name();Expect(")");EndStatement();
                    if(topLevelStatements.Count!=0||functions.Count!=0||algebras.Count!=0||constants.Count!=0||enums.Count!=0||structs.Count!=0||protocols.Count!=0)throw Error(at,"@target must precede all function and algebra declarations.");
                    if(target is not null)throw Error(at,"Only one @target declaration is allowed per file.");
                    if(!TriadTargets.TryParse(name.Text,out var parsed))throw Error(name,"Unknown target; expected REBEL6, RV32I or MacOS_ARM64.");
                    target=parsed;continue;
                }
                while(Current.Text=="@")
                {
                    var at=Current;var attribute=Annotation();
                    if(Match(";"))
                    {
                        if(annotation is not null||rounding is not null||derivation is not null)throw Error(at,"File defaults cannot follow pending declaration attributes.");
                        if(topLevelStatements.Count!=0)throw Error(at,"File defaults must precede executable top-level statements.");
                        if(attribute.Kind=="derive")throw Error(at,"@derive(equality) applies only to a struct declaration.");
                        if(attribute.Kind=="algebra"){moduleAlgebra=attribute.Value;moduleAnnotations.Add((attribute.Value,at));}
                        else moduleRounding=attribute.Value;
                        fileDefault=true;break;
                    }
                    if(attribute.Kind=="algebra")
                    {
                        if(annotation is not null)throw Error(at,"Duplicate algebra attribute.");
                        annotation=attribute.Value;
                    }
                    else if(attribute.Kind=="rounding")
                    {
                        if(rounding is not null)throw Error(at,"Duplicate rounding attribute.");
                        rounding=attribute.Value;
                    }
                    else
                    {
                        if(derivation is not null)throw Error(at,"Duplicate derive attribute.");
                        derivation=attribute.Value;
                    }
                }
                if(fileDefault)continue;
                if(derivation is not null&&Current.Text is not ("struct" or "public"))throw Error(Current,"@derive(equality) must precede a struct declaration.");
                if(Current.Text=="{" && derivation is null && (annotation is not null||rounding is not null))
                {
                    var at=Current with {Text="@"};
                    topLevelStatements.Add(new(at,Body:Body(),Algebra:annotation,Rounding:rounding));
                    continue;
                }
                bool exported=Match("public");
                if(derivation is not null&&Current.Text!="struct")throw Error(Current,"@derive(equality) applies only to a struct declaration.");
                if(exported && Current.Text is not ("func" or "const" or "enum" or "struct" or "protocol"))throw Error(Current,"public must precede func, const, enum, struct, or protocol.");
                if(Match("func"))
                {
                    var name=Name();
                    if(name.Text is "BandedComparison" or "TruncateToInt"||FloatClassName(name.Text) is not null)throw Error(name,$"{name.Text} is a reserved intrinsic function name.");
                    var previousGenericTypes=new Dictionary<string,TirType>(genericTypeParameters,StringComparer.Ordinal);
                    GenericTypeParameter[] typeParameters;Parameter[] parameters;TirType type;EnumDefinition? returnEnum;List<Statement> body;
                    try
                    {
                        typeParameters=ParseGenericTypeParameters();
                        parameters=Parameters();Expect("->");type=Type(out returnEnum,allowVoid:true);body=Body();
                    }
                    finally
                    {
                        genericTypeParameters.Clear();
                        foreach(var pair in previousGenericTypes)genericTypeParameters.Add(pair.Key,pair.Value);
                    }
                    if(constants.ContainsKey(name.Text)||enums.ContainsKey(name.Text)||structs.ContainsKey(name.Text)||protocols.ContainsKey(name.Text))throw Error(name,$"Duplicate declaration '{name.Text}'.");
                    if(exported&&typeParameters.Any(parameter=>!parameter.Constraint.Public))
                        throw Error(name,"A public generic function cannot expose a private protocol constraint.");
                    if(!functions.TryAdd(name.Text,new(name,name.Text,parameters,type,body,annotation??moduleAlgebra,Rounding:rounding??moduleRounding,Public:exported,ReturnNominal:returnEnum)
                    {Owner=this,TypeParameters=typeParameters}))
                        throw Error(name,$"Duplicate function '{name.Text}'.");
                }
                else if(annotation is null&&Match("const"))
                {
                    var constantName=Name();Expect(":");var constantType=Type(out var constantEnum);
                    Expect("=");
                    var initializer=Expression();EndStatement();
                    if(functions.ContainsKey(constantName.Text)||constants.ContainsKey(constantName.Text)||enums.ContainsKey(constantName.Text)||structs.ContainsKey(constantName.Text)||protocols.ContainsKey(constantName.Text))
                        throw Error(constantName,$"Duplicate declaration '{constantName.Text}'.");
                    var constant=new TypedConstant(constantName,constantType,initializer,exported,rounding??moduleRounding,this,constantEnum);
                    constants.Add(constantName.Text,constant);
                }
                else if(annotation is null&&rounding is null&&Match("struct")){ParseStruct(exported,moduleAlgebra,moduleRounding,derivation=="equality");}
                else if(annotation is null&&rounding is null&&Match("protocol")){ParseProtocol(exported,moduleAlgebra,moduleRounding);}
                else if(annotation is null&&rounding is null&&Match("enum"))
                {
                    ParseEnum(exported);
                }
                else if(annotation is null&&rounding is null&&Match("algebra"))
                {
                    var name=Name();
                    if(name.Text=="std"||algebras.ContainsKey(name.Text)||structs.ContainsKey(name.Text)||protocols.ContainsKey(name.Text))throw Error(name,"Duplicate or reserved algebra name.");
                    string? parent=Match("extends")?Name().Text:null;
                    Expect("for");var type=Type(out var algebraEnum);
                    if(algebraEnum is not null)throw Error(name,"Custom algebras for nominal enums are not supported yet.");
                    if(!type.IsNumeric)throw Error(name,"Custom algebras require a numerical trit or ti<N> target; bool operators are fixed.");
                    Expect("{");var operators=new Dictionary<OperatorKey,Function>();
                    while(!Match("}"))
                    {
                        bool replace=Match("override");var fixity=Take();
                        if(fixity.Text is not ("infix" or "prefix"))throw Error(fixity,"Expected infix or prefix operator definition.");
                        var symbol=Take();
                        if(fixity.Text=="prefix"?symbol.Text!="!"||type!=TirType.Trit:symbol.Text is not ("+" or "-" or "*" or "/" or "%" or "&" or "|" or "^"))
                            throw Error(symbol,"This operator/fixity is fixed or unsupported; comparisons, assignment, and numeric unary +/- cannot be overridden.");
                        if(symbol.Text is "&" or "|" or "^" && type!=TirType.Trit)throw Error(symbol,"Logical algebra operators currently require trit operands.");
                        var parameters=Parameters();int arity=fixity.Text=="prefix"?1:2;
                        if(parameters.Length!=arity||parameters.Any(p=>p.Type!=type))throw Error(symbol,"Operator parameters must match its fixity and algebra target type.");
                        Expect("->");var resultType=Type();
                        if(resultType!=type)throw Error(symbol,"This implementation requires an operator to return its algebra target type.");
                        var body=Body();var key=new OperatorKey(symbol.Text,arity,type);
                        if(!operators.TryAdd(key,new(symbol,$"{name.Text}.{fixity.Text}{symbol.Text}",parameters,resultType,body,name.Text,replace,moduleRounding) {Owner=this}))
                            throw Error(symbol,"Duplicate operator signature.");
                    }
                    algebras.Add(name.Text,new(name,name.Text,parent,type,operators));
                }
                else if(derivation is not null)throw Error(Current,"@derive(equality) must precede a struct declaration.");
                else if(!exported&&Current.Text is not ("func" or "const" or "enum" or "struct" or "protocol" or "algebra" or "<eof>"))
                {
                    if(annotation is not null||rounding is not null)
                    {
                        if(topLevelStatements.Count!=0)throw Error(Current,"Entry-point attributes must precede the first executable top-level statement; use an attributed block for local scope.");
                        implicitAlgebra=annotation;implicitRounding=rounding;
                        if(annotation is not null)moduleAnnotations.Add((annotation,Current));
                    }
                    topLevelStatements.Add(ParseStatement());
                }
                else throw Error(Current,"Expected a function, constant, enum, struct, or algebra declaration.");
            }
            entryAlgebra=implicitAlgebra??moduleAlgebra;entryRounding=implicitRounding??moduleRounding;
            EnsureAlgebra(moduleAlgebra,Current);
        }
        /// <summary>
        /// Verify that the selected algebra exists in the current module, treating std as
        /// intrinsic.
        /// </summary>
        /// <param name="name">Lexically selected algebra name.</param>
        /// <param name="at">Diagnostic token for an unresolved selection.</param>
        private void EnsureAlgebra(string name,Token at)
        {
            if(name!="std"&&!Context.algebras.ContainsKey(name))throw Error(at,$"Unknown algebra '{name}'.");
        }
        /// <summary>
        /// Resolve a local or explicitly imported function, enforcing export visibility
        /// before binding its call.
        /// </summary>
        /// <param name="name">Local or module-qualified callable name token.</param>
        /// <returns>Resolved callable definition.</returns>
        /// <exception cref="TriadException">An import, function or required export is absent.</exception>
        private Function GetFunction(Token name)
        {
            var parts=name.Text.Split('.');var owner=Context;
            if(parts.Length==2)
            {
                if(!owner.imports.TryGetValue(parts[0],out owner))throw Error(name,$"Module '{parts[0]}' must be explicitly imported in this file.");
            }
            if(!owner.functions.TryGetValue(parts[^1],out var function))throw Error(name,$"Unknown function '{name.Text}'.");
            if(parts.Length==2&&!function.Public)throw Error(name,$"Function '{name.Text}' is private; export it with public func.");
            return function;
        }
        /// <summary>
        /// Determine whether the standard algebra implements the requested operator for its
        /// exact type and arity.
        /// </summary>
        /// <param name="key">Exact operator spelling, arity and target type.</param>
        /// <returns>True if that combination has a standard intrinsic implementation.</returns>
        private static bool Builtin(OperatorKey key)=>key.Arity==1
            ? key.Type==TirType.Trit&&key.Symbol=="!"
            : ((key.Type.IsFloat||key.Type.IsComplex)&&key.Symbol is "+" or "-" or "*" or "/") || (key.Type.Kind=="ti"&&key.Symbol is "+" or "-" or "*" or "/" or "%") || (key.Type==TirType.Trit&&key.Symbol=="&");
        /// <summary>
        /// Walk an algebra inheritance chain until an explicit operator or standard
        /// implementation is found; a found null function denotes an intrinsic.
        /// </summary>
        /// <param name="name">Starting algebra name, or null to indicate an exhausted chain.</param>
        /// <param name="key">Operator signature to search.</param>
        /// <returns>Found flag and optional explicit function; a found null function denotes an intrinsic.</returns>
        private (bool Found,Function? Function) Find(string? name,OperatorKey key)
        {
            while(name is not null)
            {
                if(name=="std")return (Builtin(key),null);
                var algebra=Context.algebras[name];
                if(algebra.Operators.TryGetValue(key,out var function))return (true,function);
                name=algebra.Parent;
            }
            return (false,null);
        }
        /// <summary>
        /// Resolve an operator in the active lexical algebra and diagnose unsupported
        /// type/arity combinations.
        /// </summary>
        /// <param name="op">Operator token anchoring diagnostics.</param>
        /// <param name="type">Exact operand type.</param>
        /// <param name="arity">Number of operands.</param>
        /// <returns>Explicit operator function, or null for a standard intrinsic.</returns>
        /// <exception cref="TriadException">No matching implementation exists in the selected inheritance chain.</exception>
        private Function? Resolve(Token op,TirType type,int arity)
        {
            var found=Find(activeAlgebra,new(op.Text,arity,type));
            if(!found.Found)throw Error(op,$"No matching operator '{op.Text}' for {type} in algebra '{activeAlgebra}' or its parent chain.");
            return found.Function;
        }
        /// <summary>
        /// Validate inheritance acyclicity and matching target types, then enforce override
        /// requirements, compatible return types and declared algebra references.
        /// </summary>
        private void ValidateAlgebras()
        {
            foreach(var algebra in algebras.Values)
            {
                var seen=new HashSet<string>(StringComparer.Ordinal);string? name=algebra.Name;
                while(name is not null&&name!="std")
                {
                    EnsureAlgebra(name,algebra.At);
                    if(!seen.Add(name))throw Error(algebra.At,"Algebra inheritance cycle.");
                    var current=algebras[name];
                    if(current.Type!=algebra.Type)throw Error(algebra.At,"Parent algebra target type must match the child target type.");
                    name=current.Parent;
                }
            }
            foreach(var algebra in algebras.Values)foreach(var (key,function) in algebra.Operators)
            {
                var inherited=Find(algebra.Parent,key);
                if(inherited.Found!=function.Override)
                    throw Error(function.At,inherited.Found?"Replacing an inherited operator requires override.":"override has no matching inherited operator.");
                if(inherited.Function is not null&&inherited.Function.ReturnType!=function.ReturnType)
                    throw Error(function.At,"Override return type must match its parent.");
            }
            foreach(var function in functions.Values)EnsureAlgebra(function.Algebra,function.At);
            foreach(var annotation in moduleAnnotations)EnsureAlgebra(annotation.Name,annotation.At);
        }
        // Calls are expanded into ordinary typed SSA blocks. No runtime algebra state
        // or new TIR call opcode is required. Recursive expansion is rejected.
        /// <summary>
        /// Inline a typed function into the current SSA graph and join its returned values,
        /// restoring caller context afterward.
        /// </summary>
        /// <param name="function">Callable with a resolved signature and lexical context.</param>
        /// <param name="values">Evaluated argument SSA or aggregate identifiers, including self when applicable.</param>
        /// <param name="current">Caller block, updated to the function return join.</param>
        /// <param name="receiverResult">Optional callback receiving the updated self for a mutating call.</param>
        /// <returns>Joined result identifier or empty string for void.</returns>
        /// <exception cref="TriadException">Expansion is recursive, too deep or has a missing value return.</exception>
        private string Inline(Function function,string[] values,ref Block current,Action<string>? receiverResult=null)
        {
            if(expanding.Count>=32||!expanding.Add(function))throw Error(function.At,"Recursive calls or expansion deeper than 32 are not supported.");
            string previousAlgebra=activeAlgebra,previousRounding=activeRounding;var previousReturnType=returnType;var previousReturnNominal=returnNominal;var previousReturnConstraint=returnConstraint;var previousJoin=returnJoin;var previousModule=activeModule;var previousLoop=loopContext;var previousMutating=mutatingReceiver;var previousInitializer=initializingReceiver;var previousGenericSpecialization=genericSpecialization;
            try
            {
                loopContext=null;activeModule=function.Owner;activeAlgebra=function.Algebra;activeRounding=function.Rounding;returnType=function.ReturnType;returnNominal=function.ReturnNominal;returnConstraint=function.ReturnConstraint;genericSpecialization=function.GenericSpecialization;
                mutatingReceiver=function.Mutating;
                initializingReceiver=function.Initializer;
                var join=NewBlock();string result=function.ReturnType==TirType.Void?"":AddValueParameters(join,function.ReturnType);
                string? updatedSelf=function.Mutating?AddValueParameters(join,function.Parameters[0].Type):null;
                returnJoin=join;
                var env=new Dictionary<string,Binding>(StringComparer.Ordinal);
                for(int i=0;i<values.Length;i++)env.Add(function.Parameters[i].Name,
                    new(function.Parameters[i].Type,i==0&&function.Mutating,values[i],function.Parameters[i].Nominal,function.Parameters[i].Constraint));
                var tail=Lower(function.Body,env,current);
                if(tail.End is not null)
                {
                    if(function.ReturnType!=TirType.Void)throw Error(function.At,$"Not every path in '{function.Name}' returns a value.");
                    tail.End.Terminator="br "+Target(join,ReturnValues(null,tail.Env));
                }
                current=join;if(updatedSelf is not null)receiverResult?.Invoke(updatedSelf);return result;
            }
            finally
            {
                initializingReceiver=previousInitializer;mutatingReceiver=previousMutating;loopContext=previousLoop;activeModule=previousModule;activeAlgebra=previousAlgebra;activeRounding=previousRounding;returnType=previousReturnType;returnNominal=previousReturnNominal;returnConstraint=previousReturnConstraint;genericSpecialization=previousGenericSpecialization;returnJoin=previousJoin;expanding.Remove(function);
            }
        }
    }
}
