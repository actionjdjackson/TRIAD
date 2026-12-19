using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmGuestMemoryStressTests
{
    private const int Page = 729, Frames = 729, Top = 387420489;
    private const int ImagePages = 7, Operations = 1000, StackCapacity = 4 * Page;

    [TestMethod]
    public void RoutineDifferential() => Run(12345, 20);

    [TestMethod]
    [TestCategory("MemoryStress")]
    public void MillionOperationDifferential()
    {
        foreach (int seed in new[] { 17, 729, 2026, 531441 }) Run(seed, 250);
    }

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

    // The oracle uses allocation-relative dictionaries and a flat stack indexed
    // down from the top. It never calls the VM allocator, page table or handle codec.
    private sealed record Block(int Id, int Start, int Length, long Token)
    {
        public Dictionary<int, long> Data { get; } = new();
        public int End => Start + Length;
    }

    private sealed record Checkpoint(int End, string Operation, long[] Registers, int Depth,
        int StackFrames, int HeapPages, int HeapFrames, int Live, int Words, TernaryVmTrap? Trap);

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

        private void Emit(TernaryVmOpcode opcode, int register, long immediate) =>
            code.Add(TernaryVmInstructionCodec.Encode(new(opcode, register, Immediate: immediate)));

        private void Set(int register, long value)
        {
            if (regs[register] == value) return;
            Emit(TernaryVmOpcode.LoadImmediate, register, value);
            regs[register] = value;
        }

        private void Record(string name, TernaryVmTrap? trap = null) =>
            checks.Add(new(code.Count, name, (long[])regs.Clone(), depth, stackFrames.Count,
                mapped.Count, resident.Count, live.Count, words, trap));

        private void Call(int selector)
        {
            Set(5, selector);
            Emit(TernaryVmOpcode.SystemCall, 0, 13);
        }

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

        private long Value() => random.Next(5) == 0 ? 0 : random.NextInt64(-9000000000L, 9000000001L);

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

        private int Offset(int length) => random.Next(4) switch
        {
            0 => 0, 1 => length - 1, _ => random.Next(length)
        };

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
