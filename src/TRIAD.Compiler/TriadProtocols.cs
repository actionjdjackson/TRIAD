using Triad.Tir;

namespace Triad.Language;

/// <summary>
/// Compile-time protocol conformance and generic function specialization; no dynamic protocol
/// dispatch is emitted.
/// </summary>
public static partial class TriadCompiler
{
    /// <summary>
    /// A generic source type parameter represented by a compiler-only type and its required
    /// protocol.
    /// </summary>
    /// <param name="Name">Source generic parameter name.</param>
    /// <param name="Type">Compiler-only placeholder type.</param>
    /// <param name="Constraint">Required source protocol.</param>
    private sealed record GenericTypeParameter(string Name,TirType Type,ProtocolDefinition Constraint);
    /// <summary>
    /// A protocol member signature and whether its declaration supplies a default
    /// implementation.
    /// </summary>
    /// <param name="Signature">Callable declaration specifying the requirement.</param>
    /// <param name="HasDefault">Whether the protocol supplies a default body.</param>
    private sealed record ProtocolMember(Function Signature,bool HasDefault);
    /// <summary>
    /// A source protocol's identity, defining module, visibility and required member
    /// signatures.
    /// </summary>
    /// <param name="At">Declaration token.</param>
    /// <param name="Name">Protocol name.</param>
    /// <param name="Public">Whether the protocol is exported.</param>
    /// <param name="Owner">Defining compiler module.</param>
    /// <param name="Members">Required members and optional defaults indexed by member name.</param>
    private sealed record ProtocolDefinition(Token At,string Name,bool Public,Compiler Owner,
        Dictionary<string,ProtocolMember> Members);
    /// <summary>
    /// Recognize a compiler-only generic placeholder type rather than a concrete executable
    /// TIR type.
    /// </summary>
    /// <param name="type">Candidate compiler type.</param>
    /// <returns>True for a compiler-only generic placeholder kind.</returns>
    private static bool IsGenericType(TirType type)=>type.Kind.StartsWith("generic ",StringComparison.Ordinal);

    /// <summary>
    /// Compiler-session helpers for protocol parsing, conformance and specialization.
    /// </summary>
    private sealed partial class Compiler
    {
        /// <summary>
        /// Read a possibly module-qualified source declaration name while retaining
        /// diagnostic coordinates.
        /// </summary>
        /// <returns>Consumed identifier or two-part qualified name token preserving source location.</returns>
        private Token QualifiedName()
        {
            var first=Name();
            if(!Match("."))return first;
            var second=Name();
            return first with {Text=first.Text+"."+second.Text};
        }

        /// <summary>
        /// Resolve a local or explicitly imported protocol, enforcing visibility.
        /// </summary>
        /// <param name="at">Local or module-qualified protocol name token.</param>
        /// <returns>Visible protocol definition.</returns>
        /// <exception cref="TriadException">The name, required explicit import or export is invalid.</exception>
        private ProtocolDefinition FindProtocol(Token at)
        {
            var parts=at.Text.Split('.');
            if(parts.Length>2)throw Error(at,"Qualified protocol names use Module.Protocol.");
            var owner=Context;
            if(parts.Length==2)
            {
                if(!owner.imports.TryGetValue(parts[0],out var imported))
                    throw Error(at,$"Module '{parts[0]}' must be explicitly imported in this file.");
                owner=imported;
            }
            if(!owner.protocols.TryGetValue(parts[^1],out var protocol))
                throw Error(at,$"Unknown protocol '{at.Text}'.");
            if(owner!=Context&&!protocol.Public)
                throw Error(at,$"Protocol '{at.Text}' is private; export it with public protocol.");
            return protocol;
        }

        /// <summary>
        /// Parse generic type parameter declarations with their protocol constraints and
        /// register the placeholder types for subsequent signature parsing.
        /// </summary>
        /// <returns>Parsed ordered constrained generic parameters; empty when no generic list is present.</returns>
        private GenericTypeParameter[] ParseGenericTypeParameters()
        {
            if(!Match("<"))return [];
            var result=new List<GenericTypeParameter>();
            do
            {
                var name=Name();
                if(genericTypeParameters.ContainsKey(name.Text)||result.Any(parameter=>parameter.Name==name.Text))
                    throw Error(name,$"Duplicate generic type parameter '{name.Text}'.");
                Expect(":");
                var constraint=FindProtocol(QualifiedName());
                var type=new TirType("generic "+name.Text,0);
                genericTypeParameters.Add(name.Text,type);
                result.Add(new(name.Text,type,constraint));
            }while(Match(","));
            Expect(">");
            return result.ToArray();
        }

