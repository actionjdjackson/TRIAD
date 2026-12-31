namespace Triad.Tir;

/// <summary>
/// Connects native float and complex stack-home emission to the existing direct REBEL-6
/// dynamic-array runtime.
/// </summary>
public static partial class NativeRebel6Backend
{
    // Reuse the R6C3 collector and mutators with R6D stack homes. Each
    // input gets four scratch registers, disjoint from both runtimes.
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
        private static int Words(TirType t)=>t.IsComplex?4:t.IsFloat?2:1;
        /// <summary>
        /// Bind typed SSA values and stack homes to the dynamic array emitter and return its
        /// instruction-emission adapter.
        /// </summary>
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
        private void StoreElement(string address,string value)
        {
            if(width==1) Line($"sw.t {address}, {value}, 0");
            else for(int i=0;i<width;i++) Line($"sw.t {address}, x{int.Parse(value.AsSpan(1))+i}, {4*i}");
        }
        /// <summary>
        /// Emit loads for the scalar or multiword element into the destination component
        /// registers.
        /// </summary>
        private void LoadElement(string d)
        {
            Line($"lw.t {d}, x72, 0");
            for(int i=1;i<width;i++) Line($"lw.t x{36+i}, x72, {4*i}");
        }
    }
}
