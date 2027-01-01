using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm memory stress behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmMemoryStressTests
{
    private static readonly TritNumber[] Values = [
        TritNumber.Parse(new string('0', 27)),
        TritNumber.Parse(new string('0', 26) + "+"),
        TritNumber.Parse(new string('0', 26) + "-")];
    /// <summary>Verifies routine differential behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RoutineDifferential() => Run(12345, 20000);
    /// <summary>Verifies million operation differential behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    [TestCategory("MemoryStress")]
    public void MillionOperationDifferential()
    {
        foreach (int seed in new[] { 17, 729, 2026, 531441 }) Run(seed, 250000);
    }
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="seed">The seed the scenario value supplied by this test or contract helper.</param>
    /// <param name="operations">The operations the scenario value supplied by this test or contract helper.</param>
    
    private static void Run(int seed, int operations)
    {
        var random = new Random(seed);
        var memory = new ExpandedVmMemory();
        // Null payload means mapped but nonresident. Sparse dictionaries store only writes.
        var model = new Dictionary<int, Dictionary<int, int>?>();
        var directories = new int[729];
        int leaves = 0, resident = 0, exhausted = 0;
        var candidates = new int[2048];
        for (int i = 0; i < candidates.Length; i++)
            candidates[i] = i < 1024 ? i : random.Next(531441);
        candidates[^1] = 531440;
        // Start under pressure, with a distinct pending page.
        for (int i = 0; i < 1024; i++) Map(i);
        for (int i = 0; i < 729; i++) Write(i, 728, 1);
        Write(729, 0, 2);
        for (int step = 0; step < operations; step++)
        {
            int page = candidates[random.Next(candidates.Length)];
            int offset = step % 3 == 0 ? 0 : step % 3 == 1 ? 728 : random.Next(729);
            long address = page * 729L + offset;
            try
            {
                switch (random.Next(8))
                {
                    case 0: case 1:
                        if (model.ContainsKey(page)) Assert.ThrowsExactly<InvalidOperationException>(() => memory.Map(page * 729L));
                        else Map(page);
                        break;
                    case 2:
                        if (model.ContainsKey(page)) Unmap(page);
                        else Assert.ThrowsExactly<InvalidOperationException>(() => memory.Unmap(page * 729L));
                        break;
                    case 3: case 4: case 5:
                        if (model.ContainsKey(page)) Write(page, offset, random.Next(Values.Length));
                        else Assert.ThrowsExactly<InvalidOperationException>(() => memory.TryWrite(address, Values[1]));
                        break;
                    default:
                        if (model.TryGetValue(page, out var payload))
                            Assert.AreEqual(Values[payload?.GetValueOrDefault(offset) ?? 0], memory.Read(address));
                        else Assert.ThrowsExactly<InvalidOperationException>(() => memory.Read(address));
                        break;
                }
                var lookup = memory.Lookup(address);
                var expected = !model.TryGetValue(page, out var data) ? ExpandedVmPageState.Unmapped :
                    data is null ? ExpandedVmPageState.Nonresident : ExpandedVmPageState.Resident;
                Assert.AreEqual(expected, lookup.State);
                if (expected == ExpandedVmPageState.Resident)
                {
                    int physical = lookup.PhysicalAddress!.Value;
                    Assert.IsTrue(physical >= 0 && physical < 531441);
                    Assert.AreEqual(offset, physical % 729);
                    Assert.AreEqual(Values[data!.GetValueOrDefault(offset)], memory.Read(address));
                }
                else Assert.IsNull(lookup.PhysicalAddress);
                CheckCounts();
                if (step % 4096 == 0) Audit();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Seed={seed}, step={step}, page={page}, offset={offset}", ex);
            }
        }
        Audit();
        Assert.IsGreaterThan(0, exhausted);
        foreach (int page in model.Keys.ToArray()) Unmap(page);
        CheckCounts();
        Assert.AreEqual(0, memory.AllocatedFrames);
        Assert.AreEqual(729, memory.ReservedTableEntries);
        // Maps one modeled page and updates the stress model's directory and leaf counts.
        void Map(int page)
        {
            memory.Map(page * 729L);
            model.Add(page, null);
            if (directories[page / 729]++ == 0) leaves++;
            Assert.AreEqual(Values[0], memory.Read(page * 729L + 728));
        }
        // Executes a local helper step used by the surrounding test scenario.
                void Unmap(int page)
        {
            memory.Unmap(page * 729L);
            if (model[page] is not null) resident--;
            model.Remove(page);
            if (--directories[page / 729] == 0) leaves--;
        }
        // Executes a local helper step used by the surrounding test scenario.
                void Write(int page, int offset, int value)
        {
            var payload = model[page];
            bool expected = payload is not null || resident < 729;
            Assert.AreEqual(expected, memory.TryWrite(page * 729L + offset, Values[value]));
            if (!expected) { exhausted++; return; }
            if (payload is null)
            {
                payload = new Dictionary<int, int>();
                model[page] = payload;
                resident++;
                int other = (offset + 1) % 729;
                Assert.AreEqual(Values[0], memory.Read(page * 729L + other));
            }
            payload[offset] = value;
        }
        // Executes a local helper step used by the surrounding test scenario.
                void CheckCounts()
        {
            Assert.HasCount(memory.MappedPages, model);
            Assert.AreEqual(resident, memory.ResidentPages);
            Assert.AreEqual(resident, memory.AllocatedFrames);
            Assert.AreEqual(729 - resident, memory.FreeFrames);
            Assert.AreEqual(resident * 729, memory.ResidentWords);
            Assert.AreEqual((1 + leaves) * 729, memory.ReservedTableEntries);
        }
        // Executes a local helper step used by the surrounding test scenario.
                void Audit()
        {
            var frames = new HashSet<int>();
            foreach (var (page, payload) in model)
            {
                long address = page * 729L;
                var lookup = memory.Lookup(address);
                Assert.AreEqual(payload is null ? ExpandedVmPageState.Nonresident : ExpandedVmPageState.Resident, lookup.State);
                if (payload is not null)
                {
                    Assert.IsTrue(frames.Add(lookup.PhysicalAddress!.Value / 729));
                    foreach (var (offset, value) in payload)
                        Assert.AreEqual(Values[value], memory.Read(address + offset));
                }
                Assert.AreEqual(Values[payload?.GetValueOrDefault(0) ?? 0], memory.Read(address));
                Assert.AreEqual(Values[payload?.GetValueOrDefault(728) ?? 0], memory.Read(address + 728));
            }
            Assert.HasCount(resident, frames);
        }
    }
}