        /// <summary>
        /// Parse a protocol declaration with method signatures and optional default
        /// implementations using its lexical algebra and rounding context.
        /// </summary>
        /// <param name="exported">Whether the protocol is exported.</param>
        /// <param name="algebra">Lexical algebra of declared/default members.</param>
        /// <param name="rounding">Lexical rounding mode of declared/default members.</param>
        private void ParseProtocol(bool exported,string algebra,string rounding)
        {
            var name=Name();
            if(functions.ContainsKey(name.Text)||constants.ContainsKey(name.Text)||enums.ContainsKey(name.Text)||
               structs.ContainsKey(name.Text)||algebras.ContainsKey(name.Text)||protocols.ContainsKey(name.Text))
                throw Error(name,$"Duplicate declaration '{name.Text}'.");
            var members=new Dictionary<string,ProtocolMember>(StringComparer.Ordinal);
            var definition=new ProtocolDefinition(name,name.Text,exported,this,members);
            protocols.Add(name.Text,definition);
            var selfType=new TirType("protocol "+source+":"+name.Text,0);
            Expect("{");
            while(!Match("}"))
            {
                bool visible=Match("public");
                bool mutating=Match("mutating");
                var kind=Take();
                if(kind.Text!="func")throw Error(kind,"Protocols may declare instance method requirements only.");
                var methodName=Name();
                if(methodName.Text is "toString" or "rawValue" or "init")
                    throw Error(methodName,"This member name is reserved and cannot be a protocol requirement.");
                var parameters=Parameters();
                Expect("->");
                var result=Type(out var nominalResult,allowVoid:true);
                bool hasDefault=Current.Text=="{";
                var body=hasDefault?Body():[];
                if(!hasDefault)EndStatement();
                var signature=new Function(methodName,name.Text+"."+methodName.Text,
                    [new("self",selfType),..parameters],result,body,algebra,
                    Rounding:rounding,Public:exported||visible,ReturnNominal:nominalResult,Mutating:mutating){Owner=this};
                if(!members.TryAdd(methodName.Text,new(signature,hasDefault)))
                    throw Error(methodName,$"Duplicate protocol method '{methodName.Text}'.");
            }
            if(members.Count==0)throw Error(name,"A protocol must declare at least one method.");
            Match(";");
        }

        /// <summary>
        /// Check declared struct conformances against protocol requirements across the loaded
        /// modules, incorporating applicable defaults.
        /// </summary>
        /// <param name="modules">Loaded compiler modules whose structures and conformances are checked.</param>
        private void ValidateProtocols(IEnumerable<Compiler> modules)
        {
            foreach(var module in modules)
            foreach(var structure in module.structs.Values)
            {
                var defaultMethods=new Dictionary<string,List<(ProtocolDefinition Protocol,ProtocolMember Member)>>(StringComparer.Ordinal);
                foreach(var protocol in structure.Protocols)
                foreach(var (name,member) in protocol.Members)
                {
                    if(structure.Methods.TryGetValue(name,out var implementation))
                    {
                        ValidateProtocolMethod(structure,protocol,member.Signature,implementation);
                        continue;
                    }
                    if(!member.HasDefault)
                        throw module.Error(structure.At,$"Struct '{structure.At.Text}' does not implement required method '{name}' from protocol '{protocol.Name}'.");
                    if(!defaultMethods.TryGetValue(name,out var candidates))
                        defaultMethods.Add(name,candidates=[]);
                    candidates.Add((protocol,member));
                }
                foreach(var (name,candidates) in defaultMethods)
                {
                    if(candidates.Count!=1)
                        throw module.Error(structure.At,$"Conflicting default implementations for method '{name}' on struct '{structure.At.Text}'.");
                    var (protocol,member)=candidates[0];
                    var requirement=member.Signature;
                    structure.Methods.Add(name,requirement with
                    {
                        Name=structure.At.Text+"."+name,
                        Parameters=[new("self",structure.Type,Constraint:protocol),..requirement.Parameters.Skip(1)],
                        Owner=protocol.Owner
                    });
                }
            }
        }

