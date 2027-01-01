using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm guest memory stress behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmGuestMemoryStressTests
{
    private const int Page = 729, Frames = 729, Top = 387420489;
    private const int ImagePages = 7, Operations = 1000, StackCapacity = 4 * Page;
    /// <summary>Verifies routine differential behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RoutineDifferential() => Run(12345, 20);
    /// <summary>Verifies million operation differential behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    [TestCategory("MemoryStress")]
    public void MillionOperationDifferential()
    {
        foreach (int seed in new[] { 17, 729, 2026, 531441 }) Run(seed, 250);
    }
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="seed">The seed the scenario value supplied by this test or contract helper.</param>
    /// <param name="programs">The programs the scenario value supplied by this test or contract helper.</param>
    
    private static void Run(int seed, int programs)
    {
        var random = new Random(seed);
        for (int program = 0; program < programs; program++)
        {
            var trace = new Trace(random);
            trace.Generate(program % 10);
            trace.Replay(seed, program);
        }
    }
    /// <summary>Contains block behavior and validates the documented test or verification contract.</summary>
    /// <param name="Id">The id the scenario value supplied by this test or contract helper.</param>
    /// <param name="Start">The start the scenario value supplied by this test or contract helper.</param>
    /// <param name="Length">The length the scenario value supplied by this test or contract helper.</param>
    /// <param name="Token">The token the scenario value supplied by this test or contract helper.</param>
    
    // The oracle uses allocation-relative dictionaries and a flat stack indexed
    // down from the top. It never calls the VM allocator, page table or handle codec.
    private sealed record Block(int Id, int Start, int Length, long Token)
    {
        /// <summary>Gets or sets the data value used by the surrounding test scenario.</summary>
                public Dictionary<int, long> Data { get; } = new();
        /// <summary>Gets or sets the end value used by the surrounding test scenario.</summary>
                public int End => Start + Length;
    }
    /// <summary>Contains checkpoint behavior and validates the documented test or verification contract.</summary>
    /// <param name="End">The end the scenario value supplied by this test or contract helper.</param>
    /// <param name="Operation">The operation the scenario value supplied by this test or contract helper.</param>
    /// <param name="Registers">The registers the scenario value supplied by this test or contract helper.</param>
    /// <param name="Depth">The depth the scenario value supplied by this test or contract helper.</param>
    /// <param name="StackFrames">The stack frames the scenario value supplied by this test or contract helper.</param>
    /// <param name="HeapPages">The heap pages the scenario value supplied by this test or contract helper.</param>
    /// <param name="HeapFrames">The heap frames the scenario value supplied by this test or contract helper.</param>
    /// <param name="Live">The live the scenario value supplied by this test or contract helper.</param>
    /// <param name="Words">The words the scenario value supplied by this test or contract helper.</param>
    /// <param name="Trap">The trap the scenario value supplied by this test or contract helper.</param>
    
    private sealed record Checkpoint(int End, string Operation, long[] Registers, int Depth,
        int StackFrames, int HeapPages, int HeapFrames, int Live, int Words, TernaryVmTrap? Trap);
    /// <summary>Contains trace behavior and validates the documented test or verification contract.</summary>
    /// <param name="random">The random the scenario value supplied by this test or contract helper.</param>
    
    private sealed class Trace(Random random)
    {
        private readonly List<TritNumber> code = new();
        private readonly List<Checkpoint> checks = new();
        private readonly long[] regs = new long[9];
        private readonly List<Block> live = new();
        private readonly int[] generations = new int[Operations];
        private readonly HashSet<int> mapped = new(), resident = new(), stackFrames = new();
        private readonly long[] stack = new long[StackCapacity];
        private int depth, words;
        /// <summary>Verifies emit behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="opcode">The opcode the scenario value supplied by this test or contract helper.</param>
        /// <param name="register">The register the scenario value supplied by this test or contract helper.</param>
        /// <param name="immediate">The immediate the scenario value supplied by this test or contract helper.</param>
        
        private void Emit(TernaryVmOpcode opcode, int register, long immediate) =>
            code.Add(TernaryVmInstructionCodec.Encode(new(opcode, register, Immediate: immediate)));
        /// <summary>Verifies set behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="register">The register the scenario value supplied by this test or contract helper.</param>
        /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
        
        private void Set(int register, long value)
        {
            if (regs[register] == value) return;
            Emit(TernaryVmOpcode.LoadImmediate, register, value);
            regs[register] = value;
        }
        /// <summary>Verifies record behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
        /// <param name="trap">The trap the scenario value supplied by this test or contract helper.</param>
        
        private void Record(string name, TernaryVmTrap? trap = null) =>
            checks.Add(new(code.Count, name, (long[])regs.Clone(), depth, stackFrames.Count,
                mapped.Count, resident.Count, live.Count, words, trap));
        /// <summary>Verifies call behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
        
        private void Call(int selector)
        {
            Set(5, selector);
            Emit(TernaryVmOpcode.SystemCall, 0, 13);
        }
        /// <summary>Verifies allocate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        
        private Block Allocate(int length)
        {
            Set(0, length);
            Call(3646);
            // Search gaps between sorted live blocks. The lowest unused ID wins.
            int start = 0, index = 0;
            while (index < live.Count && live[index].Start - start < length)
                start = live[index++].End;
            int id = 0;
            while (live.Exists(b => b.Id == id)) id++;
            // All IDs and generations in one trace fit their positive balanced fields.
            long token = ++generations[id] * 531441L + id;
            var block = new Block(id, start, length, token);
            live.Insert(index, block);
            words += length;
            for (int p = start / Page; p <= (block.End - 1) / Page; p++) mapped.Add(p);
            regs[0] = token;
            regs[1] = 0;
            Record("HALLOC");
            return block;
        }
        /// <summary>Verifies release behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
        
        private void Release(Block b)
        {
            Set(0, b.Token);
            Call(3647);
            live.Remove(b);
            words -= b.Length;
            for (int p = b.Start / Page; p <= (b.End - 1) / Page; p++)
            {
                if (live.Exists(other => other.Start < (p + 1) * Page && other.End > p * Page)) continue;
                mapped.Remove(p);
                resident.Remove(p);
            }
            regs[1] = 0;
            Record("HFREE");
        }
        /// <summary>Verifies value behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        
        private long Value() => random.Next(5) == 0 ? 0 : random.NextInt64(-9000000000L, 9000000001L);
        /// <summary>Verifies access behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
        /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
        /// <param name="store">The store the scenario value supplied by this test or contract helper.</param>
        
        private void Access(Block b, int offset, bool store)
        {
            // Use the spare setup slot to probe status clearing on repeated handles.
            // At most four LI instructions plus SYS fit each operation's budget.
            if (regs[0] == b.Token) Set(1, -1);
            else Set(0, b.Token);
            Set(2, offset);
            if (store) Set(3, Value());
            Call(store ? 3649 : 3648);
            TernaryVmTrap? trap = null;
            int page = (b.Start + offset) / Page;
            if (!live.Contains(b)) trap = TernaryVmTrap.MemoryBounds;
            else if (offset < 0 || offset >= b.Length) trap = TernaryVmTrap.IndexOutOfBounds;
            else if (store && !resident.Contains(page) && resident.Count + stackFrames.Count == Frames - ImagePages)
                trap = TernaryVmTrap.MemoryLimitExceeded;
            else
            {
                if (store)
                {
                    resident.Add(page);
                    b.Data[offset] = regs[3];
                }
                else regs[3] = b.Data.GetValueOrDefault(offset);
                regs[1] = 0;
            }
            Record(store ? "HSTORE" : "HLOAD", trap);
        }
        /// <summary>Verifies adjust behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="next">The next the scenario value supplied by this test or contract helper.</param>
        
        private void Adjust(int next)
        {
            Emit(TernaryVmOpcode.AdjustStack, 0, depth - next);
            if (next < 0 || next > StackCapacity)
            {
                Record("ADJSP", TernaryVmTrap.StackBounds);
                return;
            }
            if (next < depth)
            {
                Array.Clear(stack, next, depth - next);
                stackFrames.RemoveWhere(p => p * Page >= next);
            }
            depth = next;
            Record("ADJSP");
        }
        /// <summary>Verifies stack access behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
        /// <param name="store">The store the scenario value supplied by this test or contract helper.</param>
        
        private void StackAccess(int offset, bool store)
        {
            int index = depth - 1 - offset;
            if (store)
            {
                Set(4, Value());
                stack[index] = regs[4];
                stackFrames.Add(index / Page);
            }
            else regs[4] = stack[index];
            Emit(store ? TernaryVmOpcode.StoreStack : TernaryVmOpcode.LoadStack, 4, offset);
            Record(store ? "STSP" : "LDSP");
        }
        /// <summary>Verifies offset behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="length">The length the scenario value supplied by this test or contract helper.</param>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        
        private int Offset(int length) => random.Next(4) switch
        {
            0 => 0, 1 => length - 1, _ => random.Next(length)
        };
        /// <summary>Verifies mixed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        
        private void Mixed()
        {
            int choice = random.Next(100);
            if (choice < 12)
            {
                int change = random.Next(4) switch { 0 => 1, 1 => Page, _ => random.Next(1, Page + 2) };
                Adjust(depth == 0 || (depth < StackCapacity && random.Next(2) == 0)
                    ? Math.Min(depth + change, StackCapacity) : Math.Max(depth - change, 0));
            }
            else if (choice < 32 && depth > 0) StackAccess(Offset(depth), choice < 22);
            else if (live.Count == 0 || (choice < 47 && live.Count < 24))
                Allocate(random.Next(6) switch
                {
                    0 => 1, 1 => Page - 1, 2 => Page, 3 => Page + 1, _ => random.Next(2, 2 * Page)
                });
            else
            {
                var b = live[random.Next(live.Count)];
                if (choice < 62) Release(b);
                else Access(b, Offset(b.Length), choice < 81);
            }
        }
        /// <summary>Verifies generate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="variant">The variant the scenario value supplied by this test or contract helper.</param>
        
        public void Generate(int variant)
        {
            if (variant == 0)
            {
                int capacity = Frames - ImagePages;
                var bulk = Allocate((capacity + 1) * Page);
                int[] pages = Enumerable.Range(0, capacity + 1).ToArray();
                random.Shuffle(pages);
                for (int i = 0; i < capacity; i++) Access(bulk, pages[i] * Page, true);
                while (checks.Count < Operations - 1)
                    Access(bulk, pages[random.Next(capacity)] * Page, random.Next(2) == 0);
                Access(bulk, pages[capacity] * Page, true);
            }
            else
            {
                // Force ownership sharing and a zero-on-reuse probe in every mixed program.
                var first = Allocate(1);
                var neighbor = Allocate(1);
                Access(first, 0, true);
                Access(neighbor, 0, true);
                Release(first);
                Access(Allocate(1), 0, false);
                Access(neighbor, 0, false);
                // A partial pop must clear the released word even on a retained page.
                Adjust(2);
                StackAccess(0, true);
                Adjust(1);
                Adjust(2);
                StackAccess(0, false);
                while (checks.Count < Operations - 4) Mixed();
                var victim = Allocate(random.Next(1, Page + 2));
                if (variant is 1 or 2)
                {
                    Release(victim);
                    Allocate(victim.Length);
                    Access(victim, 0, variant == 1);
                }
                else
                {
                    int offset = Offset(victim.Length);
                    Access(victim, offset, true);
                    Access(victim, offset, false);
                    if (variant is 3 or 4) Access(victim, variant == 3 ? -1 : victim.Length, variant == 4);
                    else if (variant == 5) Adjust(StackCapacity + 1);
                    else if (variant == 6) Adjust(-1);
                    else Release(victim);
                }
            }
            // A constant image charge makes capacity independent of redundant LI elimination.
            Assert.HasCount(Operations, checks);
            TernaryVmTrap? finalTrap = variant switch
            {
                0 => TernaryVmTrap.MemoryLimitExceeded,
                1 or 2 => TernaryVmTrap.MemoryBounds,
                3 or 4 => TernaryVmTrap.IndexOutOfBounds,
                5 or 6 => TernaryVmTrap.StackBounds,
                _ => null
            };
            Assert.AreEqual(finalTrap, checks[^1].Trap);
            var halt = TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.Halt));
            while (code.Count < ImagePages * Page) code.Add(halt);
            Assert.HasCount(ImagePages * Page, code);
        }
        /// <summary>Verifies replay behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="seed">The seed the scenario value supplied by this test or contract helper.</param>
        /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
        
        public void Replay(int seed, int program)
        {
            var vm = new ExpandedVmMachine(new TernaryVmImage(code, version: 5), Top - StackCapacity, Top);
            int previous = 0;
            for (int i = 0; i < checks.Count; i++)
            {
                var c = checks[i];
                try
                {
                    var stop = vm.Run(c.End - previous);
                    var s = vm.Snapshot();
                    Assert.AreEqual(c.Trap.HasValue ? TernaryVmStopReason.Trapped : TernaryVmStopReason.VmInstructionLimit, stop);
                    Assert.AreEqual(c.Trap, s.Trap);
                    Assert.AreEqual(c.End - (c.Trap.HasValue ? 1 : 0), s.ProgramCounter);
                    Assert.AreEqual((long)c.End, s.MachineSteps);
                    Assert.AreEqual(Top - c.Depth, s.StackPointer);
                    Assert.AreEqual((c.Depth + Page - 1) / Page, s.StackPages);
                    Assert.AreEqual(c.StackFrames, s.StackFrames);
                    Assert.AreEqual(c.HeapPages, s.HeapPages);
                    Assert.AreEqual(c.HeapFrames, s.HeapFrames);
                    Assert.AreEqual(ImagePages, s.ImageFrames);
                    Assert.AreEqual(Frames - ImagePages - c.StackFrames - c.HeapFrames, s.FreeFrames);
                    Assert.AreEqual(c.Live, vm.Heap.LiveCount);
                    Assert.AreEqual(c.Words, vm.Heap.LiveWords);
                    for (int r = 0; r < c.Registers.Length; r++)
                    {
                        long actual = TernaryVmInteger.ToInt64(s.Registers[r]);
                        if (actual != c.Registers[r])
                            Assert.Fail($"r{r} expected {c.Registers[r]}, got {actual}");
                    }
                    previous = c.End;
                }
                catch (Exception error)
                {
                    throw new InvalidOperationException(
                        $"seed={seed} program={program} operation={i + 1} {c.Operation} " +
                        $"pc={vm.ProgramCounter} expected instruction at {c.End - 1}", error);
                }
            }

            if (checks[^1].Trap.HasValue)
            {
                vm.Step();
                Assert.AreEqual((long)previous, vm.MachineSteps);
            }
            else Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1));

            // Inspect surviving writes even if the random program never read them back.
            foreach (var b in live)
            {
                var handle = new ExpandedVmHandle(b.Id, generations[b.Id]);
                foreach (var (offset, expected) in b.Data)
                {
                    long actual = TernaryVmInteger.ToInt64(vm.Heap.Read(handle, offset));
                    if (expected != actual)
                        Assert.Fail($"seed={seed} program={program} token={b.Token} offset={offset} expected {expected}, got {actual}");
                }
            }
        }
    }
}
