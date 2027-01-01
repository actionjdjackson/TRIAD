using Triad.Tir;

namespace Triad.Language;

/// <summary>
/// Source value structs, aggregate flattening, definite initialization, field equality and
/// formatting.
/// </summary>
public static partial class TriadCompiler
{
    /// <summary>
    /// Stored field definition carrying its source name, type, mutability, visibility, enum
    /// identity and optional default initializer.
    /// </summary>
    /// <param name="Name">Stored field name.</param>
    /// <param name="Type">Field's static type.</param>
    /// <param name="Mutable">Whether ordinary field mutation is allowed.</param>
    /// <param name="Public">Whether the field is externally visible.</param>
    /// <param name="Nominal">Optional nominal enum identity.</param>
    /// <param name="DefaultInitializer">Optional callable supplying the field's default value.</param>
    private sealed record StructField(string Name,TirType Type,bool Mutable,bool Public,EnumDefinition? Nominal,Function? DefaultInitializer=null);
    /// <summary>
    /// Compiler-only struct layout with ordered fields, defining module, visibility, methods,
    /// initializer and equality-derivation policy.
    /// </summary>
    /// <param name="At">Source declaration token.</param>
    /// <param name="Type">Compiler-only struct type identity.</param>
    /// <param name="Public">Whether the type is exported.</param>
    /// <param name="Owner">Defining module.</param>
    /// <param name="Fields">Ordered stored field layout.</param>
    /// <param name="DeriveEquality">Whether equality derivation was requested.</param>
    private sealed record StructDefinition(Token At,TirType Type,bool Public,Compiler Owner,List<StructField> Fields,bool DeriveEquality)
    {
        /// <summary>
        /// Resolved instance, static and computed method definitions by source name.
        /// </summary>
        public Dictionary<string,Function> Methods { get; }=new(StringComparer.Ordinal);
        /// <summary>
        /// Protocols declared by the struct and used during conformance validation.
        /// </summary>
        public List<ProtocolDefinition> Protocols { get; }=[];
        /// <summary>
        /// Optional explicit initializer callable.
        /// </summary>
        public Function? Initializer { get; set; }
    }
    /// <summary>
    /// Recognize the compiler-only aggregate type used for a source struct.
    /// </summary>
    /// <param name="type">Candidate type, possibly absent.</param>
    /// <returns>True when the kind denotes a compiler-only struct.</returns>
    private static bool IsStruct(TirType? type)=>type?.Kind.StartsWith("struct ",StringComparison.Ordinal)==true;