        /// <summary>
        /// Compare the implementing method with its protocol requirement, checking signature,
        /// receiver behavior, return types and visibility.
        /// </summary>
        /// <param name="structure">Struct declaring conformance.</param>
        /// <param name="protocol">Protocol defining the requirement.</param>
        /// <param name="requirement">Required method signature.</param>
        /// <param name="implementation">Actual struct method definition.</param>
        private void ValidateProtocolMethod(StructDefinition structure,ProtocolDefinition protocol,
            Function requirement,Function implementation)
        {
            bool matches=!implementation.Static&&!implementation.Computed&&!implementation.Initializer&&
                implementation.Mutating==requirement.Mutating&&
                implementation.ReturnType==requirement.ReturnType&&
                ReferenceEquals(implementation.ReturnNominal,requirement.ReturnNominal)&&
                implementation.Parameters.Length==requirement.Parameters.Length&&
                implementation.Parameters.Skip(1).Zip(requirement.Parameters.Skip(1))
                    .All(pair=>pair.First.Type==pair.Second.Type&&ReferenceEquals(pair.First.Nominal,pair.Second.Nominal));
            if(!matches)
                throw structure.Owner.Error(implementation.At,$"Method '{implementation.Name}' does not match protocol '{protocol.Name}' requirement '{requirement.Name}'.");
            if(requirement.Public&&!implementation.Public)
                throw structure.Owner.Error(implementation.At,$"Method '{implementation.Name}' must be public to satisfy protocol '{protocol.Name}'.");
        }

        /// <summary>
        /// Infer concrete generic arguments from a call's operands and expected result;
        /// enforce protocol conformance and construct a specialized function for bounded
        /// inlining.
        /// </summary>
        /// <param name="function">Generic function declaration, or an already concrete callable.</param>
        /// <param name="arguments">Parsed positional argument expressions.</param>
        /// <param name="env">Current lexical bindings used for type inference.</param>
        /// <param name="expected">Contextual result type, if known.</param>
        /// <param name="callAt">Source call token for inference errors.</param>
        /// <param name="nesting">Current recursive inference depth.</param>
        /// <returns>Callable specialized to concrete types, or the original callable if already nongeneric.</returns>
        private Function SpecializeFunction(Function function,Expr[] arguments,Dictionary<string,Binding> env,
            TirType? expected,Token callAt,int nesting)
        {
            if(function.TypeParameters.Length==0)return function;
            if(arguments.Length!=function.Parameters.Length)
                throw Error(callAt,$"Function '{function.Name}' expects {function.Parameters.Length} arguments.");
            var substitutions=new Dictionary<TirType,TirType>();
            // Unify a generic placeholder pattern with a concrete inferred type and reject
            // conflicting deductions.
            void Infer(TirType pattern,TirType? actual,Token at)
            {
                if(actual is null)return;
                if(IsGenericType(pattern))
                {
                    if(substitutions.TryGetValue(pattern,out var previous)&&previous!=actual)
                        throw Error(at,$"Generic type parameter '{pattern.Kind[8..]}' is inferred as both {previous} and {actual}.");
                    substitutions[pattern]=actual;
                }
                else if(pattern.Kind=="buf"&&actual.Kind=="buf")
                    Infer(pattern.ElementType!,actual.ElementType,at);
            }
            for(int i=0;i<arguments.Length;i++)
                Infer(function.Parameters[i].Type,Natural(arguments[i],env,nesting+1),arguments[i].At);
            Infer(function.ReturnType,expected,callAt);
            foreach(var parameter in function.TypeParameters)
            {
                if(!substitutions.TryGetValue(parameter.Type,out var actual))
                    throw Error(callAt,$"Cannot infer generic type parameter '{parameter.Name}' for '{function.Name}'.");
                if(!IsStruct(actual)||!structTypes.TryGetValue(actual,out var structure))
                    throw Error(callAt,$"Type parameter '{parameter.Name}' constrained by protocol '{parameter.Constraint.Name}' requires a struct type.");
                if(!structure.Protocols.Contains(parameter.Constraint))
                    throw Error(callAt,$"Type '{actual}' does not conform to protocol '{parameter.Constraint.Name}'.");
            }
            // Replace a compiler-only generic type with its inferred concrete type.
            TirType Replace(TirType type)
            {
                if(substitutions.TryGetValue(type,out var replacement))return replacement;
                if(type.Kind=="buf")return TirType.Buffer(Replace(type.ElementType!));
                return type;
            }
            // Clone a statement with specialized type annotations, protocol constraints and
            // recursively specialized statement bodies; expression syntax is retained.
            Statement ReplaceStatement(Statement statement)=>statement with
            {
                Type=statement.Type is null?null:Replace(statement.Type),
                Constraint=statement.Type is not null&&IsGenericType(statement.Type)
                    ?function.TypeParameters.First(item=>item.Type==statement.Type).Constraint
                    :statement.Constraint,
                Body=statement.Body is null?null:ReplaceStatements(statement.Body),
                Else=statement.Else is null?null:ReplaceStatements(statement.Else),
                Arms=statement.Arms?.ToDictionary(pair=>pair.Key,pair=>ReplaceStatements(pair.Value)),
                Initializer=statement.Initializer is null?null:ReplaceStatement(statement.Initializer),
                Step=statement.Step is null?null:ReplaceStatement(statement.Step)
            };
            // Apply generic substitutions to each statement in a body while preserving source
            // ordering.
            List<Statement> ReplaceStatements(List<Statement> statements)=>statements.Select(ReplaceStatement).ToList();
            return function with
            {
                Parameters=function.Parameters.Select(parameter=>parameter with
                {
                    Type=Replace(parameter.Type),
                    Constraint=IsGenericType(parameter.Type)
                        ?function.TypeParameters.First(item=>item.Type==parameter.Type).Constraint
                        :parameter.Constraint
                }).ToArray(),
                ReturnType=Replace(function.ReturnType),
                ReturnConstraint=IsGenericType(function.ReturnType)
                    ?function.TypeParameters.First(item=>item.Type==function.ReturnType).Constraint
                    :function.ReturnConstraint,
                Body=ReplaceStatements(function.Body),
                TypeParameters=[],
                GenericSpecialization=true
            };
        }

