using Triad.Architecture;
using Triad.Tir;

namespace Triad.Language;

public static partial class TriadCompiler
{
    private static bool ProtectedFloatOrChar(TirType t) => t == TirType.Tf(18,9) || t == TirType.Tf(21,6) || t == TirType.Char;
    private static readonly TirType CountType=TirType.Ti(40);
    private static bool IsArrayExpression(Expr e)=>e.At.Text is "#array" or "#index"||e.At.Text.StartsWith(".",StringComparison.Ordinal);
    private sealed partial class Compiler
    {
        private TirType? ArrayNatural(Expr e,Dictionary<string,Binding> env,int nesting)
        {
            if(nesting>128)throw Error(e.At,"Expression depth exceeds 128.");
            if(e.At.Text=="#array")
            {
                var element=e.Arguments!.Select(a=>Natural(a,env,nesting+1)).FirstOrDefault(t=>t is not null);
                if(element==TirType.Void)throw Error(e.At,"Void calls cannot be array elements.");
                if(IsStruct(element))throw Error(e.At,"Arrays of structs are not supported yet.");
                if(element?.Kind=="buf")throw Error(e.At,"Nested arrays are not supported.");
                return element is null?null:TirType.Buffer(element);
            }
            var receiver=Natural(e.Left!,env,nesting+1);
            return e.At.Text switch {".count"=>CountType,"#index"=>receiver==TirType.String?TirType.Char:receiver?.ElementType,".pop" when e.Arguments is null or {Length:0}=>receiver?.ElementType,_=>receiver};
        }
        private Bound BindIndex(Expr e,Dictionary<string,Binding> env,int nesting)
        {
            var value=Bind(e,env,Natural(e,env,nesting)??CountType,nesting);
            if(value.Type.Kind!="ti")throw Error(e.At,"Array indices and pop counts require ti<N> values.");
            return value;
        }
        private Bound BindArray(Expr e,Dictionary<string,Binding> env,TirType? expected,int nesting)
        {
            if(e.At.Text=="#array")
            {
                var type=expected??ArrayNatural(e,env,nesting)??TirType.Buffer(TirType.Ti(12));
                if(type.Kind!="buf")throw Error(e.At,"An array literal requires an array type.");
                return new(e.At,type,"array-literal",Choices:e.Arguments!.Select(a=>Bind(a,env,type.ElementType,nesting)).ToArray());
            }
            bool copying=e.At.Text is ".copy" or ".deepCopy";
            var receiver=Bind(e.Left!,env,copying && expected?.Kind=="buf"?expected:null,nesting);
            if(copying)
            {
                if(e.Arguments is not {Length:0})throw Error(e.At,"Explicit copy methods require parentheses and no arguments.");
                return ExplicitCopy(receiver,e.At,e.At.Text==".deepCopy");
            }
            if(receiver.Type==TirType.String)
            {
                if(e.At.Text=="#index")return new(e.At,TirType.Char,"text-at",Left:receiver,Right:BindIndex(e.Right!,env,nesting));
                if(e.At.Text==".count"&&e.Arguments is null)return new(e.At,CountType,"text-count",Left:receiver);
                if(e.At.Text==".slice"&&e.Arguments is {Length:2})return new(e.At,TirType.String,"text-slice",Left:receiver,Choices:e.Arguments.Select(a=>BindIndex(a,env,nesting)).ToArray());
                throw Error(e.At,"Strings are immutable; supported access is string.count, string[index], string.slice(start, count), string.copy(), and string.deepCopy().");
            }
            if(receiver.Type.Kind!="buf")throw Error(e.At,"Array operations require an array receiver.");
            if(e.At.Text=="#index")return new(e.At,receiver.Type.ElementType!,"array-index",Left:receiver,Right:BindIndex(e.Right!,env,nesting));
            if(e.At.Text==".count")
            {
                if(e.Arguments is not null)throw Error(e.At,"Use array.count without parentheses.");
                return new(e.At,CountType,"array-count",Left:receiver);
            }
            if(e.At.Text is not (".push" or ".pop"))throw Error(e.At,"Unknown array member; expected count, push, or pop.");
            if(receiver.Operation!="name"||!env[receiver.Name!].Mutable)throw Error(e.At,"push/pop require a named mutable array declared with var.");
            if(e.At.Text==".push")
            {
                if(e.Arguments is not {Length:1})throw Error(e.At,"push expects one element or matching array.");
                var argument=e.Arguments[0];var type=Natural(argument,env,nesting);
                bool array=argument.At.Text=="#array"||type?.Kind=="buf";
                var value=Bind(argument,env,array?receiver.Type:receiver.Type.ElementType,nesting);
                return new(e.At,receiver.Type,"array-push",Name:receiver.Name,Left:receiver,Right:value);
            }
            if(e.Arguments is {Length:>1})throw Error(e.At,"pop accepts zero or one count argument.");
            bool many=e.Arguments is {Length:1};
            return new(e.At,many?receiver.Type:receiver.Type.ElementType!,many?"array-pop-many":"array-pop",Name:receiver.Name,Left:receiver,
                Right:many?BindIndex(e.Arguments![0],env,nesting):null);
        }
        // Strings are leaves, so shallow and deep copies have the same
        // allocation effect. Primitive value scalars already copy by value.
        // Array assignment/mutability and graph copies are separate contracts.
        private Bound ExplicitCopy(Bound value,Token at,bool deep)
        {
            if(value.Type==TirType.String)return new(at,TirType.String,"text-copy",Left:value);
            if(deep && value.Type==TirType.Buffer(TirType.String))
                return new(at,value.Type,"array-deep-copy",Left:value);
            if(value.Type.Kind=="buf")
                return new(at,value.Type,"array-copy",Left:value);
            if(value.Type.IsScalar||value.Type.IsFloat||value.Type==TirType.Char)return value;
            throw Error(at,"Explicit copy currently supports scalar values, strings and arrays. Aggregate copies are deferred.");
        }
        private void Effect(Block b,string op){Work();b.Instructions.Add(op);}
        private string CopyAtBoundary(Bound expression,string value,Block current)=>
            expression.Operation is "array-copy" or "array-deep-copy"?value:CopyIfArray(expression.Type,value,current);
        // Same-SSA mutable aliases need no additional VM home. If control flow
        // forwards an alias into a distinct home, normal HREF ownership handles it.
        // Do not treat temporary expression results or interprocedural boundaries
        // as named source bindings.
        private string BindArrayLocal(Bound expression,string value,Block current,
            Dictionary<string,Binding> env,bool mutable,string? update)
        {
            bool identity=StringArrayIdentities && expression.Type==TirType.Buffer(TirType.String);
            if(update=="~=")
            {
                if(!identity)throw Error(expression.At,"Snapshot assignment requires the experimental string-array identity source profile.");
                return Emit(current,expression.Type,$"mem.snapshot {value}");
            }
            if(identity && (update is null or "=") && expression.Operation=="name")
            {
                if(mutable && env[expression.Name!].Mutable)return value;
                return Emit(current,expression.Type,$"mem.snapshot {value}");
            }
            return CopyAtBoundary(expression,value,current);
        }
        private string CopyIfArray(TirType type,string value,Block current)=>IsStruct(type)
            ?Pack(structTypes[type].Fields.Select((f,i)=>CopyIfArray(f.Type,aggregates[value][i],current)).ToArray())
            :type.Kind=="buf"?Emit(current,type,$"mem.copy {value}"):value;
        // Indexed reads/writes capture their parent before evaluating later
        // operands. A push/pop mutation during that evaluation must replace
        // the receiver rather than changing the captured parent in place.
        // Track the scope (not an SSA name, which may change at a merge);
        // conservatively detach string receivers while it is active.
        private int capturedStringArrayDepth;
        private string ValueWithCapturedStringArray(Bound e,Dictionary<string,Binding> env,
            ref Block current,bool captured)
        {
            if(!captured)return Value(e,env,ref current);
            capturedStringArrayDepth++;
            try{return Value(e,env,ref current);}
            finally{capturedStringArrayDepth--;}
        }
        private string DetachCapturedStringReceiver(string name,Binding binding,
            Dictionary<string,Binding> env,Block current)
        {
            if(capturedStringArrayDepth==0||binding.Type.ElementType!=TirType.String)return binding.Value;
            // The old capture rule rebinds just one name. That would split an
            // intentional alias. Defer this evaluation-order corner to B3.
            if(StringArrayIdentities)
                throw Error(Current,"Nested string-array mutation during index evaluation is deferred in the identity profile.");
            // Preserve capacity/fixed policy as well as live contents; the
            // protected shallow copy retains each child edge independently.
            string copy=Emit(current,binding.Type,$"mem.copy {binding.Value}");
            env[name]=binding with {Value=copy};
            return copy;
        }
        private void GrowingPush(string source, string argument, TirType elementType, ArrayGrowthPolicy policy, ref Block current)
        {
            var growthCountType = TirType.Ti(ExpandedMemoryGeometry.WordTrits);
            var (numerator, denominator) = policy switch
            {
                ArrayGrowthPolicy.ThreeHalves => (3, 2),
                ArrayGrowthPolicy.Double => (2, 1),
                ArrayGrowthPolicy.Triple => (3, 1),
                _ => throw new ArgumentOutOfRangeException(nameof(policy))
            };
            string len=Emit(current,growthCountType,$"mem.len {source}"), cap=Emit(current,growthCountType,$"mem.capacity {source}");
            string space=Emit(current,TirType.Trit,$"tcmp3 {len}, {cap}");
            var grow=NewBlock();var append=NewBlock();
            current.Terminator=$"switch3 {space}, {append.Name}, {grow.Name}, {grow.Name}";
            string zero=Const(grow,growthCountType,0),one=Const(grow,growthCountType,1);
            string empty=Emit(grow,TirType.Trit,$"tcmp3 {cap}, {zero}");
            var first=NewBlock();var scale=NewBlock();var reserve=NewBlock();
            grow.Terminator=$"switch3 {empty}, {first.Name}, {first.Name}, {scale.Name}";
            first.Terminator=$"br {reserve.Name}({one})";
            string num=Const(scale,growthCountType,numerator),den=Const(scale,growthCountType,denominator);
            string product=Emit(scale,growthCountType,$"tmul.checked {cap}, {num}");
            string adjust=Const(scale,growthCountType,denominator-1);
            string rounded=Emit(scale,growthCountType,$"tadd.checked {product}, {adjust}");
            string candidate=Emit(scale,growthCountType,$"tdiv.checked {rounded}, {den}");
            // Managed parents have one extra ownership header word.
            int maximum=ExpandedMemoryGeometry.MaximumSingleWordArrayCapacity-(elementType==TirType.String?1:0);
            string max=Const(scale,growthCountType,maximum);
            string limit=Emit(scale,TirType.Trit,$"tcmp3 {candidate}, {max}");
            var normal=NewBlock();var clamp=NewBlock();
            scale.Terminator=$"switch3 {limit}, {normal.Name}, {normal.Name}, {clamp.Name}";
            normal.Terminator=$"br {reserve.Name}({candidate})";
            clamp.Terminator=$"br {reserve.Name}({max})";
            string minimum=Fresh();reserve.Parameters.Add($"{minimum}: {growthCountType}");
            Effect(reserve,$"mem.reserve {source}, {minimum}");
            reserve.Terminator=$"br {append.Name}";
            Effect(append,$"mem.push.inplace {source}, {argument}");
            current=append;
        }
        private string ArrayValue(Bound e,Dictionary<string,Binding> env,ref Block current)
        {
            if(e.Operation=="array-copy")
            {
                string copySource=Value(e.Left!,env,ref current);
                return Emit(current,e.Type,$"mem.copy {copySource}");
            }
            if(e.Operation=="array-literal")
            {
                string length=Const(current,CountType,e.Choices!.Length),buffer=Emit(current,e.Type,$"mem.alloc {length}");
                for(int i=0;i<e.Choices.Length;i++)
                {
                    string value=Value(e.Choices[i],env,ref current),index=Const(current,CountType,i);
                    Effect(current,$"mem.store {buffer}, {index}, {value}");
                }
                return buffer;
            }
            if(e.Operation is "array-count" or "array-index")
            {
                string buffer=Value(e.Left!,env,ref current);
                if(e.Operation=="array-count")return Emit(current,CountType,$"mem.len {buffer}");
                string index=ValueWithCapturedStringArray(e.Right!,env,ref current,
                    e.Left!.Type.ElementType==TirType.String);
                return Emit(current,e.Type,$"mem.load {buffer}, {index}");
            }
            // Arguments execute first. A nested pop/push updates the receiver before
            // this mutation, so a.push(a.pop) removes and then re-appends its last item.
            string? argument=e.Right is null?null:Value(e.Right,env,ref current);
            var binding=env[e.Name!];string source=binding.Value;
            bool identity=StringArrayIdentities && binding.Type.ElementType==TirType.String;
            if(e.Operation=="array-push")
            {
                var argumentType=e.Right!.Type;
                if((StringArrayBulkMutation || identity) && binding.Type.ElementType==TirType.String && argumentType==binding.Type)
                {
                    int bulkPolicy=AdaptivePush || identity?-1:GrowthPolicy switch
                    {
                        ArrayGrowthPolicy.ThreeHalves=>1,
                        ArrayGrowthPolicy.Double=>2,
                        ArrayGrowthPolicy.Triple=>3,
                        _=>throw new InvalidOperationException("Bulk mutation requires an experimental growth policy.")
                    };
                    source=DetachCapturedStringReceiver(e.Name!,binding,env,current);
                    Effect(current,$"mem.push.many {source}, {argument}, {bulkPolicy}");
                    return source;
                }
                if((AdaptivePush || identity) && (argumentType is { Kind: "ti", Width: >= 1 and <= 27 } || ProtectedFloatOrChar(argumentType) || argumentType==TirType.String))
                {
                    source=DetachCapturedStringReceiver(e.Name!,binding,env,current);
                    Effect(current,$"mem.push.adaptive {source}, {argument}");
                    return source;
                }
                if(GrowthPolicy is { } policy && (argumentType.Kind=="ti" || ProtectedFloatOrChar(argumentType) || argumentType==TirType.String))
                {
                    source=DetachCapturedStringReceiver(e.Name!,binding,env,current);
                    GrowingPush(source,argument!,argumentType,policy,ref current);
                    return source;
                }
                if(argumentType.Kind!="buf")
                {
                    string one=Const(current,CountType,1),single=Emit(current,binding.Type,$"mem.alloc {one}"),zero=Const(current,CountType,0);
                    Effect(current,$"mem.store {single}, {zero}, {argument}");argument=single;
                }
                string combined=Emit(current,binding.Type,$"mem.concat {source}, {argument}");
                env[e.Name!]=binding with {Value=combined};return combined;
            }
            if(e.Operation=="array-pop" && ((GrowthPolicy is not null && (e.Type.Kind=="ti" || ProtectedFloatOrChar(e.Type) || e.Type==TirType.String)) ||
                ((AdaptivePush || identity) && (e.Type is { Kind: "ti", Width: >= 1 and <= 27 } || ProtectedFloatOrChar(e.Type) || e.Type==TirType.String))))
            {
                source=DetachCapturedStringReceiver(e.Name!,binding,env,current);
                return Emit(current,e.Type,$"mem.pop {source}");
            }
            if((StringArrayBulkMutation || identity) && e.Operation=="array-pop-many" && binding.Type.ElementType==TirType.String)
            {
                string bulkCount=e.Right!.Type==CountType?argument!:Emit(current,CountType,$"tconvert.checked {argument}");
                source=DetachCapturedStringReceiver(e.Name!,binding,env,current);
                return Emit(current,binding.Type,$"mem.pop.many {source}, {bulkCount}");
            }
            string lengthValue=Emit(current,CountType,$"mem.len {source}");
            string count=argument is null?Const(current,CountType,1):e.Right!.Type==CountType?argument:Emit(current,CountType,$"tconvert.checked {argument}");
            string remaining=Emit(current,CountType,$"tsub.checked {lengthValue}, {count}");
            string removed=e.Operation=="array-pop"?Emit(current,e.Type,$"mem.load {source}, {remaining}")
                :Emit(current,binding.Type,$"mem.slice {source}, {remaining}, {count}");
            string start=Const(current,CountType,0);
            string shortened=Emit(current,binding.Type,$"mem.slice {source}, {start}, {remaining}");
            env[e.Name!]=binding with {Value=shortened};return removed;
        }
        private Block? LowerFor(Statement statement,Dictionary<string,Binding> env,Block current)
        {
            if(env.ContainsKey(statement.Name!))throw Error(statement.At,"Loop variable cannot shadow an existing name.");
            if(statement.Value!.At.Text is "..." or "..<")return LowerRangeFor(statement,env,current);
            var iterable=Bind(statement.Value!,env);
            if(iterable.Type.Kind!="buf"&&iterable.Type!=TirType.String)throw Error(statement.At,"for-in requires an array or string.");
            string value=Value(iterable,env,ref current),snapshot=CopyAtBoundary(iterable,value,current);
            string id=Fresh(),arrayName="#array"+id,indexName="#index"+id;
            var scoped=new Dictionary<string,Binding>(env){[arrayName]=new(iterable.Type,false,snapshot),[indexName]=new(CountType,true,Const(current,CountType,0))};
            Token At(string s)=>statement.At with {Text=s};
            Expr NameExpr(string s)=>new(At(s));
            var array=NameExpr(arrayName);var index=NameExpr(indexName);
            Expr length=new(At(".count"),Left:array);
            if(iterable.Type==TirType.String)
            {
                string countName="#count"+id;
                scoped[countName]=new(CountType,false,Emit(current,CountType,$"text.count {snapshot}"));
                length=NameExpr(countName);
            }
            var condition=new Expr(At("<"),index,length);
            var body=new List<Statement>{new(At("let"),statement.Name,iterable.Type==TirType.String?TirType.Char:iterable.Type.ElementType,Value:new(At("#index"),Left:array,Right:index)),
                new(At("@"),Algebra:"std",Body:[new(At(indexName),indexName,Value:new(At("+"),index,new(At("1"))),Update:"=")])};
            body.AddRange(statement.Body!);
            var lowered=Lower([new(At("while"),Value:condition,Body:body)],scoped,current);
            if(lowered.End is not null)foreach(string name in env.Keys.ToArray())env[name]=lowered.Env[name];
            return lowered.End;
        }
    }
}
