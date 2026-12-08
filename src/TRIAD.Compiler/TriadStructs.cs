using Triad.Tir;

namespace Triad.Language;

public static partial class TriadCompiler
{
    private sealed record StructField(string Name,TirType Type,bool Mutable,bool Public,EnumDefinition? Nominal);
    private sealed record StructDefinition(Token At,TirType Type,bool Public,Compiler Owner,List<StructField> Fields)
    {
        public Dictionary<string,Function> Methods { get; }=new(StringComparer.Ordinal);
    }
    private static bool IsStruct(TirType? type)=>type?.Kind.StartsWith("struct ",StringComparison.Ordinal)==true;

    private sealed partial class Compiler
    {
        private readonly Dictionary<string,StructDefinition> structs=new(StringComparer.Ordinal);
        // These source-only type handles never enter emitted TIR. Aggregate values
        // retain their shape until block parameters/edges are recursively flattened.
        private readonly Dictionary<TirType,StructDefinition> structTypes=[];
        private readonly Dictionary<string,string[]> aggregates=new(StringComparer.Ordinal);
        private int aggregateSerial;
        private string Pack(string[] values){Work();string id="#struct"+aggregateSerial++;aggregates.Add(id,values);return id;}
        private IEnumerable<string> Flatten(string value)=>aggregates.TryGetValue(value,out var fields)?fields.SelectMany(Flatten):[value];
        private string AddValueParameters(Block block,TirType type)
        {
            if(IsStruct(type))return Pack(structTypes[type].Fields.Select(f=>AddValueParameters(block,f.Type)).ToArray());
            Work();string name=Fresh();block.Parameters.Add($"{name}: {type}");return name;
        }
        private string DefaultValue(TirType type,Block block)=>IsStruct(type)
            ?Pack(structTypes[type].Fields.Select(f=>DefaultValue(f.Type,block)).ToArray())
            :type.Kind=="buf"?Emit(block,type,$"mem.alloc {Const(block,CountType,0)}"):Const(block,type,0);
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
        private void ValidateStructLayouts()
        {
            var sizes=new Dictionary<TirType,(int Leaves,int Depth)>();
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
        }
        private void ParseStruct(bool exported,string algebra,string rounding)
        {
            var name=Name();
            if(structs.ContainsKey(name.Text)||functions.ContainsKey(name.Text)||constants.ContainsKey(name.Text)||enums.ContainsKey(name.Text)||algebras.ContainsKey(name.Text))
                throw Error(name,$"Duplicate declaration '{name.Text}'.");
            var fields=new List<StructField>();
            var typeHandle=new TirType("struct "+source+":"+name.Text,0);
            var definition=new StructDefinition(name,typeHandle,exported,this,fields);
            structs.Add(name.Text,definition);Expect("{");
            while(!Match("}"))
            {
                bool visible=Match("public");bool mutating=Match("mutating");var kind=Take();
                if(kind.Text=="func")
                {
                    var methodName=Name();
                    if(methodName.Text is "toString" or "rawValue"||fields.Any(f=>f.Name==methodName.Text)||definition.Methods.ContainsKey(methodName.Text))
                        throw Error(methodName,"Duplicate or reserved struct member.");
                    var parameters=Parameters();Expect("->");var result=Type(out var nominalResult,allowVoid:true);var body=Body();
                    definition.Methods.Add(methodName.Text,new Function(methodName,name.Text+"."+methodName.Text,
                        [new("self",typeHandle),..parameters],result,body,algebra,Rounding:rounding,Public:visible,ReturnNominal:nominalResult,Mutating:mutating){Owner=this});
                    continue;
                }
                if(mutating)throw Error(kind,"mutating must precede func.");
                if(kind.Text is not ("let" or "var"))throw Error(kind,"Expected a let/var field or func method.");
                var field=Name();
                if(field.Text is "toString" or "rawValue")throw Error(field,"Field name is reserved for a built-in member.");
                Expect(":");var type=Type(out var nominal);EndStatement();
                if(fields.Any(f=>f.Name==field.Text)||definition.Methods.ContainsKey(field.Text))throw Error(field,"Duplicate struct field.");
                if(fields.Count>=64)throw Error(field,"A struct may contain at most 64 fields.");
                fields.Add(new(field.Text,type,kind.Text=="var",visible,nominal));
            }
            if(fields.Count==0)throw Error(name,"Empty structs are not supported yet.");
            Match(";");
        }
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
        private bool TryStructField(Expr e,Dictionary<string,Binding> env,out StructField field,int nesting=0)
        {
            field=null!;
            if(e.Left is null||!e.At.Text.StartsWith(".",StringComparison.Ordinal))return false;
            var type=Natural(e.Left,env,nesting+1);
            if(!IsStruct(type))return false;
            var structure=structTypes[type!];
            field=structure.Fields.FirstOrDefault(f=>f.Name==e.At.Text[1..])??throw Error(e.At,"Unknown struct field.");
            if(structure.Owner!=Context&&!field.Public)throw Error(e.At,$"Field '{field.Name}' is private.");
            if(e.Arguments is not null)throw Error(e.At,"Struct methods are not supported yet.");
            return true;
        }
        private Bound BindStruct(Expr e,StructDefinition structure,Dictionary<string,Binding> env,TirType? expected,int nesting)
        {
            if(expected is not null&&expected!=structure.Type)throw Error(e.At,"Struct types must match nominally; implicit conversions are not allowed.");
            if(e.ArgumentNames is null||e.ArgumentNames.Length!=structure.Fields.Count||e.ArgumentNames.Distinct().Count()!=structure.Fields.Count)
                throw Error(e.At,"Struct construction requires every field exactly once, using named arguments.");
            var values=new List<Bound>();
            for(int i=0;i<e.Arguments!.Length;i++)
            {
                var field=structure.Fields.FirstOrDefault(f=>f.Name==e.ArgumentNames[i])??throw Error(e.At,"Unknown constructor field.");
                if(structure.Owner!=Context&&!field.Public)throw Error(e.At,$"Field '{field.Name}' is private; construct this value inside its defining module.");
                values.Add(Bind(e.Arguments[i],env,field.Type,nesting+1,expectedNominal:field.Nominal));
            }
            return new(e.At,structure.Type,"struct-new",Name:string.Join(",",e.ArgumentNames),Choices:values.ToArray());
        }
        private string StructValue(Bound e,Dictionary<string,Binding> env,ref Block current)
        {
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
                values[index]=CopyIfArray(fields[index].Type,Value(e.Choices![i],env,ref current),current);
            }
            return Pack(values);
        }
        private bool TrySetStructField(Statement statement,Dictionary<string,Binding> env,ref Block current)
        {
            var path=new List<string>();var expression=statement.Destination!;
            while(expression.Left is not null&&expression.At.Text.StartsWith(".",StringComparison.Ordinal))
            {path.Insert(0,expression.At.Text[1..]);expression=expression.Left;}
            if(path.Count==0||expression.Left is not null||!env.TryGetValue(expression.At.Text,out var binding)||!IsStruct(binding.Type))return false;
            if(!binding.Mutable)throw Error(statement.At,"Field assignment requires a var binding.");
            var indices=new List<int>();var type=binding.Type;StructField field=null!;
            foreach(string name in path)
            {
                if(!IsStruct(type))throw Error(statement.At,"Field path requires a struct.");
                var structure=structTypes[type];int index=structure.Fields.FindIndex(f=>f.Name==name);
                if(index<0)throw Error(statement.At,"Unknown struct field.");
                field=structure.Fields[index];
                if(!field.Mutable)throw Error(statement.At,$"Field '{name}' is immutable; declare it with var.");
                if(structure.Owner!=Context&&!field.Public)throw Error(statement.At,$"Field '{name}' is private.");
                indices.Add(index);type=field.Type;
            }
            var bound=Bind(statement.Value!,env,type,expectedNominal:field.Nominal);
            string value=CopyIfArray(type,Value(bound,env,ref current),current);
            string Replace(string packed,int level)
            {
                var fields=(string[])aggregates[packed].Clone();int index=indices[level];
                fields[index]=level==indices.Count-1?value:Replace(fields[index],level+1);return Pack(fields);
            }
            env[expression.At.Text]=binding with {Value=Replace(env[expression.At.Text].Value,0)};return true;
        }
    }
}
