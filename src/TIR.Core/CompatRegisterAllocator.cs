namespace Triad.Tir;

/// <summary>CFG liveness and deterministic interference coloring; no spilling.</summary>
internal static class CompatRegisterAllocator
{
    internal static Dictionary<string,string> Allocate(TirProgram program,List<string> definitions,int[] available)
    {
        static IEnumerable<string> Uses(TirInstruction instruction)=>instruction switch
        {
            ConstOp=>[], AddOp a=>[a.Left,a.Right], SubOp a=>[a.Left,a.Right],
            NegOp a=>[a.Operand], ConvertOp a=>[a.Operand], Cmp3Op a=>[a.Left,a.Right],
            Select3Op a=>[a.Condition,a.Negative,a.Zero,a.Positive],
            _=>throw new NotSupportedException(instruction.GetType().Name)
        };
        static IEnumerable<BranchTarget> Edges(TirTerminator terminator)=>terminator switch
        {
            Branch b=>[b.Target], Switch3 s=>[s.Less,s.Equal,s.Greater], _=>[]
        };
        var entry=program.Blocks.Keys.ToDictionary(n=>n,_=>new HashSet<string>(StringComparer.Ordinal));
        HashSet<string> LiveOut(TirBlock block)
        {
            var live=new HashSet<string>(StringComparer.Ordinal);
            foreach(var edge in Edges(block.Terminator))
            {
                var incoming=new HashSet<string>(entry[edge.Block],StringComparer.Ordinal);
                incoming.ExceptWith(program.Blocks[edge.Block].Parameters.Select(p=>p.Name));
                live.UnionWith(incoming);
                // Even unused parameters are assigned by edge emission.
                live.UnionWith(edge.Arguments);
            }
            if(block.Terminator is Return r)live.Add(r.Value);
            if(block.Terminator is Switch3 s)live.Add(s.Condition);
            return live;
        }
        bool changed;
        do
        {
            changed=false;
            foreach(var (name,block) in program.Blocks.Reverse())
            {
                var live=LiveOut(block);
                foreach(var instruction in block.Instructions.Reverse())
                {live.Remove(instruction.Dest!);live.UnionWith(Uses(instruction));}
                if(!entry[name].SetEquals(live)){entry[name]=live;changed=true;}
            }
        }while(changed);

        var graph=definitions.ToDictionary(n=>n,_=>new HashSet<string>(StringComparer.Ordinal));
        void Interfere(string name,IEnumerable<string> live)
        {
            foreach(string other in live)
                if(name!=other){graph[name].Add(other);graph[other].Add(name);}
        }
        void Clique(IEnumerable<string> names)
        {
            var values=names.ToArray();
            foreach(string name in values)Interfere(name,values);
        }
        foreach(var block in program.Blocks.Values)
        {
            var live=LiveOut(block);Clique(live);
            foreach(var instruction in block.Instructions.Reverse())
            {
                // A dead definition still writes a register and must preserve live values.
                Interfere(instruction.Dest!,live);
                live.Remove(instruction.Dest!);live.UnionWith(Uses(instruction));Clique(live);
            }
            // All edge destinations need distinct registers, including unused parameters.
            Clique(live.Concat(block.Parameters.Select(p=>p.Name)));
        }
        var colors=new Dictionary<string,int>(StringComparer.Ordinal);
        while(colors.Count<definitions.Count)
        {
            // Stable definition order breaks ties, keeping output reproducible.
            string name=definitions.Where(n=>!colors.ContainsKey(n))
                .OrderByDescending(n=>graph[n].Where(colors.ContainsKey).Select(v=>colors[v]).Distinct().Count())
                .ThenByDescending(n=>graph[n].Count).First();
            var used=graph[name].Where(colors.ContainsKey).Select(n=>colors[n]).ToHashSet();
            int color=Enumerable.Range(0,available.Length).FirstOrDefault(c=>!used.Contains(c),-1);
            if(color<0)throw new NotSupportedException("Compatibility register allocation exceeded 20 registers for interfering values (no spilling).");
            colors.Add(name,color);
        }
        return colors.ToDictionary(p=>p.Key,p=>"x"+available[p.Value],StringComparer.Ordinal);
    }
}
