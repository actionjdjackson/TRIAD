using Triad.Tir;

namespace Triad.Language;

/// <summary>
/// Stored-field mutation, struct method binding and value receiver writeback for the source
/// frontend.
/// </summary>
public static partial class TriadCompiler
{
    /// <summary>
    /// Compiler-session method resolution and explicit receiver-state tracking during
    /// inlining.
    /// </summary>
    private sealed partial class Compiler
    {
        private bool mutatingReceiver;
        private bool initializingReceiver;
        /// <summary>
        /// Collect return-edge values in ABI-independent SSA order, including the updated
        /// self value for a mutating receiver.
        /// </summary>
        private IEnumerable<string> ReturnValues(string? result,Dictionary<string,Binding> env)
        {
            if(result is not null)yield return result;
            if(mutatingReceiver)yield return env["self"].Value;
        }
        /// <summary>
        /// Resolve a static, instance or computed struct member against receiver type,
        /// protocol constraints and visibility; distinguish ordinary fields from member
        /// calls.
        /// </summary>
        private bool TryStructMethod(Expr e,Dictionary<string,Binding> env,out Function method,int nesting=0)
        {
            method=null!;
            if(e.Left is null||!e.At.Text.StartsWith(".",StringComparison.Ordinal))return false;
            var receiverSyntax=QualifiedMember(e.Left,env);
            StructDefinition? structure=null;bool staticReceiver=false;
            if(receiverSyntax.Left is null&&receiverSyntax.Arguments is null&&!env.ContainsKey(receiverSyntax.At.Text))
            {
                structure=FindStruct(receiverSyntax.At);staticReceiver=structure is not null;
            }
            if(structure is null)
            {
                var type=Natural(e.Left,env,nesting+1);
                if(!IsStruct(type))return false;
                structure=structTypes[type!];
            }
            if(ConstraintOfExpression(e.Left,env) is { } constraint&&!constraint.Members.ContainsKey(e.At.Text[1..]))
                throw Error(e.At,$"Protocol '{constraint.Name}' does not require method '{e.At.Text[1..]}'.");
            if(!structure.Methods.TryGetValue(e.At.Text[1..],out var found))
            {
                if(e.Arguments is null&&!staticReceiver)return false;
                throw Error(e.At,"Unknown struct method.");
            }
            if(found.Static!=staticReceiver)throw Error(e.At,found.Static?"Call static methods through the struct type.":"An instance receiver is required.");
            if(found.Computed ? e.Arguments is not null : e.Arguments is null)
                throw Error(e.At,found.Computed?"Access computed properties without parentheses.":"Call methods with parentheses.");
            if(structure.Owner!=Context&&!found.Public)throw Error(e.At,$"Member '{found.Name}' is private.");
            method=found;return true;
        }
        /// <summary>
        /// Bind a stored-field assignment or update after verifying a mutable receiver path
        /// and field policy; allow initialization of an immutable field only in the
        /// designated initializer case.
        /// </summary>
        private (string Path,Bound Value) BindFieldUpdate(Statement statement,Dictionary<string,Binding> env)
        {
            var destination=statement.Destination!;
            if(!TryStructField(destination,env,out var field))throw Error(statement.At,"Updates require a mutable stored struct field.");
            string path=ReceiverPath(destination,env,statement.At);
            bool initializesImmutable=initializingReceiver&&statement.Update=="="&&destination.Left is {Left:null,Right:null,Arguments:null} root&&root.At.Text=="self";
            if(!field.Mutable&&!initializesImmutable)throw Error(statement.At,$"Field '{field.Name}' is immutable.");
            if(statement.Update is "++" or "--" && (field.Type.Kind!="ti"||field.Nominal is not null))
                throw Error(statement.At,"Field increment/decrement requires ti<N>.");
            return (path,Bind(statement.Value!,env,field.Type,expectedNominal:field.Nominal));
        }
        /// <summary>
        /// Resolve a mutable lvalue path from a root var through stored fields. Reject
        /// temporary receivers, immutable paths and inaccessible members.
        /// </summary>
        private string ReceiverPath(Expr expression,Dictionary<string,Binding> env,Token at)
        {
            var fields=new List<string>();
            while(expression.Left is not null&&expression.Arguments is null&&expression.At.Text.StartsWith(".",StringComparison.Ordinal))
            {fields.Insert(0,expression.At.Text[1..]);expression=expression.Left;}
            if(expression.Left is not null||expression.Right is not null||expression.Arguments is not null||
               !env.TryGetValue(expression.At.Text,out var root)||!root.Mutable)
                throw Error(at,"A mutating method requires a var receiver, not a let binding or temporary.");
            var type=root.Type;
            foreach(string name in fields)
            {
                if(!IsStruct(type))throw Error(at,"Mutating receiver must be a struct field path.");
                var structure=structTypes[type];var field=structure.Fields.FirstOrDefault(f=>f.Name==name)
                    ??throw Error(at,"Unknown receiver field.");
                if(!field.Mutable&&!(initializingReceiver&&fields.Count==1&&expression.At.Text=="self"))
                    throw Error(at,$"Receiver field '{name}' is immutable.");
                if(structure.Owner!=Context&&!field.Public)throw Error(at,$"Receiver field '{name}' is private.");
                type=field.Type;
            }
            return string.Join('.',new[]{expression.At.Text}.Concat(fields));
        }
        /// <summary>
        /// Bind the receiver and positional arguments to the method signature, retaining the
        /// writeback path for a mutating call.
        /// </summary>
        private Bound BindMethod(Expr e,Function method,Dictionary<string,Binding> env,int nesting)
        {
            int offset=method.Static?0:1;var expressions=e.Arguments??[];
            if(e.ArgumentNames is not null||expressions.Length!=method.Parameters.Length-offset)
                throw Error(e.At,$"Method '{method.Name}' expects {method.Parameters.Length-offset} positional arguments.");
            ProtocolDefinition? receiverConstraint=method.Static?null:ConstraintOfExpression(e.Left!,env);
            var receiver=method.Static?null:Bind(e.Left!,env,method.Parameters[0].Type,nesting+1,expectedConstraint:receiverConstraint);
            string? path=method.Mutating?ReceiverPath(e.Left!,env,e.At):null;
            var args=expressions.Select((a,i)=>Bind(a,env,method.Parameters[i+offset].Type,nesting+1,expectedNominal:method.Parameters[i+offset].Nominal)).ToArray();
            return new(e.At,method.ReturnType,method.Static?"call":"method",Name:path,Left:receiver,Choices:args,Function:method,Nominal:method.ReturnNominal);
        }
        /// <summary>
        /// Replace the updated receiver within the root aggregate and store the reconstructed
        /// SSA value in the lexical environment.
        /// </summary>
        private void WriteReceiver(string path,string updated,Dictionary<string,Binding> env)
        {
            var parts=path.Split('.');var root=env[parts[0]];
            // Rebuild only the aggregate path containing the updated field, retaining all
            // sibling SSA values.
            string Replace(string value,TirType type,int depth)
            {
                if(depth==parts.Length)return updated;
                var fields=structTypes[type].Fields;int index=fields.FindIndex(f=>f.Name==parts[depth]);
                var values=(string[])aggregates[value].Clone();values[index]=Replace(values[index],fields[index].Type,depth+1);
                return Pack(values);
            }
            env[parts[0]]=root with {Value=Replace(root.Value,root.Type,1)};
        }
        /// <summary>
        /// Evaluate method arguments in source order and inline the call; for mutating
        /// methods read the receiver after argument effects, then write back the returned
        /// self.
        /// </summary>
        private string MethodValue(Bound e,Dictionary<string,Binding> env,ref Block current)
        {
            var method=e.Function!;
            // Nonmutating receivers are snapshots. Mutating receivers are pure
            // lvalue paths: evaluate arguments first, then read the current value,
            // so a nested mutation in an argument is not overwritten by stale self.
            string? receiver=method.Mutating?null:CopyIfArray(e.Left!.Type,Value(e.Left,env,ref current),current);
            var args=new List<string>();
            foreach(var arg in e.Choices!)args.Add(CopyAtBoundary(arg,Value(arg,env,ref current),current));
            receiver??=CopyIfArray(e.Left!.Type,Value(e.Left,env,ref current),current);
            return Inline(method,[receiver,..args],ref current,
                method.Mutating?value=>WriteReceiver(e.Name!,value,env):null);
        }
    }
}
