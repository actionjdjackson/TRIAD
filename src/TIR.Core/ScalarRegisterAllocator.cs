namespace Triad.Tir;

/// <summary>CFG liveness and deterministic interference coloring with optional spill locations.</summary>
internal static class ScalarRegisterAllocator
{
        /// <summary>
        /// Enumerate the SSA operands read by a supported instruction for liveness and reload
        /// planning.
        /// </summary>
        /// <param name="instruction">Instruction to inspect for its operand names.</param>
        /// <returns>SSA names of all operand reads, including effect-only operations; unsupported instructions throw.</returns>
        /// <exception cref="NotSupportedException">Instruction has no supported operand-list rule.</exception>
        internal static IEnumerable<string> Uses(TirInstruction instruction)=>instruction switch
        {
            FloatConstOp or FloatSpecialOp=>[], FloatBinaryOp a=>[a.Left,a.Right],
            FloatCompareOp a=>[a.Left,a.Right], FloatClassOp a=>[a.Operand], FloatConvertOp a=>[a.Operand],
            ComplexOp a=>a.Right is string b?[a.Left,b]:[a.Left],
            CapacityAllocOp a => [a.Length, a.Capacity], CapacityOp a => [a.Buffer],
            ConstOp=>[], AllocOp a=>[a.Count], LengthOp a=>[a.Buffer], LoadOp a=>[a.Buffer,a.Index],
            ReserveOp a => [a.Buffer, a.Minimum], PushAdaptiveOp a => [a.Buffer, a.Value], PushInPlaceOp a => [a.Buffer, a.Value], PopOp a => [a.Buffer],
            PushManyOp a => [a.Buffer, a.Source], PopManyOp a => [a.Buffer, a.Count],
            StoreOp a=>[a.Buffer,a.Index,a.Value], AddOp a=>[a.Left,a.Right], SubOp a=>[a.Left,a.Right],
            BufferCopyOp a=>[a.Buffer],BufferSnapshotOp a=>[a.Buffer],BufferDeepCopyOp a=>[a.Buffer],BufferConcatOp a=>[a.Left,a.Right],
            BufferSliceOp a=>[a.Buffer,a.Start,a.Count],
            MulOp a=>[a.Left,a.Right], DivOp a=>[a.Left,a.Right], RemOp a=>[a.Left,a.Right],
            EnumCheckOp a=>[a.Operand], CmpBandOp a=>[a.Left,a.Right,a.Tolerance],
            RangeOp a=>[a.Value,a.Minimum,a.Maximum], AbsOp a=>[a.Operand],
            MinOp a=>[a.Left,a.Right], MaxOp a=>[a.Left,a.Right],
            TritwiseOp a=>[a.Left,a.Right], TritwiseNegOp a=>[a.Operand],
            TritShiftOp a=>[a.Value,a.Count], TritExtractOp a=>[a.Value,a.Index],
            TritInsertOp a=>[a.Value,a.Index,a.Digit],
            NegOp a=>[a.Operand], ConvertOp a=>[a.Operand], Cmp3Op a=>[a.Left,a.Right],
            Select3Op a=>[a.Condition,a.Negative,a.Zero,a.Positive],
            _=>throw new NotSupportedException(instruction.GetType().Name)
        };
    /// <summary>
    /// Compute CFG liveness and interference, color register homes and optionally assign
    /// spills, reporting live sets at instructions for runtime root planning.
    /// </summary>
    /// <param name="program">Validated program body with its control-flow graph.</param>
    /// <param name="definitions">SSA names in stable definition order.</param>
    /// <param name="available">Available physical register numbers in allocation order.</param>
    /// <param name="spill">Permit spill homes when all physical colors interfere.</param>
    /// <param name="stackOnly">Optional subset requiring stack-only wide homes.</param>
    /// <param name="before">Optional callback receiving each instruction and its live-before set during interference construction.</param>
    /// <returns>Mapping to register names xN, spill identities spillN or stack-only identities wideN.</returns>
    /// <exception cref="NotSupportedException">Interfering values exceed available registers when spills are disabled, or an operand enumeration is unsupported.</exception>
    internal static Dictionary<string,string> Allocate(TirProgram program,List<string> definitions,int[] available,
        bool spill=false,IReadOnlySet<string>? stackOnly=null, Action<TirInstruction,IEnumerable<string>>? before=null)
    {
        stackOnly??=new HashSet<string>(StringComparer.Ordinal);
        // Enumerate successor edges from a branch or three-way terminator.
        static IEnumerable<BranchTarget> Edges(TirTerminator terminator)=>terminator switch
        {
            Branch b=>[b.Target], Switch3 s=>[s.Less,s.Equal,s.Greater], _=>[]
        };
        var entry=program.Blocks.Keys.ToDictionary(n=>n,_=>new HashSet<string>(StringComparer.Ordinal));
        // Compute block-exit liveness from successor live-through values, every edge argument
        // and terminator operands; even unused parameters are assigned.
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
                {
                    if(instruction.Dest is { } destination)live.Remove(destination);
                    live.UnionWith(Uses(instruction));
                }
                if(!entry[name].SetEquals(live)){entry[name]=live;changed=true;}
            }
        }while(changed);

        var graph=definitions.ToDictionary(n=>n,_=>new HashSet<string>(StringComparer.Ordinal));
        // Add undirected interference between a definition and each distinct simultaneously
        // live value.
        void Interfere(string name,IEnumerable<string> live)
        {
            foreach(string other in live)
                if(name!=other){graph[name].Add(other);graph[other].Add(name);}
        }
        // Mark a set of simultaneously live definitions as mutually interfering.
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
                if(instruction.Dest is { } destination)
                {
                    Interfere(destination,live);
                    // Software sequences may overwrite their result before the final operand read.
                    if(TernaryScalarLowering.ResultType(instruction) is not null)Interfere(destination,Uses(instruction));
                    live.Remove(destination);
                }
                live.UnionWith(Uses(instruction));Clique(live);
                before?.Invoke(instruction, live);
            }
            // All edge destinations need distinct registers, including unused parameters.
            Clique(live.Concat(block.Parameters.Select(p=>p.Name)));
        }
        var colors=new Dictionary<string,int>(StringComparer.Ordinal);
        int registerDefinitionCount=definitions.Count(name=>!stackOnly.Contains(name));
        while(colors.Count<registerDefinitionCount)
        {
            // Stable definition order breaks ties, keeping output reproducible.
            string name=definitions.Where(n=>!stackOnly.Contains(n)&&!colors.ContainsKey(n))
                .OrderByDescending(n=>graph[n].Where(colors.ContainsKey).Select(v=>colors[v]).Distinct().Count())
                .ThenByDescending(n=>graph[n].Count).First();
            var used=graph[name].Where(colors.ContainsKey).Select(n=>colors[n]).ToHashSet();
            int color=Enumerable.Range(0,available.Length).FirstOrDefault(c=>!used.Contains(c),-1);
            if(color<0 && !spill)throw new NotSupportedException($"Scalar register allocation exceeded {available.Length} registers for interfering values (no spilling).");
            colors.Add(name,color<0 ? available.Length+colors.Count : color);
        }
        var stackColors=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(string name in definitions.Where(stackOnly.Contains)
            .OrderByDescending(n=>graph[n].Count(other=>stackOnly.Contains(other))))
        {
            var used=graph[name].Where(stackColors.ContainsKey).Select(other=>stackColors[other]).ToHashSet();
            int color=Enumerable.Range(0,stackOnly.Count).First(c=>!used.Contains(c));
            stackColors.Add(name,color);
        }
        return definitions.ToDictionary(name=>name,
            name=>stackOnly.Contains(name)?"wide"+stackColors[name]:
                colors[name]<available.Length?"x"+available[colors[name]]:"spill"+colors[name],
            StringComparer.Ordinal);
    }
}