        /// <summary>
        /// Recover protocol restrictions from an expression so specialization cannot expose
        /// unrelated concrete-type members at a constrained call site.
        /// </summary>
        /// <param name="expression">Parsed expression whose constraint is queried.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="nesting">Current recursive inference depth.</param>
        /// <returns>Protocol restriction retained by the expression, otherwise null.</returns>
        private ProtocolDefinition? ConstraintOfExpression(Expr expression,Dictionary<string,Binding> env,int nesting=0)
        {
            expression=QualifiedMember(expression,env);
            if(expression.Left is null&&expression.Right is null&&expression.Arguments is null&&
               expression.Choices is null&&env.TryGetValue(expression.At.Text,out var binding))
                return binding.Constraint;
            if(expression.Choices is not null)
            {
                var constraints=expression.Choices.Select(choice=>ConstraintOfExpression(choice,env,nesting+1)).ToArray();
                return constraints.Length>0&&constraints.All(constraint=>constraint==constraints[0])?constraints[0]:null;
            }
            if(expression.Left is not null||expression.Right is not null||expression.Arguments is null||expression.ExplicitType is not null||
               expression.At.Text is "BandedComparison" or "#interpolation" or "#array"||
               FloatClassName(expression.At.Text) is not null||IsArrayExpression(expression)||
               TryEnumFromRaw(expression.At,out _))
                return null;
            if(FindStruct(expression.At)is not null)return null;
            var parts=expression.At.Text.Split('.');
            var owner=Context;
            if(parts.Length==2)
            {
                if(!Context.imports.TryGetValue(parts[0],out owner))return null;
            }
            else if(parts.Length!=1)return null;
            if(!owner.functions.TryGetValue(parts[^1],out var function))return null;
            return GenericReturnConstraint(function,expression.Arguments,env,null,nesting+1);
        }

        /// <summary>
        /// Propagate the appropriate return constraint of a generic call using inferred
        /// argument restrictions and the surrounding expected constraint.
        /// </summary>
        /// <param name="function">Callable whose return type or parameter is examined.</param>
        /// <param name="arguments">Parsed argument expressions in signature order.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="expectedConstraint">Contextual return constraint to use when none is inferred.</param>
        /// <param name="nesting">Current recursive inference depth.</param>
        /// <returns>Explicit or propagated protocol constraint, otherwise null.</returns>
        private ProtocolDefinition? GenericReturnConstraint(Function function,Expr[] arguments,
            Dictionary<string,Binding> env,ProtocolDefinition? expectedConstraint,int nesting)
        {
            if(function.TypeParameters.Length==0||!IsGenericType(function.ReturnType))
                return function.ReturnConstraint;
            if(arguments.Length!=function.Parameters.Length)return expectedConstraint;
            var returnedParameter=function.TypeParameters.First(parameter=>parameter.Type==function.ReturnType);
            for(int i=0;i<function.Parameters.Length;i++)
            {
                if(function.Parameters[i].Type!=returnedParameter.Type)continue;
                var constraint=ConstraintOfExpression(arguments[i],env,nesting+1);
                if(constraint is not null)return constraint;
            }
            return expectedConstraint;
        }
    }
}
