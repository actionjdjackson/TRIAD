using Triad.Architecture;
using Triad.Tir;

namespace Triad.Language;

/// <summary>
/// Array syntax, profile-dependent ownership lowering, capacity/growth operations and
/// collection iteration.
/// </summary>
public static partial class TriadCompiler
{
    /// <summary>
    /// Recognize the protected floating-point and character element formats admitted by the
    /// experimental VM array paths.
    /// </summary>
    /// <param name="t">Candidate array element type.</param>
    /// <returns>True for either protected 27-trit float format or char.</returns>
    private static bool ProtectedFloatOrChar(TirType t) => t == TirType.Tf(18,9) || t == TirType.Tf(21,6) || t == TirType.Char;
    /// <summary>
    /// Test the element-type eligibility of the experimental named-array identity profile.
    /// </summary>
    /// <param name="t">Candidate array element type.</param>
    /// <returns>True for identity-profile eligible scalar, protected float/char, string or complex types.</returns>
    private static bool IdentityArrayElement(TirType t) =>
        t is { IsScalar: true, Width: <= 27 } || ProtectedFloatOrChar(t) || t == TirType.String || t.IsComplex;
    /// <summary>
    /// Test element eligibility for the earlier adaptive mutation profile without widening
    /// its supported scalar set.
    /// </summary>
    /// <param name="t">Candidate array element type.</param>
    /// <returns>True for ti widths 1 through 27, protected float/char, string or complex.</returns>
    private static bool LegacyAdaptiveArrayElement(TirType t) =>
        t is { Kind: "ti", Width: >= 1 and <= 27 } || ProtectedFloatOrChar(t) || t == TirType.String || t.IsComplex;
    private static readonly TirType CountType=TirType.Ti(40);
    /// <summary>
    /// Identify parser nodes that require collection/member binding rather than ordinary
    /// scalar arithmetic.
    /// </summary>
    /// <param name="e">Parsed expression.</param>
    /// <returns>True for recognized array, index, range or member syntax requiring non-scalar binding.</returns>
    private static bool IsArrayExpression(Expr e)=>e.At.Text is "#array" or "#index" or "#range"||e.At.Text.StartsWith(".",StringComparison.Ordinal);
    /// <summary>
    /// Compiler-session helpers for homogeneous arrays, collection expressions and receiver
    /// mutation.
    /// </summary>
    private sealed partial class Compiler
    {
        // Preserve contextual element widths for unconstrained integer literals.
        /// <summary>
        /// Detect whether the leftmost receiver of an array copy, slice, range or concatenation
        /// is an array literal, so contextual widths can reach untyped elements.
        /// </summary>
        /// <param name="expression">Expression to inspect through the supported receiver chain.</param>
        /// <returns>True if the chain ends at an array literal.</returns>
        private static bool HasArrayLiteralReceiver(Expr expression)
        {
            while(expression.Left is { } left && expression.At.Text is "+" or "#range" or ".slice" or ".copy" or ".deepCopy")
                expression=left;
            return expression.At.Text=="#array";
        }
        /// <summary>
        /// Infer an array literal's element type from its first constrained element, or infer
        /// the result type of collection indexing, length, capacity and mutation.
        /// </summary>
        /// <param name="e">Parsed array literal or member expression.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="nesting">Current expression inference depth.</param>
        /// <returns>Natural array/member result type, or null if context must establish it.</returns>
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
            return e.At.Text switch {".count" or ".capacity"=>CountType,"#index"=>receiver==TirType.String?TirType.Char:receiver?.ElementType,".pop" when e.Arguments is null or {Length:0}=>receiver?.ElementType,_=>receiver};
        }
        /// <summary>
        /// Bind a collection index or count in its explicit integer type or the default count
        /// width; reject non-integer indices.
        /// </summary>
        /// <param name="e">Parsed index or count expression.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="nesting">Current binding depth.</param>
        /// <returns>Bound ti expression using its inferred integer type or the default count type.</returns>
        private Bound BindIndex(Expr e,Dictionary<string,Binding> env,int nesting)
        {
            var value=Bind(e,env,Natural(e,env,nesting)??CountType,nesting);
            if(value.Type.Kind!="ti")throw Error(e.At,"Array indices and pop counts require ti<N> values.");
            return value;
        }
        /// <summary>
        /// Type-check array literals, accessors, slices, copies and push/pop syntax. Enforce
        /// the homogeneous element type and named var receiver requirements before lowering
        /// effects.
        /// </summary>
        /// <param name="e">Parsed array, text or collection member syntax.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="expected">Optional contextual result type, used for literal elements and appropriate receivers.</param>
        /// <param name="nesting">Current binding depth.</param>
        /// <returns>Typed collection operation or literal prior to emission.</returns>
        private Bound BindArray(Expr e,Dictionary<string,Binding> env,TirType? expected,int nesting)
        {
            if(e.At.Text=="#array")
            {
                var type=expected??ArrayNatural(e,env,nesting)??TirType.Buffer(TirType.Ti(12));
                if(type.Kind!="buf")throw Error(e.At,"An array literal requires an array type.");
                return new(e.At,type,"array-literal",Choices:e.Arguments!.Select(a=>Bind(a,env,type.ElementType,nesting)).ToArray());
            }
            bool copying=e.At.Text is ".copy" or ".deepCopy";
            var receiver=Bind(e.Left!,env,(copying || e.At.Text is "#range" or ".slice") && expected?.Kind=="buf"?expected:null,nesting);
            if(copying)
            {
                if(e.Arguments is not {Length:0})throw Error(e.At,"Explicit copy methods require parentheses and no arguments.");
                return ExplicitCopy(receiver,e.At,e.At.Text==".deepCopy");
            }
            if(e.At.Text=="#range")
            {
                if(receiver.Type.Kind!="buf" && receiver.Type!=TirType.String)
                    throw Error(e.At,"A range requires an array or string.");
                return new(e.At,receiver.Type,"array-range",Left:receiver,
                    Right:e.Right is null?null:BindIndex(e.Right,env,nesting),
                    Choices:e.Choices!.Select(a=>BindIndex(a,env,nesting)).ToArray(),Text:e.Text);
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
            if(e.At.Text==".capacity")
            {
                if(e.Arguments is not null)throw Error(e.At,"Use array.capacity without parentheses.");
                capacitySyntax=true;
                return new(e.At,CountType,"array-capacity",Left:receiver);
            }
            if(e.At.Text==".count")
            {
                if(e.Arguments is not null)throw Error(e.At,"Use array.count without parentheses.");
                return new(e.At,CountType,"array-count",Left:receiver);
            }
            if(e.At.Text==".slice")
            {
                if(e.Arguments is not {Length:2})throw Error(e.At,"Expected array.slice(start, count).");
                return new(e.At,receiver.Type,"array-slice",Left:receiver,
                    Choices:e.Arguments.Select(a=>BindIndex(a,env,nesting)).ToArray());
            }
            if(e.At.Text is not (".push" or ".pop"))throw Error(e.At,"Unknown array member; expected count, capacity, slice, push, or pop.");
            if(receiver.Operation!="name"||!env[receiver.Name!].Mutable)throw Error(e.At,"push/pop require a named mutable array declared with var.");
            if(e.At.Text==".push")
            {
                if(e.Arguments is not {Length:1})throw Error(e.At,"push expects one element or matching array.");
                var argument=e.Arguments[0];var type=Natural(argument,env,nesting);
                bool array=type?.Kind=="buf" || (type is null && HasArrayLiteralReceiver(argument));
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
        /// <summary>
        /// Select an explicit value-copy operation according to source type and requested copy
        /// depth.
        /// </summary>
        /// <param name="value">Bound value to copy.</param>
        /// <param name="at">Source token for diagnostics.</param>
        /// <param name="deep">Whether to request a deep copy, which distinguishes string arrays.</param>
        /// <returns>Bound copy expression, or the original scalar expression where copying is already by value.</returns>
        private Bound ExplicitCopy(Bound value,Token at,bool deep)
        {
            if(value.Type==TirType.String)return new(at,TirType.String,"text-copy",Left:value);
            if(deep && value.Type==TirType.Buffer(TirType.String))
                return new(at,value.Type,"array-deep-copy",Left:value);
            if(value.Type.Kind=="buf")
                return new(at,value.Type,"array-copy",Left:value);
            if(value.Type.IsScalar||value.Type.IsComplex||value.Type.IsFloat||value.Type==TirType.Char)return value;
            throw Error(at,"Explicit copy currently supports scalar values, strings and arrays. Aggregate copies are deferred.");
        }
        /// <summary>
        /// Append a destinationless TIR effect to the current block, charging compiler
        /// expansion work.
        /// </summary>
        /// <param name="b">Block receiving the side-effecting instruction.</param>
        /// <param name="op">Operation text with its operands and no SSA destination.</param>
        private void Effect(Block b,string op){Work();b.Instructions.Add(op);}
        /// <summary>
        /// Copy arrays at a value boundary unless the bound operation already creates an
        /// independent allocation; preserve non-array values.
        /// </summary>
        /// <param name="expression">Bound expression whose operation may already allocate independent storage.</param>
        /// <param name="value">Evaluated SSA or aggregate identifier.</param>
        /// <param name="current">Block receiving any required buffer copy.</param>
        /// <returns>Value identifier after applying the copy-at-boundary rule.</returns>
        private string CopyAtBoundary(Bound expression,string value,Block current)=>
            expression.Operation is "array-copy" or "array-deep-copy" or "array-range" or "array-slice" or "array-concat"?value:CopyIfArray(expression.Type,value,current);
        // Same-SSA mutable aliases need no additional VM home. If control flow
        // forwards an alias into a distinct home, normal HREF ownership handles it.
        // Do not treat temporary expression results or interprocedural boundaries
        // as named source bindings.
        /// <summary>
        /// Choose the local binding's identity, snapshot or copy lowering without conflating
        /// named aliasing and temporary value boundaries.
        /// </summary>
        /// <param name="expression">Typed initializer/replacement expression.</param>
        /// <param name="value">Already evaluated value identifier.</param>
        /// <param name="current">Block receiving a snapshot or copy if needed.</param>
        /// <param name="env">Current visible bindings including the named source's mutability.</param>
        /// <param name="mutable">Whether the destination binding is mutable.</param>
        /// <param name="update">Assignment spelling when present, including explicit snapshot assignment.</param>
        /// <returns>Value identifier to install in the destination binding.</returns>
        private string BindArrayLocal(Bound expression,string value,Block current,
            Dictionary<string,Binding> env,bool mutable,string? update)
        {
            bool identity=ArrayIdentities && expression.Type.Kind=="buf";
            if(update=="~=")
            {
                if(!identity)throw Error(expression.At,"Snapshot assignment requires the experimental array identity source profile.");
                return Emit(current,expression.Type,$"mem.snapshot {value}");
            }
            if(identity && (update is null or "=") && expression.Operation=="name")
            {
                if(mutable && env[expression.Name!].Mutable)return value;
                return Emit(current,expression.Type,$"mem.snapshot {value}");
            }
            return CopyAtBoundary(expression,value,current);
        }
        /// <summary>
        /// Recursively copy buffer fields of value structs or copy a buffer directly; scalar
        /// leaves already have value semantics.
        /// </summary>
        /// <param name="type">Static type of the value.</param>
        /// <param name="value">SSA or aggregate identifier.</param>
        /// <param name="current">Block receiving copies of buffer leaves.</param>
        /// <returns>Original scalar, copied buffer or reconstructed aggregate identifier.</returns>
        private string CopyIfArray(TirType type,string value,Block current)=>IsStruct(type)
            ?Pack(structTypes[type].Fields.Select((f,i)=>CopyIfArray(f.Type,aggregates[value][i],current)).ToArray())
            :type.Kind=="buf"?Emit(current,type,$"mem.copy {value}"):value;
        // Legacy growth profiles preserve the old parent across evaluation
        // of the index and RHS. Track lexical scope across SSA merges.
        // The identity profile already captures the receiver SSA value before
        // those operands. Nested mutations must follow that same identity,
        // including when the heap replaces its backing during a detach.
        private int capturedStringArrayDepth;
        /// <summary>
        /// Evaluate an operand while tracking an earlier captured string-array receiver for
        /// legacy mutation profiles; restore the depth even if lowering fails.
        /// </summary>
        /// <param name="e">Bound operand to evaluate.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="current">Current block, updated by expression lowering.</param>
        /// <param name="captured">Whether a legacy string-array receiver has already been captured.</param>
        /// <returns>Operand result identifier with capture depth restored on exit.</returns>
        private string ValueWithCapturedStringArray(Bound e,Dictionary<string,Binding> env,
            ref Block current,bool captured)
        {
            if(ArrayIdentities || !captured)return Value(e,env,ref current);
            capturedStringArrayDepth++;
            try{return Value(e,env,ref current);}
            finally{capturedStringArrayDepth--;}
        }
        /// <summary>
        /// Detach a nested string-array mutation from an already captured legacy receiver,
        /// updating the binding to an independent allocation while preserving capacity and
        /// policy.
        /// </summary>
        /// <param name="name">Name of the array binding being mutated.</param>
        /// <param name="binding">Current binding snapshot.</param>
        /// <param name="env">Lexical environment updated after detachment.</param>
        /// <param name="current">Block receiving any copy.</param>
        /// <returns>Original receiver if no detachment is needed, otherwise the independent copied buffer.</returns>
        private string DetachCapturedStringReceiver(string name,Binding binding,
            Dictionary<string,Binding> env,Block current)
        {
            if(capturedStringArrayDepth==0||binding.Type.ElementType!=TirType.String)return binding.Value;
            // Preserve capacity/fixed policy as well as live contents; the
            // protected shallow copy retains each child edge independently.
            string copy=Emit(current,binding.Type,$"mem.copy {binding.Value}");
            env[name]=binding with {Value=copy};
            return copy;
        }
        /// <summary>
        /// Emit the fixed-factor append CFG: test spare capacity, calculate and clamp the
        /// requested growth, reserve if needed, then append in place.
        /// </summary>
        /// <param name="source">SSA identifier of the source array.</param>
        /// <param name="argument">Evaluated element identifier to append.</param>
        /// <param name="elementType">Array element type, which determines the supported capacity ceiling.</param>
        /// <param name="policy">Fixed-factor growth policy.</param>
        /// <param name="current">Current block, advanced to the append continuation.</param>
        /// <exception cref="ArgumentOutOfRangeException">The growth policy is not recognized.</exception>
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
            int maximum=elementType.IsComplex?(ExpandedMemoryGeometry.LogicalWords-6)/2:
                ExpandedMemoryGeometry.MaximumSingleWordArrayCapacity-(elementType==TirType.String?1:0);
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
        /// <summary>
        /// Lower concatenation or slicing after evaluating the receiver and endpoints in
        /// source order. Convert range endpoints to checked word widths and keep reversed
        /// closed ranges invalid.
        /// </summary>
        /// <param name="e">Bound concat, slice or range expression.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="current">Current block, updated by operand evaluation.</param>
        /// <returns>SSA identifier of the new buffer or text slice.</returns>
        private string SliceOrConcat(Bound e,Dictionary<string,Binding> env,ref Block current)
        {
            string source=Value(e.Left!,env,ref current);
            bool captured=e.Type==TirType.Buffer(TirType.String);
            if(e.Operation=="array-concat")
            {
                string other=ValueWithCapturedStringArray(e.Right!,env,ref current,captured);
                return Emit(current,e.Type,$"mem.concat {source}, {other}");
            }
            if(e.Operation=="array-slice")
            {
                string first=ValueWithCapturedStringArray(e.Choices![0],env,ref current,captured);
                string size=ValueWithCapturedStringArray(e.Choices![1],env,ref current,captured);
                return Emit(current,e.Type,$"mem.slice {source}, {first}, {size}");
            }

            // Endpoints execute once in source order. Use checked word arithmetic
            // so the expanded target needs no general ti<40> arithmetic.
            var word=TirType.Ti(ExpandedMemoryGeometry.WordTrits);
            // Evaluate a captured range endpoint once and emit a checked conversion to the
            // expanded VM word-width index type if necessary.
            string Endpoint(Bound bound,ref Block block)
            {
                string value=ValueWithCapturedStringArray(bound,env,ref block,captured);
                return bound.Type==word?value:Emit(block,word,$"tconvert.checked {value}");
            }
            bool text=e.Type==TirType.String;
            string start=e.Right is null?Const(current,word,0):Endpoint(e.Right,ref current);
            bool suffix=e.Choices!.Length==0;
            string end=suffix?Emit(current,word,$"{(text?"text.count":"mem.len")} {source}")
                :Endpoint(e.Choices![0],ref current);
            string count=Emit(current,word,$"tsub.checked {end}, {start}");
            if(!suffix && e.Text=="...")
            {
                // A reversed closed range (even 2...1) must trap, never become empty.
                string zero=Const(current,word,0),one=Const(current,word,1);
                string sign=Emit(current,TirType.Trit,$"tcmp3 {count}, {zero}");
                string inclusive=Emit(current,word,$"tadd.checked {count}, {one}");
                count=Emit(current,word,$"tselect3 {sign}, {count}, {inclusive}, {inclusive}");
            }
            return Emit(current,e.Type,$"{(text?"text.slice":"mem.slice")} {source}, {start}, {count}");
        }
        /// <summary>
        /// Allocate a homogeneous buffer with the initializer length and optional capacity
        /// policy, then evaluate and store each initializer in order; the runtime fills any
        /// remaining fixed-length slots.
        /// </summary>
        /// <param name="e">Bound literal with ordered initializer elements.</param>
        /// <param name="env">Current lexical bindings.</param>
        /// <param name="current">Current block, advanced as initializers are evaluated.</param>
        /// <param name="capacity">Optional evaluated capacity or fixed-length SSA identifier.</param>
        /// <param name="policy">Allocation policy suffix when explicit capacity is supplied.</param>
        /// <returns>SSA identifier of the allocated and initialized buffer.</returns>
        private string ArrayLiteral(Bound e,Dictionary<string,Binding> env,ref Block current,
            string? capacity=null,string? policy=null)
        {
            string length=Const(current,CountType,e.Choices!.Length);
            string buffer=Emit(current,e.Type,capacity is null ? $"mem.alloc {length}"
                : $"mem.alloc.{policy} {length}, {capacity}");
            for(int i=0;i<e.Choices.Length;i++)
            {
                string value=Value(e.Choices[i],env,ref current),index=Const(current,CountType,i);
                Effect(current,$"mem.store {buffer}, {index}, {value}");
            }
            return buffer;
        }
        /// <summary>
        /// Lower bound array operations to TIR memory instructions. Evaluate mutation
        /// arguments before reading the latest named binding; select adaptive, fixed-factor
        /// or copy-based behavior by profile.
        /// </summary>
        /// <param name="e">Typed array operation with receiver, arguments and optional named mutation target.</param>
        /// <param name="env">Lexical bindings, updated for mutations that replace a receiver.</param>
        /// <param name="current">Current block, updated by evaluation or growth branches.</param>
        /// <returns>Result identifier appropriate to the operation.</returns>
        private string ArrayValue(Bound e,Dictionary<string,Binding> env,ref Block current)
        {
            if(e.Operation is "array-concat" or "array-slice" or "array-range")
                return SliceOrConcat(e,env,ref current);
            if(e.Operation=="array-copy")
            {
                string copySource=Value(e.Left!,env,ref current);
                return Emit(current,e.Type,$"mem.copy {copySource}");
            }
            if(e.Operation=="array-literal")return ArrayLiteral(e,env,ref current);
            if(e.Operation=="array-capacity")
            {
                string receiver=Value(e.Left!,env,ref current);
                return Emit(current,CountType,$"mem.capacity {receiver}");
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
            bool identity=ArrayIdentities && binding.Type.Kind=="buf";
            bool sized=capacitySyntax && IdentityArrayElement(binding.Type.ElementType!);
            if(e.Operation=="array-push")
            {
                var argumentType=e.Right!.Type;
                if(((StringArrayBulkMutation && binding.Type.ElementType==TirType.String) || identity || sized) &&
                    argumentType==binding.Type)
                {
                    int bulkPolicy=AdaptivePush || identity || sized?-1:GrowthPolicy switch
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
                if((sized && argumentType.Kind!="buf") || ((AdaptivePush && LegacyAdaptiveArrayElement(argumentType)) ||
                    (identity && IdentityArrayElement(argumentType))))
                {
                    source=DetachCapturedStringReceiver(e.Name!,binding,env,current);
                    Effect(current,$"mem.push.adaptive {source}, {argument}");
                    return source;
                }
                if(GrowthPolicy is { } policy && (argumentType.Kind=="ti" || ProtectedFloatOrChar(argumentType) || argumentType==TirType.String || argumentType.IsComplex))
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
            if(e.Operation=="array-pop" && (sized || (GrowthPolicy is not null && LegacyAdaptiveArrayElement(e.Type)) ||
                ((AdaptivePush && LegacyAdaptiveArrayElement(e.Type)) || (identity && IdentityArrayElement(e.Type)))))
            {
                source=DetachCapturedStringReceiver(e.Name!,binding,env,current);
                return Emit(current,e.Type,$"mem.pop {source}");
            }
            if(((StringArrayBulkMutation && binding.Type.ElementType==TirType.String) || identity || sized) &&
                e.Operation=="array-pop-many")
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
        /// <summary>
        /// Lower for-in over arrays or strings using a captured collection value, hidden
        /// index and explicit loop; delegate integer ranges to their dedicated lowering path.
        /// </summary>
        /// <param name="statement">Parsed for-in statement with loop variable, iterable and body.</param>
        /// <param name="env">Outer bindings to be updated on loop exit.</param>
        /// <param name="current">Live predecessor block.</param>
        /// <returns>Live loop exit block, or null if no path falls through.</returns>
        private Block? LowerFor(Statement statement,Dictionary<string,Binding> env,Block current)
        {
            if(env.ContainsKey(statement.Name!))throw Error(statement.At,"Loop variable cannot shadow an existing name.");
            if(statement.Value!.At.Text is "..." or "..<")return LowerRangeFor(statement,env,current);
            var iterable=Bind(statement.Value!,env);
            if(iterable.Type.Kind!="buf"&&iterable.Type!=TirType.String)throw Error(statement.At,"for-in requires an array or string.");
            string value=Value(iterable,env,ref current),snapshot=CopyAtBoundary(iterable,value,current);
            string id=Fresh(),arrayName="#array"+id,indexName="#index"+id;
            // A complex-array snapshot has a fixed logical length during
            // iteration. Every admitted host/guest buffer length fits ti<27>,
            // including one-past-end, so the hidden index needs no wide SSA
            // block parameters. The public .count expression stays ti<40>.
            bool complexArray=iterable.Type.ElementType?.IsComplex==true;
            TirType indexType=complexArray?TirType.Ti(27):CountType;
            var scoped=new Dictionary<string,Binding>(env){[arrayName]=new(iterable.Type,false,snapshot),[indexName]=new(indexType,true,Const(current,indexType,0))};
            // Create a synthetic token anchored to the enclosing for statement for
            // diagnostics.
            Token At(string s)=>statement.At with {Text=s};
            // Construct a name expression for the compiler-generated loop binding.
            Expr NameExpr(string s)=>new(At(s));
            var array=NameExpr(arrayName);var index=NameExpr(indexName);
            Expr length=new(At(".count"),Left:array);
            if(iterable.Type==TirType.String||complexArray)
            {
                string countName="#count"+id;
                string op=complexArray?"mem.len":"text.count";
                scoped[countName]=new(indexType,false,Emit(current,indexType,$"{op} {snapshot}"));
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
