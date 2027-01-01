using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm complex array identity differential behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmComplexArrayIdentityDifferentialTests
{
    /// <summary>Verifies seeded heap replay matches independent pair model after every operation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        // The independent Python model fixes the complete sequence and expected
    // observable state; C# does not derive expected values from the heap.
    [TestMethod]
    public void SeededHeapReplayMatchesIndependentPairModelAfterEveryOperation()
    {
        const int page = ExpandedVmMemoryProfile.PageWords;
        const int words = 12 * page;
        var roots = new SortedDictionary<string, TritNumber>(StringComparer.Ordinal);
        ExpandedVmHeap? heap = null;
        int scenario = -1, operations = 0, rejected = 0;
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "cx6-heap-vectors.tsv")).Skip(1))
        {
            string[] p = line.Split('\t');
            int id = int.Parse(p[0], CultureInfo.InvariantCulture);
            int tag = int.Parse(p[1], CultureInfo.InvariantCulture);
            if (id != scenario)
            {
                if (heap is not null) Assert.AreEqual(0, heap.LiveWords);
                Assert.IsEmpty(roots);
                heap = new(new ExpandedVmMemory(), 0, words, 256, ExpandedVmHandle.MaximumGeneration,
                    enableStringOwnership: true, enableComplexArrayIdentities: true);
                scenario = id;
            }
            Assert.IsNotNull(heap);
            string op = p[2], name = p[3], target = p[4];
            long a = long.Parse(p[5], CultureInfo.InvariantCulture);
            long b = long.Parse(p[6], CultureInfo.InvariantCulture);
            long c = long.Parse(p[7], CultureInfo.InvariantCulture);
            TernaryVmTrap? expected = p[8] == "-" ? null : Enum.Parse<TernaryVmTrap>(p[8]);
            TernaryVmTrap? actual;
            switch (op)
            {
                case "create":
                    actual = heap.CreateComplexArrayIdentity(a, b, tag, c != 0, out var created);
                    if (actual is null) roots.Add(name, created);
                    break;
                case "store":
                case "wrong":
                    actual = heap.StoreComplexArrayIdentity(roots[name], a, op == "wrong" ? (tag == 32 ? 33 : 32) : tag,
                        FromInt64(b), FromInt64(c));
                    break;
                case "snapshot":
                    actual = heap.SnapshotComplexArrayIdentity(roots[name], tag, out var snapshot);
                    if (actual is null) roots.Add(target, snapshot);
                    break;
                case "alias":
                    actual = heap.ArrayIdentityReference(roots[name], 1);
                    if (actual is null) roots.Add(target, roots[name]);
                    break;
                case "release":
                    actual = heap.ArrayIdentityReference(roots[name], -1);
                    if (actual is null) roots.Remove(name);
                    break;
                default:
                    Assert.Fail($"Unknown replay operation {op}.");
                    return;
            }
            Assert.AreEqual(expected, actual, line);
            heap.ValidateAllocationInvariants();
            string state = State(heap, roots, tag);
            string digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(state)));
            Assert.AreEqual(p[9], digest, $"{line}\nObserved state:\n{state}");
            operations++;
            if (actual is not null) rejected++;
        }
        Assert.IsNotNull(heap);
        Assert.AreEqual(31, scenario);
        Assert.AreEqual(922, operations);
        Assert.AreEqual(345, rejected);
        Assert.IsEmpty(roots);
        Assert.AreEqual(0, heap.LiveWords);
    }
    /// <summary>Verifies seeded mutation replay matches independent pair model after every operation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SeededMutationReplayMatchesIndependentPairModelAfterEveryOperation()
    {
        const int words = 12 * ExpandedVmMemoryProfile.PageWords;
        var roots = new SortedDictionary<string, TritNumber>(StringComparer.Ordinal);
        ExpandedVmHeap? heap = null;
        int scenario = -1, operations = 0, rejected = 0;
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "cx6-mutation-vectors.tsv")).Skip(1))
        {
            string[] p = line.Split('\t');
            int id = int.Parse(p[0], CultureInfo.InvariantCulture);
            int tag = int.Parse(p[1], CultureInfo.InvariantCulture);
            if (id != scenario)
            {
                if (heap is not null) Assert.AreEqual(0, heap.LiveWords);
                Assert.IsEmpty(roots);
                heap = new(new ExpandedVmMemory(), 0, words, 256, ExpandedVmHandle.MaximumGeneration,
                    enableStringOwnership: true, enableComplexArrayIdentities: true);
                scenario = id;
            }
            Assert.IsNotNull(heap);
            string op = p[2], name = p[3], other = p[4], target = p[5];
            long a = long.Parse(p[6], CultureInfo.InvariantCulture);
            long b = long.Parse(p[7], CultureInfo.InvariantCulture);
            long c = long.Parse(p[8], CultureInfo.InvariantCulture);
            TernaryVmTrap? expected = p[9] == "-" ? null : Enum.Parse<TernaryVmTrap>(p[9]);
            TernaryVmTrap? actual;
            TritNumber? result = null;
            switch (op)
            {
                case "create":
                    actual = heap.CreateComplexArrayIdentity(a, b, tag, c != 0, out var created);
                    if (actual is null) roots.Add(name, created);
                    break;
                case "store":
                    actual = heap.StoreComplexArrayIdentity(roots[name], a, tag, FromInt64(b), FromInt64(c));
                    break;
                case "append":
                    actual = heap.AppendComplexArrayIdentity(roots[name], tag, FromInt64(b), FromInt64(c));
                    break;
                case "push":
                    actual = heap.PushComplexArrayIdentity(roots[name], tag, FromInt64(b), FromInt64(c));
                    break;
                case "adaptive":
                    actual = heap.PushAdaptiveComplexArrayIdentity(roots[name], tag, FromInt64(b), FromInt64(c));
                    break;
                case "pop":
                    actual = heap.PopComplexArrayIdentity(roots[name], tag, out var r, out var i);
                    Assert.AreEqual(long.Parse(p[10], CultureInfo.InvariantCulture), ToInt64(r), line);
                    Assert.AreEqual(long.Parse(p[11], CultureInfo.InvariantCulture), ToInt64(i), line);
                    break;
                case "reserve":
                    actual = heap.ReserveComplexArrayIdentity(roots[name], a, tag);
                    break;
                case "bulk":
                    actual = heap.PushManyComplexArrayIdentity(roots[name], roots[other], tag, a);
                    break;
                case "popmany":
                    actual = heap.PopManyComplexArrayIdentity(roots[name], a, tag, out result);
                    break;
                case "copy":
                    actual = heap.CopyComplexArrayIdentity(roots[name], tag, out result);
                    break;
                case "slice":
                    actual = heap.SliceComplexArrayIdentity(roots[name], a, b, tag, out result);
                    break;
                case "concat":
                    actual = heap.ConcatComplexArrayIdentities(roots[name], roots[other], tag, out result);
                    break;
                case "clear":
                    actual = heap.ClearComplexArrayIdentity(roots[name], tag);
                    break;
                case "shrink":
                    actual = heap.ShrinkComplexArrayIdentity(roots[name], tag);
                    break;
                case "snapshot":
                    actual = heap.SnapshotComplexArrayIdentity(roots[name], tag, out result);
                    break;
                case "alias":
                    actual = heap.ArrayIdentityReference(roots[name], 1);
                    if (actual is null) roots.Add(target, roots[name]);
                    break;
                case "release":
                    actual = heap.ArrayIdentityReference(roots[name], -1);
                    if (actual is null) roots.Remove(name);
                    break;
                default:
                    Assert.Fail($"Unknown replay operation {op}.");
                    return;
            }
            Assert.AreEqual(expected, actual, line);
            if (result is not null)
            {
                if (actual is null) roots.Add(target, result);
                else Assert.AreEqual(FromInt64(0), result, line);
            }
            heap.ValidateAllocationInvariants();
            string state = State(heap, roots, tag, signedTag: true);
            string digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(state)));
            Assert.AreEqual(p[12], digest, $"{line}\nObserved state:\n{state}");
            operations++;
            if (actual is not null) rejected++;
        }
        Assert.IsNotNull(heap);
        Assert.AreEqual(23, scenario);
        Assert.AreEqual(1332, operations);
        Assert.AreEqual(131, rejected);
        Assert.IsEmpty(roots);
        Assert.AreEqual(0, heap.LiveWords);
    }
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="heap">The heap the scenario value supplied by this test or contract helper.</param>
    /// <param name="roots">The roots the scenario value supplied by this test or contract helper.</param>
    /// <param name="tag">The tag the scenario value supplied by this test or contract helper.</param>
    /// <param name="signedTag">The signed tag the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static string State(ExpandedVmHeap heap, SortedDictionary<string, TritNumber> roots, int tag, bool signedTag = false)
    {
        var output = new StringBuilder();
        output.Append(FormattableString.Invariant($"{heap.LiveCount}|{heap.LiveWords}|{heap.MappedPages}|{heap.ResidentPages}\n"));
        var backings = roots.ToDictionary(pair => pair.Key, pair => heap.Read(ExpandedVmHandle.Unpack(pair.Value), 1));
        foreach (var (name, identity) in roots)
        {
            var backing = backings[name];
            string firstIdentity = roots.First(pair => pair.Value.Equals(identity)).Key;
            string firstBacking = roots.First(pair => backings[pair.Key].Equals(backing)).Key;
            Assert.IsNull(heap.ComplexArrayIdentitySize(identity, tag, out int length, out int capacity));
            long identityCount = ToInt64(heap.Read(ExpandedVmHandle.Unpack(identity), 0));
            long backingCount = ToInt64(heap.Read(ExpandedVmHandle.Unpack(backing), 0));
            output.Append(FormattableString.Invariant($"{name}|{firstIdentity}|{firstBacking}|{identityCount}|{backingCount}|{length}|{capacity}|"));
            if (signedTag)
                output.Append(FormattableString.Invariant($"{ToInt64(heap.Read(ExpandedVmHandle.Unpack(backing), 3))}|"));
            for (int index = 0; index < length; index++)
            {
                Assert.IsNull(heap.LoadComplexArrayIdentity(identity, index, tag, out var r, out var i));
                output.Append(FormattableString.Invariant($"{ToInt64(r)},{ToInt64(i)};"));
            }
            output.Append('\n');
        }
        return output.ToString();
    }
}
