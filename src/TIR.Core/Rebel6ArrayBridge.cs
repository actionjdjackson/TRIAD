namespace Triad.Tir;

/// <summary>
/// Connects native float and complex stack-home emission to the existing direct REBEL-6
/// dynamic-array runtime.
/// </summary>
public static partial class NativeRebel6Backend
{
    // Reuse the R6C3 collector and mutators with R6D stack homes. Each
    // input gets four scratch registers, disjoint from both runtimes.
    /// <summary>
    /// Construct a native heap-instruction emission adapter for the multiword stack-home
    /// runtime.
    /// </summary>
    /// <param name="program">Validated program body whose liveness and buffer operations will be analyzed.</param>
    /// <param name="types">Mapping of SSA definitions to exact TIR types.</param>
    /// <param name="homes">Mapping of SSA definitions to stack address offsets in four-tryte word increments.</param>
    /// <returns>Delegate emitting one array instruction with the multiword scratch/result convention.</returns>
    internal static Func<TirInstruction,string> ArrayEmitter(TirProgram program,
        Dictionary<string,TirType> types,Dictionary<string,int> homes)
        =>new Emitter(program,1,false,true).BindArrays(types,homes);

    /// <summary>
    /// Adapts heap emission to variable-width payloads and the multiword emitter's scratch
    /// and stack-home convention.
    /// </summary>
    private sealed partial class Emitter
    {
        private bool multiword;
        private int width=1;
        /// <summary>
        /// Compute the number of target words stored per scalar, Float27 or complex element.
        /// </summary>
        /// <param name="t">Element type; native scalar cells occupy one word, float pairs two and complex pairs four.</param>
        /// <returns>Number of target words occupied by one element.</returns>
        private static int Words(TirType t)=>t.IsComplex?4:t.IsFloat?2:1;
        /// <summary>
        /// Bind typed SSA values and stack homes to the dynamic array emitter and return its
        /// instruction-emission adapter.
        /// </summary>
        /// <param name="values">All SSA types; integer index values use the existing bounded index analysis.</param>
        /// <param name="homes">Assigned stack-home offsets of the values.</param>
        /// <returns>Delegate that reloads operands and emits an array instruction into a fresh text fragment.</returns>
        /// <exception cref="NotSupportedException">No arrays are present or a requested instruction is not supported by the heap runtime.</exception>
        internal Func<TirInstruction,string> BindArrays(Dictionary<string,TirType> values,Dictionary<string,int> homes)
        {
            multiword=true;
            if(!values.Values.Any(t=>t.Kind=="buf"))
                throw new NotSupportedException("Use --float27 alone for programs without arrays.");
            foreach(var (name,t) in values)
            {
                // Both index forms obey the R6C2C unit-step bound.
                types.Add(name,t==TirType.Ti(27)?IndexType:t);
                registers.Add(name,name);
                slots.Add(name,homes[name]);
            }
            ValidateIndices(true);
            ScalarRegisterAllocator.Allocate(program,values.Keys.ToList(),Registers,spill:true,before:RecordRoots);
            return op=>
            {
                text.Clear();
                inputs.Clear();
                var uses=ScalarRegisterAllocator.Uses(op).ToArray();
                var element=op.Dest is string dest && types[dest].Kind=="buf"
                    ? types[dest].ElementType : types[uses[0]].ElementType;
                width=Words(element ?? throw new NotSupportedException(op.GetType().Name));
                for(int i=0;i<uses.Length;i++)
                {
                    string name=uses[i];
                    int first=140+4*i;
                    inputs[name]=$"x{first}";
                    for(int j=0;j<Words(types[name]);j++)
                        Line($"lw.t x{first+j}, sp, {homes[name]+4*j}");
                }
                if(op is LengthOp a)
                {
                    Line($"lw.t x36, {R(a.Buffer)}, 0");
                    Check("x36",types[a.Dest!]);
                }
                else if(!HeapInstruction(op)) throw new NotSupportedException(op.GetType().Name);
                return text.ToString();
            };
        }

        /// <summary>
        /// Emit repeated doubling to scale an element offset by the current power-of-two word
        /// stride.
        /// </summary>
        /// <param name="r">Register name containing an element count or offset, changed in place to a word count.</param>
        private void Scale(string r)
        {
            for(int k=1;k<width;k*=2) Line($"add.t {r}, {r}, {r}");
        }
        /// <summary>
        /// Scale a live payload's size during collection using the descriptor's recorded
        /// element-width mark.
        /// </summary>
        private void ScaleLive()
        {
            // Collection marks encode each live descriptor's element width.
            if(!multiword) return;
            string done=Fresh();
            Li("x75",2); Line($"blt.t x74, x75, {done}");
            Line("add.t x72, x72, x72"); Line($"beq.t x74, x75, {done}");
            Line("add.t x72, x72, x72"); Line(done+":");
        }
        /// <summary>
        /// Emit stores for every consecutive word of the current element representation.
        /// </summary>
        /// <param name="address">Register holding the target address in native trytes.</param>
        /// <param name="value">Register name for the first component of the element; following registers hold remaining words.</param>
        private void StoreElement(string address,string value)
        {
            if(width==1) Line($"sw.t {address}, {value}, 0");
            else for(int i=0;i<width;i++) Line($"sw.t {address}, x{int.Parse(value.AsSpan(1))+i}, {4*i}");
        }
        /// <summary>
        /// Emit loads for the scalar or multiword element into the destination component
        /// registers.
        /// </summary>
        /// <param name="d">Register name for the first result word; source address is x72 and additional result words use x37 onward.</param>
        private void LoadElement(string d)
        {
            Line($"lw.t {d}, x72, 0");
            for(int i=1;i<width;i++) Line($"lw.t x{36+i}, x72, {4*i}");
        }
    }
}
