using Triad.Tir;

namespace Triad.Language;

public static partial class TriadCompiler
{
    private sealed partial class Compiler
    {
        private bool mutatingReceiver;
        private IEnumerable<string> ReturnValues(string? result,Dictionary<string,Binding> env)
        {
            if(result is not null)yield return result;
            if(mutatingReceiver)yield return env["self"].Value;
        }
        private bool TryStructMethod(Expr e,Dictionary<string,Binding> env,out Function method,int nesting=0)
        {
            method=null!;
            if(e.Left is null||e.Arguments is null||!e.At.Text.StartsWith(".",StringComparison.Ordinal))return false;
            var type=Natural(e.Left,env,nesting+1);
            if(!IsStruct(type))return false;
            var structure=structTypes[type!];
            if(!structure.Methods.TryGetValue(e.At.Text[1..],out var found))throw Error(e.At,"Unknown struct method.");
            if(structure.Owner!=Context&&!found.Public)throw Error(e.At,$"Method '{found.Name}' is private.");
            method=found;return true;
        }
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
                if(!field.Mutable)throw Error(at,$"Receiver field '{name}' is immutable.");
                if(structure.Owner!=Context&&!field.Public)throw Error(at,$"Receiver field '{name}' is private.");
                type=field.Type;
            }
            return string.Join('.',new[]{expression.At.Text}.Concat(fields));
        }
        private Bound BindMethod(Expr e,Function method,Dictionary<string,Binding> env,int nesting)
        {
            if(e.ArgumentNames is not null||e.Arguments!.Length!=method.Parameters.Length-1)
                throw Error(e.At,$"Method '{method.Name}' expects {method.Parameters.Length-1} positional arguments.");
            var receiver=Bind(e.Left!,env,method.Parameters[0].Type,nesting+1);
            string? path=method.Mutating?ReceiverPath(e.Left!,env,e.At):null;
            var args=e.Arguments.Select((a,i)=>Bind(a,env,method.Parameters[i+1].Type,nesting+1,expectedNominal:method.Parameters[i+1].Nominal)).ToArray();
            return new(e.At,method.ReturnType,"method",Name:path,Left:receiver,Choices:args,Function:method,Nominal:method.ReturnNominal);
        }
        private void WriteReceiver(string path,string updated,Dictionary<string,Binding> env)
        {
            var parts=path.Split('.');var root=env[parts[0]];
            string Replace(string value,TirType type,int depth)
            {
                if(depth==parts.Length)return updated;
                var fields=structTypes[type].Fields;int index=fields.FindIndex(f=>f.Name==parts[depth]);
                var values=(string[])aggregates[value].Clone();values[index]=Replace(values[index],fields[index].Type,depth+1);
                return Pack(values);
            }
            env[parts[0]]=root with {Value=Replace(root.Value,root.Type,1)};
        }
        private string MethodValue(Bound e,Dictionary<string,Binding> env,ref Block current)
        {
            var method=e.Function!;
            // Nonmutating receivers are snapshots. Mutating receivers are pure
            // lvalue paths: evaluate arguments first, then read the current value,
            // so a nested mutation in an argument is not overwritten by stale self.
            string? receiver=method.Mutating?null:CopyIfArray(e.Left!.Type,Value(e.Left,env,ref current),current);
            var args=new List<string>();
            foreach(var arg in e.Choices!)args.Add(CopyIfArray(arg.Type,Value(arg,env,ref current),current));
            receiver??=CopyIfArray(e.Left!.Type,Value(e.Left,env,ref current),current);
            return Inline(method,[receiver,..args],ref current,
                method.Mutating?value=>WriteReceiver(e.Name!,value,env):null);
        }
    }
}
