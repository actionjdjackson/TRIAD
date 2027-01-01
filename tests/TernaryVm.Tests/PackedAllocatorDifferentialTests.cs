using System.Collections;
using System.Reflection;
using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains packed allocator differential behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class PackedAllocatorDifferentialTests
{
    /// <summary>Contains pair behavior and validates the documented test or verification contract.</summary>
    /// <param name="start">The start the scenario value supplied by this test or contract helper.</param>
    /// <param name="end">The end the scenario value supplied by this test or contract helper.</param>
        private sealed class Pair(int start, int end)
    {
        public readonly TernaryHeapAllocator Original = new(start, end);
        public readonly PackedTernaryHeapAllocator Packed = new(start, end);
        public string Context = "initial";
        /// <summary>Verifies check behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
                public void Check()
        {
            Original.ValidateInvariants(); Packed.ValidateInvariants();
            Assert.AreEqual(Original.Diagnostics(), Packed.Diagnostics(), Context);
            CollectionAssert.AreEqual(Original.Snapshot().ToArray(), Packed.Snapshot().ToArray(), Context);
            Assert.AreEqual(16 + 3 * Original.Snapshot().Count, Packed.ActiveMetadataWords, Context);
            Assert.AreEqual(16 + 3 * (end - start), Packed.ReservedMetadataWords, Context);
        }
        /// <summary>Verifies both behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
        /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
        /// <param name="expectedError">The expected error the scenario value supplied by this test or contract helper.</param>
        /// <typeparam name="T">The t value type used by this test or contract helper.</typeparam>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
                public T Both<T>(Func<T> a, Func<T> b, Type? expectedError = null)
        {
            var before = expectedError is null ? null : Original.Snapshot().ToArray();
            var stats = Original.Diagnostics();
            var x = Outcome(a); var y = Outcome(b);
            Assert.AreEqual(expectedError, x.Error, Context);
            Assert.AreEqual(expectedError, y.Error, Context);
            Assert.AreEqual(x.Value, y.Value, Context);
            Check();
            if (before is not null)
            {
                CollectionAssert.AreEqual(before, Original.Snapshot().ToArray(), Context);
                Assert.AreEqual(stats, Original.Diagnostics(), Context);
            }
            return x.Value;
        }
        /// <summary>Verifies allocate behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="size">The size the scenario value supplied by this test or contract helper.</param>
        /// <param name="pinned">The pinned the scenario value supplied by this test or contract helper.</param>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
                public (bool Success, HeapHandle Handle) Allocate(int size, bool pinned = false) => Both(
            () => (Original.TryAllocate(size, out var h, pinned), h),
            () => (Packed.TryAllocate(size, out var h, pinned), h),
            size <= 0 ? typeof(ArgumentOutOfRangeException) : null);
        /// <summary>Verifies release behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
        /// <param name="stale">The stale the scenario value supplied by this test or contract helper.</param>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
                public bool Release(HeapHandle h, bool stale = false) => Both(() => Original.Release(h), () => Packed.Release(h),
            stale ? typeof(InvalidOperationException) : null);
        /// <summary>Verifies retain behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
        /// <param name="stale">The stale the scenario value supplied by this test or contract helper.</param>
                public void Retain(HeapHandle h, bool stale = false) => Both(() => { Original.Retain(h); return true; },
            () => { Packed.Retain(h); return true; }, stale ? typeof(InvalidOperationException) : null);
        /// <summary>Verifies size behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="h">The h the scenario value supplied by this test or contract helper.</param>
        /// <param name="stale">The stale the scenario value supplied by this test or contract helper.</param>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
                public int Size(HeapHandle h, bool stale = false) => Both(() => Original.GetSize(h), () => Packed.GetSize(h),
            stale ? typeof(InvalidOperationException) : null);
        /// <summary>Verifies query behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="address">The address the scenario value supplied by this test or contract helper.</param>
        /// <param name="size">The size the scenario value supplied by this test or contract helper.</param>
                public void Query(long address, long size)
        {
            Both(() => QueryInternal(Original, "ContainsLiveWord", address),
                 () => QueryInternal(Packed, "ContainsLiveWord", address));
            Both(() => QueryInternal(Original, "ContainsLiveSpan", address, size),
                 () => QueryInternal(Packed, "ContainsLiveSpan", address, size));
        }
    }
    /// <summary>Verifies outcome behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="action">The action the scenario value supplied by this test or contract helper.</param>
    /// <typeparam name="T">The t value type used by this test or contract helper.</typeparam>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static (T Value, Type? Error) Outcome<T>(Func<T> action)
    {
        try { return (action(), null); }
        catch (Exception ex) { return (default!, ex.GetType()); }
    }
    /// <summary>Verifies query internal behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <param name="args">The args the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static bool QueryInternal(object heap, string name, params object[] args) =>
        (bool)heap.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(heap, args)!;
    /// <summary>Verifies seeded one hundred thousand operations behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SeededOneHundredThousandOperations()
    {
        foreach (var (start, capacity, seed) in new[] { (0, 0, 729), (4095, 1, 81),
            (3280, 17, 27), (100, 64, 9), (0, 4096, 3) })
        {
            var pair = new Pair(start, start + capacity);
            var random = new Random(seed);
            var stale = new List<HeapHandle>();
            pair.Check();
            for (int step = 0; step < 20000; step++)
            {
                pair.Context = $"seed={seed}, capacity={capacity}, step={step}";
                var live = pair.Original.Snapshot().Where(b => b.State != HeapBlockState.Free).ToArray();
                var managed = live.Where(b => b.State == HeapBlockState.Managed).ToArray();
                // Limit large-heap occupancy to keep this regression practical; full partitions are tested separately.
                int op = random.Next(100);
                if (managed.Length >= 24) op = 65;
                if (op < 36)
                {
                    int size = random.Next(10) == 0 ? capacity + 1 : random.Next(1, 18);
                    pair.Allocate(size, live.Length < 4 && random.Next(30) == 0);
                }
                else if (op < 55 && live.Length != 0)
                {
                    var b = live[random.Next(live.Length)]; pair.Retain(new(b.Address, b.Generation));
                }
                else if (op < 82 && managed.Length != 0)
                {
                    var b = managed[random.Next(managed.Length)]; var h = new HeapHandle(b.Address, b.Generation);
                    if (pair.Release(h)) stale.Add(h);
                }
                else if (op < 90 && live.Length != 0)
                {
                    var b = live[random.Next(live.Length)]; var h = new HeapHandle(b.Address, b.Generation);
                    pair.Size(h); pair.Query(b.Address, b.Words);
                }
                else if (op < 95)
                {
                    var h = stale.Count == 0 ? new HeapHandle(-1, 0) : stale[random.Next(stale.Count)];
                    pair.Retain(h, true); pair.Release(h, true); pair.Size(h, true);
                }
                else
                {
                    pair.Allocate(random.Next(2) == 0 ? 0 : -1);
                    pair.Query(random.Next(-1, 4098), random.Next(-1, 19));
                }
            }
        }
    }
    /// <summary>Verifies fragmentation pinned and full partition behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FragmentationPinnedAndFullPartition()
    {
        var p = new Pair(3270, 3302); p.Check();
        var handles = Enumerable.Range(0, 32).Select(i => p.Allocate(1, i == 15).Handle).ToArray();
        Assert.IsFalse(p.Allocate(1).Success);
        for (int i = 0; i < 32; i += 2) Assert.IsTrue(p.Release(handles[i]));
        Assert.IsFalse(p.Allocate(2).Success);
        for (int i = 1; i < 32; i += 2) if (i != 15) Assert.IsTrue(p.Release(handles[i]));
        p.Retain(handles[15]); Assert.IsFalse(p.Release(handles[15])); Assert.AreEqual(1, p.Size(handles[15]));
        var reused = p.Allocate(15); Assert.IsTrue(reused.Success); Assert.AreEqual(3270, reused.Handle.Address);
        Assert.AreNotEqual(handles[0], reused.Handle); p.Size(handles[0], true); p.Release(handles[0], true);
        foreach (long a in new long[] { long.MinValue, 3269, 3270, 3284, 3285, 3286, 3302, long.MaxValue })
            foreach (long n in new long[] { -1, 0, 1, 15, 16, long.MaxValue }) p.Query(a, n);
    }
    /// <summary>Verifies field behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="target">The target the scenario value supplied by this test or contract helper.</param>
    /// <param name="name">The name the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // Test-only injection of equivalent logical states. No production mutation hook is added.
    private static FieldInfo Field(object target, string name) => target.GetType().GetField(name,
        BindingFlags.Instance | BindingFlags.NonPublic)!;
    /// <summary>Verifies encode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <param name="width">The width the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TritNumber Encode(long value, int width)
    {
        var digits = new sbyte[27];
        for (int i = 0; i < width; i++)
        {
            long r = value % 3; value /= 3;
            if (r == 2) { digits[i] = -1; value++; } else digits[i] = (sbyte)r;
        }
        return TritNumber.FromLeastSignificantFirst(digits);
    }
    /// <summary>Verifies counter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="field">The field the scenario value supplied by this test or contract helper.</param>
    /// <param name="slot">The slot the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
        private static void Counter(Pair p, string field, int slot, long value)
    {
        Field(p.Original, field).SetValue(p.Original, value);
        var memory = (TritNumber[])Field(p.Packed, "memory").GetValue(p.Packed)!;
        const long radix = 7625597484987L;
        memory[slot] = Encode(value % radix, 27); memory[slot + 1] = Encode(value / radix, 13);
    }
    /// <summary>Verifies references behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
        private static void References(Pair p, int count)
    {
        var blocks = (IList)Field(p.Original, "blocks").GetValue(p.Original)!;
        var b = p.Original.Snapshot()[0] with { References = count };
        blocks[0] = Activator.CreateInstance(blocks[0]!.GetType(), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, new object[] { b.Address, b.Words, b.State, b.References, b.Generation }, null);
        var packed = PackedHeapDescriptorCodec.Pack(b);
        var memory = (TritNumber[])Field(p.Packed, "memory").GetValue(p.Packed)!;
        memory[16] = packed.Word0; memory[17] = packed.Word1; memory[18] = packed.Word2;
    }
    /// <summary>Verifies overflow behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="a">The a the scenario value supplied by this test or contract helper.</param>
    /// <param name="b">The b the scenario value supplied by this test or contract helper.</param>
        private static void Overflow(Pair p, Action a, Action b)
    {
        p.Check(); var before = p.Original.Snapshot().ToArray(); var stats = p.Original.Diagnostics();
        var raw = p.Packed.MetadataSnapshot().ToArray();
        Assert.ThrowsExactly<OverflowException>(() => a()); Assert.ThrowsExactly<OverflowException>(() => b());
        p.Check(); Assert.AreEqual(stats, p.Original.Diagnostics());
        CollectionAssert.AreEqual(before, p.Original.Snapshot().ToArray());
        CollectionAssert.AreEqual(raw, p.Packed.MetadataSnapshot().ToArray());
    }
    /// <summary>Verifies reference and generation overflow are atomic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ReferenceAndGenerationOverflowAreAtomic()
    {
        var p = new Pair(0, 2); var h = p.Allocate(1).Handle;
        References(p, 59048); p.Check(); p.Retain(h); Assert.AreEqual(59049, p.Packed.Snapshot()[0].References);
        p.Release(h); References(p, int.MaxValue); p.Check();
        Overflow(p, () => p.Original.Retain(h), () => p.Packed.Retain(h));
        Assert.IsFalse(p.Release(h)); Assert.AreEqual(int.MaxValue - 1, p.Packed.Snapshot()[0].References);
        var rollover = new Pair(0, 2);
        const long previous = 7625597484986L;
        Counter(rollover, "generation", 6, previous); Counter(rollover, "allocations", 8, previous);
        Counter(rollover, "reclamations", 10, previous); Counter(rollover, "reclaimedWords", 12, previous);
        rollover.Check();
        Assert.AreEqual(previous + 1, rollover.Allocate(1).Handle.Generation);
        var q = new Pair(0, 2);
        Counter(q, "generation", 6, long.MaxValue - 1); Counter(q, "allocations", 8, long.MaxValue - 1);
        Counter(q, "reclamations", 10, long.MaxValue - 1); Counter(q, "reclaimedWords", 12, long.MaxValue - 1);
        var last = q.Allocate(1); Assert.IsTrue(last.Success); Assert.AreEqual(long.MaxValue, last.Handle.Generation);
        Overflow(q, () => q.Original.TryAllocate(1, out _), () => q.Packed.TryAllocate(1, out _));
    }
    /// <summary>Verifies failure and reclaimed word counter overflow are atomic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void FailureAndReclaimedWordCounterOverflowAreAtomic()
    {
        var p = new Pair(0, 0); Counter(p, "failedAllocations", 14, long.MaxValue - 1);
        Assert.IsFalse(p.Allocate(1).Success);
        Overflow(p, () => p.Original.TryAllocate(1, out _), () => p.Packed.TryAllocate(1, out _));
        var q = new Pair(0, 3); var h = q.Allocate(2).Handle;
        Counter(q, "reclaimedWords", 12, long.MaxValue - 1);
        Overflow(q, () => q.Original.Release(h), () => q.Packed.Release(h));
    }
}
