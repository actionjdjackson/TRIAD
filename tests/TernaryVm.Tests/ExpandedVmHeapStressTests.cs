using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmHeapStressTests
{
    private const int W = 729, Capacity = 740 * W, Slots = 64;
    private static readonly TritNumber[] Values = [TernaryVmInteger.FromInt64(0), TernaryVmInteger.FromInt64(1), TernaryVmInteger.FromInt64(-1)];
    private sealed record Block(ExpandedVmHandle Handle, int Start, int Length)
    {
        public Dictionary<int, int> Data { get; } = new();
    }

    [TestMethod]
    public void RoutineDifferential() => Run(12345, 20000);

    [TestMethod]
    [TestCategory("MemoryStress")]
    public void MillionOperationDifferential()
    {
        foreach (int seed in new[] { 17, 729, 2026, 531441 }) Run(seed, 250000);
    }

    private static void Run(int seed, int operations)
    {
        // Cross a directory boundary. The oracle searches sorted live ranges,
        // rather than maintaining the production allocator's free extents.
        const int origin = W * W - 2 * W;
        var heap = new ExpandedVmHeap(origin, origin + Capacity, Slots);
        var random = new Random(seed);
        var live = new List<Block>();
        var generations = new int[Slots];
        var stale = new ExpandedVmHandle[Slots];
        var owners = new int[740];
        var resident = new bool[740];
        int mapped = 0, frames = 0, words = 0, exhausted = 0, rejected = 0;
        int step = -1;
        try
        {
            var bulk = Allocate(729 * W)!;
            var pending = Allocate(W)!;
            for (int p = 0; p < 729; p++) Write(bulk, p * W, 1);
            Write(pending, 0, 2);
            Release(bulk);
            Write(pending, 0, 2);
            Release(pending);
            for (step = 0; step < operations; step++)
            {
                int op = random.Next(100);
                if (op < 20 || live.Count == 0)
                {
                    int size = random.Next(8) switch { 0 => 1, 1 => W - 1, 2 => W, 3 => W + 1, 4 => 3 * W, 5 => Capacity + 1, _ => random.Next(2, 300) };
                    Allocate(size);
                }
                else
                {
                    var b = live[random.Next(live.Count)];
                    int offset = random.Next(3) switch { 0 => 0, 1 => b.Length - 1, _ => random.Next(b.Length) };
                    if (op < 35) Release(b);
                    else if (op < 60) Write(b, offset, random.Next(Values.Length));
                    else if (op < 85) Read(b, offset);
                    else
                    {
                        var old = stale[random.Next(Slots)];
                        Assert.ThrowsExactly<InvalidOperationException>(() => heap.Read(old, 0));
                        Assert.ThrowsExactly<InvalidOperationException>(() => heap.TryWrite(old, 0, Values[1]));
                        Assert.ThrowsExactly<InvalidOperationException>(() => heap.Release(old));
                        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => heap.Read(b.Handle, b.Length));
                        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => heap.TryWrite(b.Handle, -1, Values[1]));
                        rejected++;
                    }
                }
                Counts();
                if (step % 4096 == 0) Audit();
            }
            Audit();
            foreach (var b in live.ToArray()) Release(b);
            Counts();
            Assert.AreEqual(0, heap.LiveCount);
            Assert.AreEqual(0, heap.MappedPages);
            Assert.AreEqual(729, heap.FreeFrames);
            Assert.AreEqual(W, heap.ReservedTableEntries);
            Assert.IsGreaterThan(0, exhausted);
            Assert.IsGreaterThan(0, rejected);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Heap differential seed={seed}, step={step}", ex);
        }

        Block? Allocate(int length)
        {
            int start = 0;
            foreach (var b in live.OrderBy(b => b.Start))
            {
                if (b.Start - start >= length) break;
                start = b.Start + b.Length;
            }
            int id = Array.FindIndex(generations, g => g == 0);
            // Lowest available identifier, including previously released slots.
            for (int i = 0; i < Slots; i++)
                if (!live.Any(b => b.Handle.Identifier == i)) { id = i; break; }
            bool expected = live.Count < Slots && length <= Capacity - start;
            Assert.AreEqual(expected, heap.TryAllocate(length, out var handle));
            if (!expected) { Assert.AreEqual(default(ExpandedVmHandle), handle); return null; }
            Assert.AreEqual(new ExpandedVmHandle(id, ++generations[id]), handle);
            var block = new Block(handle, start, length);
            live.Add(block);
            words += length;
            for (int p = start / W; p <= (start + length - 1) / W; p++)
                if (owners[p]++ == 0) mapped++;
            Read(block, 0);
            Read(block, length - 1);
            return block;
        }
        void Release(Block b)
        {
            heap.Release(b.Handle);
            stale[b.Handle.Identifier] = b.Handle;
            live.Remove(b);
            words -= b.Length;
            for (int p = b.Start / W; p <= (b.Start + b.Length - 1) / W; p++)
                if (--owners[p] == 0)
                {
                    mapped--;
                    if (resident[p]) { resident[p] = false; frames--; }
                }
            Assert.ThrowsExactly<InvalidOperationException>(() => heap.Read(b.Handle, 0));
        }
        void Write(Block b, int offset, int value)
        {
            int p = (b.Start + offset) / W;
            bool expected = resident[p] || frames < 729;
            Assert.AreEqual(expected, heap.TryWrite(b.Handle, offset, Values[value]));
            if (expected)
            {
                if (!resident[p]) { resident[p] = true; frames++; }
                if (value == 0) b.Data.Remove(offset); else b.Data[offset] = value;
            }
            else exhausted++;
            Read(b, offset);
        }
        void Read(Block b, int offset) => Assert.AreEqual(Values[b.Data.GetValueOrDefault(offset)], heap.Read(b.Handle, offset));
        void Counts()
        {
            Assert.AreEqual(live.Count, heap.LiveCount);
            Assert.AreEqual(words, heap.LiveWords);
            Assert.AreEqual(mapped, heap.MappedPages);
            Assert.AreEqual(frames, heap.ResidentPages);
            Assert.AreEqual(729 - frames, heap.FreeFrames);
        }
        void Audit()
        {
            Counts();
            int leaves = (owners.Take(2).Any(n => n > 0) ? 1 : 0) +
                (owners.Skip(2).Take(729).Any(n => n > 0) ? 1 : 0) +
                (owners.Skip(731).Any(n => n > 0) ? 1 : 0);
            Assert.AreEqual((1 + leaves) * W, heap.ReservedTableEntries);
            foreach (var b in live)
            {
                for (int offset = 0; offset < b.Length; offset++) Read(b, offset);
            }
        }
    }
}