    /// <summary>
    /// Compiler-session aggregate metadata and helpers for flattening structured values to
    /// SSA leaves.
    /// </summary>
    private sealed partial class Compiler
    {
        private readonly Dictionary<string,StructDefinition> structs=new(StringComparer.Ordinal);
        private readonly Dictionary<string,TirType> genericTypeParameters=new(StringComparer.Ordinal);
        // These source-only type handles never enter emitted TIR. Aggregate values
        // retain their shape until block parameters/edges are recursively flattened.
        private readonly Dictionary<TirType,StructDefinition> structTypes=[];
        private readonly Dictionary<string,string[]> aggregates=new(StringComparer.Ordinal);
        private int aggregateSerial;
        /// <summary>
        /// Register an ordered group of field SSA values under a compiler-only aggregate
        /// name.
        /// </summary>
        /// <param name="values">Ordered SSA or nested aggregate field identifiers.</param>
        /// <returns>Fresh compiler-only aggregate identifier registered for those fields.</returns>
        private string Pack(string[] values){Work();string id="#struct"+aggregateSerial++;aggregates.Add(id,values);return id;}
        /// <summary>
        /// Recursively enumerate the scalar and buffer SSA leaves represented by an aggregate
        /// name; ordinary SSA values yield themselves.
        /// </summary>
        /// <param name="value">SSA or aggregate identifier.</param>
        /// <returns>Ordered flattened SSA leaves, with a scalar or buffer returned unchanged as a single leaf.</returns>
        private IEnumerable<string> Flatten(string value)=>aggregates.TryGetValue(value,out var fields)?fields.SelectMany(Flatten):[value];
        /// <summary>
        /// Add the flattened parameters corresponding to a value to a block and reconstruct
        /// its compiler-side aggregate grouping.
        /// </summary>
        /// <param name="block">Block receiving parameters.</param>
        /// <param name="type">Value type whose leaves need incoming SSA parameters.</param>
        /// <returns>Identifier for the new value, grouping flattened leaves into an aggregate where required.</returns>
        private string AddValueParameters(Block block,TirType type)
        {
            if(IsStruct(type))return Pack(structTypes[type].Fields.Select(f=>AddValueParameters(block,f.Type)).ToArray());
            Work();string name=Fresh();block.Parameters.Add($"{name}: {type}");return name;
        }
        /// <summary>
        /// Emit a default SSA value for a field type, including an empty buffer or
        /// recursively default-initialized struct.
        /// </summary>
        /// <param name="type">Field type to default-initialize.</param>
        /// <param name="block">Block receiving the default definitions.</param>
        /// <returns>SSA or aggregate identifier representing the default value.</returns>
        private string DefaultValue(TirType type,Block block)=>IsStruct(type)
            ?Pack(structTypes[type].Fields.Select(f=>DefaultValue(f.Type,block)).ToArray())
            :type.Kind=="buf"?Emit(block,type,$"mem.alloc {Const(block,CountType,0)}"):Const(block,type,0);
        /// <summary>
        /// Parse a positional or permitted named argument list, retaining argument order and
        /// optional name markers for later binding checks.
        /// </summary>
        /// <param name="allowNames">Whether argument labels are permitted.</param>
        /// <returns>Parsed positional expressions and optional names array; unnamed arguments use an empty name in that array when labels occur.</returns>
        private (Expr[] Arguments,string[]? Names) CallArguments(bool allowNames=false)
        {
            Expect("(");var args=new List<Expr>();var names=new List<string>();bool named=false;
            if(!Match(")"))
            {
                do
                {
                    string name="";
                    if(allowNames&&position+1<tokens.Count&&tokens[position+1].Text==":")
                    {name=Name().Text;Expect(":");named=true;}
                    names.Add(name);args.Add(Expression());
                }while(Match(","));
                Expect(")");
            }
            return (args.ToArray(),named?names.ToArray():null);
        }
        /// <summary>
        /// Validate all struct layouts before lowering, bounding leaf count and nesting depth
        /// and checking that nested struct fields support derived equality when required.
        /// </summary>
        private void ValidateStructLayouts()
        {
            var sizes=new Dictionary<TirType,(int Leaves,int Depth)>();
            // Compute and cache a struct layout's leaf count and nesting depth, enforcing
            // limits while traversing nested fields.
            (int Leaves,int Depth) Size(TirType type,int nesting=0)
            {
                if(!IsStruct(type))return (1,0);
                if(sizes.TryGetValue(type,out var size))return size;
                var structure=structTypes[type];
                if(nesting>32)throw Error(structure.At,"Struct nesting exceeds 32 levels.");
                int leaves=0,depth=0;
                foreach(var field in structure.Fields)
                {
                    var child=Size(field.Type,nesting+1);leaves+=child.Leaves;depth=Math.Max(depth,child.Depth+1);
                    if(leaves>4096||depth>32)throw Error(structure.At,"Struct layout exceeds 4096 scalar fields or 32 nesting levels.");
                }
                sizes.Add(type,(leaves,depth));return (leaves,depth);
            }
            // Declarations refer only to earlier types, so this order also bounds recursion.
            foreach(var type in structTypes.Keys)Size(type);
            foreach(var structure in structTypes.Values.Where(s=>s.DeriveEquality))
                foreach(var field in structure.Fields)
                    if(IsStruct(field.Type)&&!structTypes[field.Type].DeriveEquality)
                        throw structure.Owner.Error(structure.At,$"Derived equality requires field type '{field.Type}' to derive equality as well.");
        }
        /// <summary>
        /// Parse a value struct's fields, member functions, initializer and conformances with
        /// declaration visibility and lexical attributes.
        /// </summary>
        /// <param name="exported">Whether the struct is exported.</param>
        /// <param name="algebra">Lexical algebra for members and defaults.</param>
        /// <param name="rounding">Lexical rounding mode for members and defaults.</param>
        /// <param name="deriveEquality">Whether equality derivation is requested.</param>
        private void ParseStruct(bool exported,string algebra,string rounding,bool deriveEquality)
        {
            var name=Name();
            if(structs.ContainsKey(name.Text)||functions.ContainsKey(name.Text)||constants.ContainsKey(name.Text)||enums.ContainsKey(name.Text)||algebras.ContainsKey(name.Text)||protocols.ContainsKey(name.Text))
                throw Error(name,$"Duplicate declaration '{name.Text}'.");
            var conformances=new List<ProtocolDefinition>();
            if(Match(":"))
            {
                do
                {
                    var protocol=FindProtocol(QualifiedName());
                    if(conformances.Contains(protocol))throw Error(name,$"Duplicate conformance to protocol '{protocol.Name}'.");
                    conformances.Add(protocol);
                }while(Match(","));
            }
            var fields=new List<StructField>();
            var typeHandle=new TirType("struct "+source+":"+name.Text,0);
            var definition=new StructDefinition(name,typeHandle,exported,this,fields,deriveEquality);
            definition.Protocols.AddRange(conformances);
            structs.Add(name.Text,definition);Expect("{");
            while(!Match("}"))
            {
                bool visible=Match("public");bool isStatic=Match("static");bool mutating=Match("mutating");var kind=Take();
                if(isStatic&&mutating)throw Error(kind,"Static methods cannot be mutating.");
                if(kind.Text=="init")
                {
                    if(isStatic||mutating)throw Error(kind,"init is an instance initializer and cannot be static or explicitly mutating.");
                    if(definition.Initializer is not null)throw Error(kind,"A struct may declare only one init initializer.");
                    var parameters=Parameters();var body=Body();
                    definition.Initializer=new Function(kind,name.Text+".init",[new("self",typeHandle),..parameters],TirType.Void,body,algebra,
                        Rounding:rounding,Public:visible,Mutating:true,Initializer:true){Owner=this};
                    continue;
                }
                if(kind.Text=="func")
                {
                    var methodName=Name();
                    if(methodName.Text is "rawValue" or "init"||fields.Any(f=>f.Name==methodName.Text)||definition.Methods.ContainsKey(methodName.Text))
                        throw Error(methodName,"Duplicate or reserved struct member.");
                    var parameters=Parameters();Expect("->");var result=Type(out var nominalResult,allowVoid:true);var body=Body();
                    if(methodName.Text=="toString"&&(isStatic||mutating||parameters.Length!=0||result!=TirType.String||nominalResult is not null))
                        throw Error(methodName,"A custom toString must be a nonmutating instance func toString() -> string.");
                    definition.Methods.Add(methodName.Text,new Function(methodName,name.Text+"."+methodName.Text,
                        isStatic?parameters:[new("self",typeHandle),..parameters],result,body,algebra,Rounding:rounding,Public:visible,ReturnNominal:nominalResult,Mutating:mutating,Static:isStatic){Owner=this});
                    continue;
                }
                if(mutating||isStatic)throw Error(kind,"static and mutating apply only to func declarations.");
                if(kind.Text is not ("let" or "var"))throw Error(kind,"Expected a let/var field or func method.");
                var field=Name();
                if(field.Text is "toString" or "rawValue")throw Error(field,"Field name is reserved for a built-in member.");
                Expect(":");var type=Type(out var nominal);
                if(Current.Text=="{")
                {
                    if(kind.Text!="var")throw Error(kind,"A computed property uses var name: Type { ... }.");
                    if(fields.Any(f=>f.Name==field.Text)||definition.Methods.ContainsKey(field.Text))throw Error(field,"Duplicate struct member.");
                    var body=Body();
                    definition.Methods.Add(field.Text,new Function(field,name.Text+"."+field.Text,[new("self",typeHandle)],type,body,algebra,
                        Rounding:rounding,Public:visible,ReturnNominal:nominal,Computed:true){Owner=this});
                    continue;
                }
                if(fields.Any(f=>f.Name==field.Text)||definition.Methods.ContainsKey(field.Text))throw Error(field,"Duplicate struct field.");
                if(fields.Count>=64)throw Error(field,"A struct may contain at most 64 fields.");
                Function? defaultInitializer=null;
                if(Match("="))
                {
                    var expression=Expression();EndStatement();
                    var returnAt=expression.At with {Text="return"};
                    defaultInitializer=new Function(field,name.Text+".$default$"+field.Text,[],type,
                        [new(returnAt,Value:expression)],algebra,Rounding:rounding,ReturnNominal:nominal){Owner=this};
                }
                else EndStatement();
                fields.Add(new(field.Text,type,kind.Text=="var",visible,nominal,defaultInitializer));
            }
            if(fields.Count==0)throw Error(name,"Empty structs are not supported yet.");
            if(definition.Initializer is { } initializer)ValidateInitializer(definition,initializer);
            Match(";");
        }
        /// <summary>
        /// Validate definite assignment of stored fields in an initializer across every
        /// reachable completion path.
        /// </summary>
        /// <param name="structure">Structure whose fields require definite assignment.</param>
        /// <param name="initializer">Parsed explicit initializer callable.</param>
        private void ValidateInitializer(StructDefinition structure,Function initializer)
        {
            var required=structure.Fields.Where(f=>f.DefaultInitializer is null).Select(f=>f.Name).ToHashSet(StringComparer.Ordinal);
            // Recognize a direct self field reference for initializer read-before-write
            // analysis.
            bool IsSelfField(Expr? expression,out string field)
            {
                field="";
                if(expression?.Left is not {Left:null,Right:null,Choices:null,Arguments:null} receiver||receiver.At.Text!="self"||
                   !expression.At.Text.StartsWith(".",StringComparison.Ordinal))return false;
                field=expression.At.Text[1..];string name=field;return structure.Fields.Any(f=>f.Name==name);
            }
            // Walk expressions and reject reads of self fields that are not definitely
            // initialized.
            void CheckReads(Expr? expression,HashSet<string> assigned)
            {
                if(expression is null)return;
                if(IsSelfField(expression,out var field)&&required.Contains(field)&&!assigned.Contains(field))
                    throw Error(expression.At,$"Initializer '{initializer.Name}' reads field '{field}' before it is initialized.");
                bool selfReceiver=expression.Left is {Left:null,Right:null,Choices:null,Arguments:null} receiver&&receiver.At.Text=="self";
                if(selfReceiver&&expression.At.Text.StartsWith(".",StringComparison.Ordinal)&&
                   !IsSelfField(expression,out _)&&required.Except(assigned).Any())
                    throw Error(expression.At,"An initializer cannot access another self member before all required fields are initialized.");
                if(expression.Left is null&&expression.At.Text=="self"&&required.Except(assigned).Any())
                    throw Error(expression.At,"An initializer cannot use self before all required fields are initialized.");
                if(!selfReceiver)CheckReads(expression.Left,assigned);
                CheckReads(expression.Right,assigned);
                if(expression.Choices is not null)foreach(var choice in expression.Choices)CheckReads(choice,assigned);
                if(expression.Arguments is not null)foreach(var argument in expression.Arguments)CheckReads(argument,assigned);
            }
            // Propagate initialized-field sets through sequential statements and branch
            // joins, checking reads and all completing initializer paths.
            HashSet<string>? Analyze(List<Statement> statements,HashSet<string> incoming)
            {
                HashSet<string>? assigned=incoming;
                foreach(var statement in statements)
                {
                    if(assigned is null)break;
                    bool initializesField=statement.At.Text=="#set-index"&&statement.Update=="="&&IsSelfField(statement.Destination,out _);
                    if(!initializesField)CheckReads(statement.Destination,assigned);
                    CheckReads(statement.Value,assigned);
                    if(statement.At.Text=="return")
                    {
                        if(required.Except(assigned).Any())
                            throw Error(statement.At,$"Initializer '{initializer.Name}' can return before fields are initialized: {string.Join(", ",required.Except(assigned))}.");
                        assigned=null;continue;
                    }
                    if(statement.At.Text=="#set-index"&&statement.Update=="="&&IsSelfField(statement.Destination,out var field))
                    {
                        assigned.Add(field);continue;
                    }
                    if(statement.At.Text=="if")
                    {
                        var branches=statement.Arms is null
                            ?new[]{statement.Body!,statement.Else??[]}
                            :statement.Arms.Values.Concat(statement.Arms.Count<3?[statement.Else??[]]:[]).ToArray();
                        var fallthrough=branches.Select(branch=>Analyze(branch,new(assigned,StringComparer.Ordinal))).Where(path=>path is not null).ToArray();
                        if(fallthrough.Length==0){assigned=null;continue;}
                        assigned=new(fallthrough[0]!,StringComparer.Ordinal);
                        foreach(var path in fallthrough.Skip(1))assigned.IntersectWith(path!);
                        continue;
                    }
                    if(statement.At.Text=="#for-count")
                    {
                        if(statement.Initializer is not null)
                        {
                            assigned=Analyze([statement.Initializer],assigned);
                            if(assigned is null)continue;
                        }
                        if(statement.Step is not null)
                        {
                            CheckReads(statement.Step.Destination,assigned);
                            CheckReads(statement.Step.Value,assigned);
                        }
                        _=Analyze(statement.Body??[],new(assigned,StringComparer.Ordinal));
                        continue;
                    }
                    if(statement.At.Text is "while" or "for")
                    {
                        if(statement.Step is not null)
                        {
                            CheckReads(statement.Step.Destination,assigned);
                            CheckReads(statement.Step.Value,assigned);
                        }
                        _=Analyze(statement.Body??[],new(assigned,StringComparer.Ordinal));
                        continue;
                    }
                    if(statement.At.Text=="@")
                    {
                        assigned=Analyze(statement.Body??[],assigned);
                        continue;
                    }
                }
                return assigned;
            }
            var exit=Analyze(initializer.Body,new(structure.Fields.Where(f=>f.DefaultInitializer is not null).Select(f=>f.Name),StringComparer.Ordinal));
            if(exit is not null&&required.Except(exit).Any())
                throw Error(initializer.At,$"Initializer '{initializer.Name}' does not initialize every field: {string.Join(", ",required.Except(exit))}.");
        }
        /// <summary>
        /// Resolve a visible local or imported struct declaration without confusing an
        /// ordinary expression name with a type.
        /// </summary>
        /// <param name="at">Local or qualified identifier token.</param>
        /// <returns>Resolved visible struct definition, or null if no struct matches.</returns>
        private StructDefinition? FindStruct(Token at)
        {
            var parts=at.Text.Split('.');var owner=Context;
            if(parts.Length==2)
            {
                if(!owner.imports.TryGetValue(parts[0],out var imported))return null;
                owner=imported;
            }
            else if(parts.Length!=1)return null;
            if(!owner.structs.TryGetValue(parts[^1],out var result))return null;
            if(owner!=Context&&!result.Public)throw Error(at,$"Struct '{at.Text}' is private.");
            return result;
        }
        /// <summary>
        /// Resolve a stored field against the receiver's inferred struct type and enforce
        /// visibility.
        /// </summary>
        /// <param name="e">Parsed potential field access.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="field">Resolved stored field on success, null sentinel on false.</param>
        /// <param name="nesting">Current recursive inference depth.</param>
        /// <returns>True if the syntax identifies a stored field.</returns>
        private bool TryStructField(Expr e,Dictionary<string,Binding> env,out StructField field,int nesting=0)
        {
            field=null!;
            if(e.Left is null||!e.At.Text.StartsWith(".",StringComparison.Ordinal))return false;
            var type=Natural(e.Left,env,nesting+1);
            if(!IsStruct(type))return false;
            if(ConstraintOfExpression(e.Left,env) is { } constraint)
                throw Error(e.At,$"Protocol '{constraint.Name}' does not define fields.");
            var structure=structTypes[type!];
            field=structure.Fields.FirstOrDefault(f=>f.Name==e.At.Text[1..])??throw Error(e.At,"Unknown struct field.");
            if(structure.Owner!=Context&&!field.Public)throw Error(e.At,$"Field '{field.Name}' is private.");
            if(e.Arguments is not null)throw Error(e.At,"Struct methods are not supported yet.");
            return true;
        }
        /// <summary>
        /// Bind a struct construction, checking supplied field argument names, default
        /// values, initializer signature and expected type.
        /// </summary>
        /// <param name="e">Parsed constructor call.</param>
        /// <param name="structure">Resolved structure layout and initializer metadata.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="expected">Expected result type if provided.</param>
        /// <param name="nesting">Current recursive binding depth.</param>
        /// <returns>Bound constructor expression with typed arguments and field layout information.</returns>
        private Bound BindStruct(Expr e,StructDefinition structure,Dictionary<string,Binding> env,TirType? expected,int nesting)
        {
            if(expected is not null&&expected!=structure.Type)throw Error(e.At,"Struct types must match nominally; implicit conversions are not allowed.");
            if(structure.Initializer is { } initializer)
            {
                if(structure.Owner!=Context&&!initializer.Public)throw Error(e.At,$"Initializer for '{structure.At.Text}' is private.");
                if(e.ArgumentNames is not null)throw Error(e.At,"Custom initializers use positional arguments.");
                if(e.Arguments!.Length!=initializer.Parameters.Length-1)
                    throw Error(e.At,$"Initializer for '{structure.At.Text}' expects {initializer.Parameters.Length-1} arguments.");
                var args=e.Arguments.Select((argument,index)=>Bind(argument,env,initializer.Parameters[index+1].Type,nesting+1,
                    expectedNominal:initializer.Parameters[index+1].Nominal)).ToArray();
                return new(e.At,structure.Type,"struct-init",Choices:args,Function:initializer);
            }
            if(e.ArgumentNames is null&&e.Arguments!.Length!=0)
                throw Error(e.At,"Struct construction requires named arguments unless the struct declares init.");
            var argumentNames=e.ArgumentNames??[];
            if(argumentNames.Length!=e.Arguments!.Length||argumentNames.Distinct().Count()!=argumentNames.Length)
                throw Error(e.At,"Struct construction cannot repeat a field.");
            var orderedNames=new List<string>();
            var values=new List<Bound>();
            for(int i=0;i<e.Arguments.Length;i++)
            {
                var field=structure.Fields.FirstOrDefault(f=>f.Name==argumentNames[i])??throw Error(e.At,"Unknown constructor field.");
                if(structure.Owner!=Context&&!field.Public)throw Error(e.At,$"Field '{field.Name}' is private; construct this value inside its defining module.");
                orderedNames.Add(field.Name);
                values.Add(Bind(e.Arguments[i],env,field.Type,nesting+1,expectedNominal:field.Nominal));
            }
            var supplied=orderedNames.ToHashSet(StringComparer.Ordinal);
            foreach(var field in structure.Fields)
            {
                if(supplied.Contains(field.Name))continue;
                if(field.DefaultInitializer is null)throw Error(e.At,$"Missing constructor field '{field.Name}', which has no default.");
                orderedNames.Add(field.Name);
                values.Add(new(field.DefaultInitializer.At,field.Type,"call",Choices:[],Function:field.DefaultInitializer,Nominal:field.Nominal));
            }
            return new(e.At,structure.Type,"struct-new",Name:string.Join(",",orderedNames),Choices:values.ToArray());
        }
        /// <summary>
        /// Lower struct construction and field reads using ordered SSA field values or an
        /// inlined initializer result, retaining compiler-side aggregate grouping.
        /// </summary>
        /// <param name="e">Typed struct constructor or stored-field expression.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="current">Current block, updated by nested evaluation and initializer inlining.</param>
        /// <returns>Aggregate or field SSA identifier.</returns>
        private string StructValue(Bound e,Dictionary<string,Binding> env,ref Block current)
        {
            if(e.Operation=="struct-init")
            {
                var initializer=e.Function!;var initialFields=structTypes[e.Type].Fields;
                var arguments=new List<string>();
                foreach(var argument in e.Choices!)
                {
                    string value=Value(argument,env,ref current);
                    arguments.Add(CopyAtBoundary(argument,value,current));
                }
                var initialValues=new string[initialFields.Count];
                for(int i=0;i<initialFields.Count;i++)
                {
                    var field=initialFields[i];
                    initialValues[i]=field.DefaultInitializer is null
                        ?DefaultValue(field.Type,current)
                        :Inline(field.DefaultInitializer,[],ref current);
                    initialValues[i]=CopyIfArray(field.Type,initialValues[i],current);
                }
                string receiver=Pack(initialValues);arguments.Insert(0,receiver);
                string updated=receiver;
                Inline(initializer,arguments.ToArray(),ref current,value=>updated=value);
                return updated;
            }
            if(e.Operation=="struct-field")
            {
                string receiver=Value(e.Left!,env,ref current);
                int index=structTypes[e.Left!.Type].Fields.FindIndex(f=>f.Name==e.Name);
                return aggregates[receiver][index];
            }
            var names=e.Name!.Split(',');var fields=structTypes[e.Type].Fields;var values=new string[fields.Count];
            // Evaluate arguments in source order, then arrange the declared layout.
            for(int i=0;i<names.Length;i++)
            {
                int index=fields.FindIndex(f=>f.Name==names[i]);
                values[index]=CopyAtBoundary(e.Choices![i],Value(e.Choices[i],env,ref current),current);
            }
            return Pack(values);
        }
        /// <summary>
        /// Evaluate two bound struct operands and lower their derived equality or inequality
        /// operation.
        /// </summary>
        /// <param name="e">Bound equality or inequality expression.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="current">Current block, updated by operand evaluation and equality lowering.</param>
        /// <returns>Boolean SSA result for the requested comparison.</returns>
        private string StructEqualityValue(Bound e,Dictionary<string,Binding> env,ref Block current)
        {
            string left=Value(e.Left!,env,ref current),right=Value(e.Right!,env,ref current);
            string equal=StructEquals(left,right,e.Left!.Type,ref current);
            if(e.Operation=="struct-eq")return equal;
            string selector=AsTrit(equal,TirType.Bool,current);
            string yes=Const(current,TirType.Bool,1),no=Const(current,TirType.Bool,0);
            return Emit(current,TirType.Bool,$"tselect3 {selector}, {yes}, {yes}, {no}");
        }
        /// <summary>
        /// Compare corresponding fields of a struct recursively with early false exits,
        /// merging the Boolean result.
        /// </summary>
        /// <param name="left">Left compiler aggregate identifier.</param>
        /// <param name="right">Right compiler aggregate identifier.</param>
        /// <param name="type">Shared struct type and layout.</param>
        /// <param name="current">Current block, updated by nested or array comparisons.</param>
        /// <returns>Boolean SSA result accumulated across all field comparisons.</returns>
        /// <remarks>The struct-level lowering emits each field comparison before combining its result.
        /// The early mismatch exit applies to the generated array comparison loops, not to skipping
        /// later struct fields.</remarks>
        private string StructEquals(string left,string right,TirType type,ref Block current)
        {
            string result=Const(current,TirType.Bool,1);
            foreach(var (field,index) in structTypes[type].Fields.Select((field,index)=>(field,index)))
            {
                string a=aggregates[left][index],b=aggregates[right][index];
                string equal=field.Type.Kind switch
                {
                    "buf"=>ArrayEquals(a,b,field.Type,ref current),
                    _ when IsStruct(field.Type)=>StructEquals(a,b,field.Type,ref current),
                    _=>ScalarEquals(a,b,field.Type,ref current)
                };
                string selector=AsTrit(result,TirType.Bool,current);
                string no=Const(current,TirType.Bool,0);
                result=Emit(current,TirType.Bool,$"tselect3 {selector}, {no}, {no}, {equal}");
            }
            return result;
        }
        /// <summary>
        /// Emit equality for a supported scalar leaf using its exact value semantics rather
        /// than a representation-dependent comparison.
        /// </summary>
        /// <param name="left">Left evaluated scalar SSA identifier.</param>
        /// <param name="right">Right evaluated scalar SSA identifier.</param>
        /// <param name="type">Shared scalar leaf type.</param>
        /// <param name="current">Current block receiving the comparison instructions.</param>
        /// <returns>Boolean SSA equality result according to the leaf type.</returns>
        private string ScalarEquals(string left,string right,TirType type,ref Block current)
        {
            if(type.IsComplex)return Emit(current,TirType.Bool,$"cx.eq {left}, {right}");
            if(type.IsFloat)return Emit(current,TirType.Bool,$"fcmp.eq {left}, {right}");
            string comparison;
            if(type.IsText)
                comparison=Emit(current,TirType.Trit,$"text.cmp3 {left}, {right}");
            else
            {
                if(type==TirType.Bool||type.Kind!="ti")
                {
                    left=Emit(current,TirType.Ti(1),$"tconvert.checked {left}");
                    right=Emit(current,TirType.Ti(1),$"tconvert.checked {right}");
                }
                comparison=Emit(current,TirType.Trit,$"tcmp3 {left}, {right}");
            }
            string yes=Const(current,TirType.Bool,1),no=Const(current,TirType.Bool,0);
            return Emit(current,TirType.Bool,$"tselect3 {comparison}, {no}, {yes}, {no}");
        }
        /// <summary>
        /// Compare arrays by length and element values using emitted loop control flow and
        /// early mismatch exits.
        /// </summary>
        /// <param name="left">Left buffer SSA identifier.</param>
        /// <param name="right">Right buffer SSA identifier.</param>
        /// <param name="type">Shared buffer type, including element type.</param>
        /// <param name="current">Current live block, updated to the comparison join.</param>
        /// <returns>Boolean SSA value indicating equal lengths and elements.</returns>
        private string ArrayEquals(string left,string right,TirType type,ref Block current)
        {
            string leftLength=Emit(current,CountType,$"mem.len {left}");
            string rightLength=Emit(current,CountType,$"mem.len {right}");
            string sameLength=ScalarEquals(leftLength,rightLength,CountType,ref current);
            var header=NewBlock();var body=NewBlock();var exit=NewBlock();var join=NewBlock();
            string result=Fresh();join.Parameters.Add($"{result}: bool");
            string zero=Const(current,CountType,0),no=Const(current,TirType.Bool,0),yes=Const(current,TirType.Bool,1);
            string lengthSelector=AsTrit(sameLength,TirType.Bool,current);
            current.Terminator=$"switch3 {lengthSelector}, {Target(header,[zero])}, {Target(join,[no])}, {Target(header,[zero])}";
            string index=Fresh();header.Parameters.Add($"{index}: {CountType}");
            string less=Emit(header,TirType.Trit,$"tcmp3 {index}, {leftLength}");
            string condition=Emit(header,TirType.Bool,$"tselect3 {less}, {yes}, {no}, {no}");
            string conditionSelector=AsTrit(condition,TirType.Bool,header);
            header.Terminator=$"switch3 {conditionSelector}, {body.Name}, {exit.Name}, {body.Name}";
            string leftItem=Emit(body,type.ElementType!,$"mem.load {left}, {index}");
            string rightItem=Emit(body,type.ElementType!,$"mem.load {right}, {index}");
            string itemEqual=ScalarEquals(leftItem,rightItem,type.ElementType!,ref body);
            string itemSelector=AsTrit(itemEqual,TirType.Bool,body);
            var next=Emit(body,CountType,$"tadd.checked {index}, {Const(body,CountType,1)}");
            body.Terminator=$"switch3 {itemSelector}, {Target(header,[next])}, {Target(join,[no])}, {Target(header,[next])}";
            exit.Terminator=$"br {Target(join,[yes])}";
            current=join;return result;
        }
        /// <summary>
        /// Evaluate a printable bound value and emit the appropriate text formatting
        /// operation.
        /// </summary>
        /// <param name="value">Typed source value to format.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="current">Current block, updated by evaluation and formatting.</param>
        /// <returns>Text SSA identifier.</returns>
        private string Stringify(Bound value,Dictionary<string,Binding> env,ref Block current)
        {
            string raw=Value(value,env,ref current);
            if(IsStruct(value.Type))return StructStringValue(raw,value.Type,ref current);
            return value.Type==TirType.String?raw:Emit(current,TirType.String,$"text.format {raw}");
        }
        /// <summary>
        /// Call a custom toString method when present, otherwise construct the textual
        /// representation from the struct type and ordered stored fields.
        /// </summary>
        /// <param name="receiver">Evaluated compiler aggregate identifier.</param>
        /// <param name="type">Struct type identifying its layout and methods.</param>
        /// <param name="current">Current block, updated by method inlining or recursive formatting.</param>
        /// <returns>Text SSA identifier for the custom or generated representation.</returns>
        private string StructStringValue(string receiver,TirType type,ref Block current)
        {
            var structure=structTypes[type];
            if(structure.Methods.TryGetValue("toString",out var custom))
                return Inline(custom,[CopyIfArray(type,receiver,current)],ref current);
            string result=Emit(current,TirType.String,$"text.const {TextLiterals.Quote(structure.At.Text+"(",false)}");
            var fields=structure.Fields;
            for(int i=0;i<fields.Count;i++)
            {
                if(i>0)result=Emit(current,TirType.String,$"text.concat {result}, {TextConstant(current,", ")}");
                string label=TextConstant(current,fields[i].Name+": ");
                result=Emit(current,TirType.String,$"text.concat {result}, {label}");
                string rendered=FieldString(aggregates[receiver][i],fields[i].Type,ref current);
                result=Emit(current,TirType.String,$"text.concat {result}, {rendered}");
            }
            string closing=TextConstant(current,")");
            return Emit(current,TirType.String,$"text.concat {result}, {closing}");
        }
        /// <summary>
        /// Select recursive formatting for a nested struct, an array or a supported scalar
        /// field.
        /// </summary>
        /// <param name="value">Evaluated SSA or aggregate field identifier.</param>
        /// <param name="type">Static field type.</param>
        /// <param name="current">Current block, updated by nested formatting.</param>
        /// <returns>Text SSA identifier.</returns>
        private string FieldString(string value,TirType type,ref Block current)
        {
            if(IsStruct(type))return StructStringValue(value,type,ref current);
            if(type.Kind=="buf")return ArrayString(value,type.ElementType!,ref current);
            if(type==TirType.String)return value;
            return Emit(current,TirType.String,$"text.format {value}");
        }
        /// <summary>
        /// Emit an array formatting loop over its elements, including separator handling,
        /// formatting and a closing delimiter.
        /// </summary>
        /// <param name="buffer">Buffer SSA identifier.</param>
        /// <param name="elementType">Static element type determining formatting.</param>
        /// <param name="current">Current block, advanced to the formatting loop's join.</param>
        /// <returns>Text SSA identifier for the formatted collection with delimiters.</returns>
        private string ArrayString(string buffer,TirType elementType,ref Block current)
        {
            string opening=TextConstant(current,"[");
            string length=Emit(current,CountType,$"mem.len {buffer}");
            var header=NewBlock();var body=NewBlock();var first=NewBlock();var subsequent=NewBlock();var join=NewBlock();
            string zero=Const(current,CountType,0),no=Const(current,TirType.Bool,0),yes=Const(current,TirType.Bool,1);
            current.Terminator=$"br {Target(header,[zero,opening])}";

            string index=Fresh();header.Parameters.Add($"{index}: {CountType}");
            string accumulated=Fresh();header.Parameters.Add($"{accumulated}: {TirType.String}");
            string less=Emit(header,TirType.Trit,$"tcmp3 {index}, {length}");
            string hasNext=Emit(header,TirType.Bool,$"tselect3 {less}, {yes}, {no}, {no}");
            string hasNextSelector=AsTrit(hasNext,TirType.Bool,header);
            header.Terminator=$"switch3 {hasNextSelector}, {Target(body,[index,accumulated])}, {Target(join,[accumulated])}, {Target(body,[index,accumulated])}";

            string bodyIndex=Fresh();body.Parameters.Add($"{bodyIndex}: {CountType}");
            string bodyText=Fresh();body.Parameters.Add($"{bodyText}: {TirType.String}");
            string item=Emit(body,elementType,$"mem.load {buffer}, {bodyIndex}");
            string rendered=FieldString(item,elementType,ref body);
            string firstSelector=Emit(body,TirType.Trit,$"tcmp3 {bodyIndex}, {Const(body,CountType,0)}");
            body.Terminator=$"switch3 {firstSelector}, {Target(first,[bodyIndex,bodyText,rendered])}, {Target(first,[bodyIndex,bodyText,rendered])}, {Target(subsequent,[bodyIndex,bodyText,rendered])}";

            string firstIndex=Fresh();first.Parameters.Add($"{firstIndex}: {CountType}");
            string firstText=Fresh();first.Parameters.Add($"{firstText}: {TirType.String}");
            string firstItem=Fresh();first.Parameters.Add($"{firstItem}: {TirType.String}");
            string firstCombined=Emit(first,TirType.String,$"text.concat {firstText}, {firstItem}");
            string firstNext=Emit(first,CountType,$"tadd.checked {firstIndex}, {Const(first,CountType,1)}");
            first.Terminator=$"br {Target(header,[firstNext,firstCombined])}";

            string nextIndex=Fresh();subsequent.Parameters.Add($"{nextIndex}: {CountType}");
            string nextText=Fresh();subsequent.Parameters.Add($"{nextText}: {TirType.String}");
            string nextItem=Fresh();subsequent.Parameters.Add($"{nextItem}: {TirType.String}");
            string comma=TextConstant(subsequent,", ");
            string withComma=Emit(subsequent,TirType.String,$"text.concat {nextText}, {comma}");
            string nextCombined=Emit(subsequent,TirType.String,$"text.concat {withComma}, {nextItem}");
            string subsequentIndex=Emit(subsequent,CountType,$"tadd.checked {nextIndex}, {Const(subsequent,CountType,1)}");
            subsequent.Terminator=$"br {Target(header,[subsequentIndex,nextCombined])}";

            string finalText=Fresh();join.Parameters.Add($"{finalText}: {TirType.String}");
            string closing=TextConstant(join,"]");
            current=join;
            return Emit(join,TirType.String,$"text.concat {finalText}, {closing}");
        }
        /// <summary>
        /// Emit a canonical TIR text literal using the shared text escaping routine.
        /// </summary>
        /// <param name="block">Block receiving the literal instruction.</param>
        /// <param name="value">Unicode string to quote into TIR syntax.</param>
        /// <returns>SSA identifier of the immutable text constant.</returns>
        private string TextConstant(Block block,string value)=>Emit(block,TirType.String,$"text.const {TextLiterals.Quote(value,false)}");
        /// <summary>
        /// Recognize and lower field assignments/updates, reconstruct the affected receiver
        /// and update its binding; report whether the statement was handled.
        /// </summary>
        /// <param name="statement">Parsed potential field mutation.</param>
        /// <param name="env">Current lexical bindings, updated after receiver reconstruction.</param>
        /// <param name="current">Current live block, updated by replacement evaluation.</param>
        /// <returns>True if a stored struct field was recognized and updated; false leaves handling to another path.</returns>
        private bool TrySetStructField(Statement statement,Dictionary<string,Binding> env,ref Block current)
        {
            if(!TryStructField(statement.Destination!,env,out _))return false;
            var (path,bound)=BindFieldUpdate(statement,env);
            string value=CopyAtBoundary(bound,Value(bound,env,ref current),current);
            WriteReceiver(path,value,env);return true;
        }
    }
}
