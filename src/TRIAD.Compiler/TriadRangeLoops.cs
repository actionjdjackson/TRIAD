using Triad.Tir;

namespace Triad.Language;

/// <summary>
/// Integer range-loop lowering, separate from iteration over arrays and strings.
/// </summary>
public static partial class TriadCompiler
{
    /// <summary>
    /// Compiler-session helpers for inclusive/exclusive integer range control flow.
    /// </summary>
    private sealed partial class Compiler
    {
        // The bounds are ordinary integer expressions. The iteration itself uses
        // the standard numeric order and checked unit increment, regardless of
        // user-defined operators in the surrounding algebra.
        /// <summary>
        /// Lower ascending integer range iteration with once-evaluated bounds, an immutable
        /// visible cursor and a checked update that avoids overflow at the closed endpoint.
        /// </summary>
        /// <param name="statement">Parsed range for-in statement.</param>
        /// <param name="env">Outer bindings whose mutable versions cross the loop and exit.</param>
        /// <param name="current">Live predecessor block evaluating the range bounds.</param>
        /// <returns>Joined exit block with updated outer bindings, or null if no live exit exists.</returns>
        private Block? LowerRangeFor(Statement statement,Dictionary<string,Binding> env,Block current)
        {
            var range=statement.Value!;
            var lower=range.Left!;
            var upper=range.Right!;
            bool closed=range.At.Text=="...";
            var type=Natural(lower,env)??Natural(upper,env)??TirType.Ti(12);
            if(type.Kind!="ti")
                throw Error(range.At,"Range bounds require matching ti<N> integers.");
            var start=Bind(lower,env,type);
            var end=Bind(upper,env,type);
            string first=Value(start,env,ref current);
            string last=Value(end,env,ref current);

            // The cursor is a separate SSA parameter, so the visible iteration
            // variable can remain immutable and is absent from the outer scope.
            var header=NewBlock();
            var body=NewBlock();
            var emptyOrDone=NewBlock();
            var mutable=env.Where(kv=>kv.Value.Mutable).Select(kv=>kv.Key).ToArray();
            current.Terminator="br "+Target(header,new[]{first}.Concat(mutable.Select(k=>env[k].Value)));
            string cursor=AddValueParameters(header,type);
            foreach(var key in mutable)env[key]=env[key] with {Value=AddValueParameters(header,env[key].Type)};
            string sign=Emit(header,TirType.Trit,$"tcmp3 {cursor}, {last}");
            header.Terminator=$"switch3 {sign}, {body.Name}, {(closed?body.Name:emptyOrDone.Name)}, {emptyOrDone.Name}";

            var scoped=new Dictionary<string,Binding>(env){[statement.Name!]=new(type,false,cursor)};
            var context=new LoopContext();
            var previous=loopContext;
            (Block? End,Dictionary<string,Binding> Env) tail;
            try
            {
                loopContext=context;
                tail=Lower(statement.Body!,scoped,body);
            }
            finally {loopContext=previous;}

            // Normal completion and continue both reach the same checked update,
            // while break and return bypass it.
            context.Continues.Add(tail);
            var updateEnv=new Dictionary<string,Binding>(env);
            var update=Join(updateEnv,context.Continues);
            if(update is not null)
            {
                if(closed)
                {
                    // Reuse the header comparison. At the inclusive upper
                    // bound, go straight to the exit instead of computing end+1.
                    var increment=NewBlock();
                    var finished=NewBlock();
                    update.Terminator=$"switch3 {sign}, {increment.Name}, {finished.Name}, {finished.Name}";
                    context.Breaks.Add((finished,new(updateEnv)));
                    update=increment;
                }
                string one=Const(update,type,1);
                string next=Emit(update,type,$"tadd.checked {cursor}, {one}");
                update.Terminator="br "+Target(header,new[]{next}.Concat(mutable.Select(k=>updateEnv[k].Value)));
            }
            context.Breaks.Add((emptyOrDone,new(env)));
            return Join(env,context.Breaks);
        }
    }
}
