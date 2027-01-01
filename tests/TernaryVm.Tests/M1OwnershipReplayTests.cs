using System.Globalization;
using Triad.TernaryVm.M1;

namespace TernaryVm.Tests;
/// <summary>Contains m1 ownership replay behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1OwnershipReplayTests
{
    /// <summary>Contains observation behavior and validates the documented test or verification contract.</summary>
    /// <param name="descriptor">The descriptor the scenario value supplied by this test or contract helper.</param>
        private sealed class Observation(M1ObjectDescriptor descriptor)
    {
        /// <summary>Gets or sets the descriptor value used by the surrounding test scenario.</summary>
                internal M1ObjectDescriptor Descriptor { get; } = descriptor;
        /// <summary>Gets or sets the reference value used by the surrounding test scenario.</summary>
                internal M1ReferenceWord Reference { get; set; }
        /// <summary>Gets or sets the owners value used by the surrounding test scenario.</summary>
                internal long Owners { get; set; }
        /// <summary>Gets or sets the pins value used by the surrounding test scenario.</summary>
                internal List<M1KernelPin> Pins { get; } = [];
        /// <summary>Gets or sets the children value used by the surrounding test scenario.</summary>
                internal long[] Children { get; } = new long[2];
        /// <summary>Gets or sets the scalar value used by the surrounding test scenario.</summary>
                internal long Scalar { get; set; }
    }
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="t">The t the scenario value supplied by this test or contract helper.</param>
    /// <param name="refs">The refs the scenario value supplied by this test or contract helper.</param>
    /// <param name="pins">The pins the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // Walk every edge through the ordinary protected load boundary or a pin.
    // No direct introspection of the host backing/edge dictionaries.
    private static string State(M1LocalHandleTable t, List<M1ReferenceWord> refs, List<M1KernelPin?> pins)
    {
        var observed = new SortedDictionary<int, Observation>();
        var pending = new Queue<Observation>();
        // Executes a local helper step used by the surrounding test scenario.
                Observation At(M1ObjectDescriptor descriptor)
        {
            if (!observed.TryGetValue(descriptor.Base, out var item))
            {
                observed.Add(descriptor.Base, item = new(descriptor));
                pending.Enqueue(item);
            }
            Assert.AreEqual(item.Descriptor, descriptor);
            return item;
        }
        // Executes a local helper step used by the surrounding test scenario.
                void Visit(M1ReferenceWord reference)
        {
            if (t.TryInspect(reference, out var d, out var owners) != M1HandleStatus.Success) return;
            var item = At(d);
            if (item.Owners > 0) Assert.AreEqual(item.Owners, owners);
            item.Owners = owners;
            item.Reference = reference;
        }
        foreach (var reference in refs) Visit(reference);
        foreach (var pin in pins)
            if (t.TryInspectPin(pin, out var d) == M1HandleStatus.Success) At(d).Pins.Add(pin!);
        while (pending.TryDequeue(out var item))
        {
            for (int offset = 0; offset < 2; offset++)
            {
                var status = item.Owners != 0
                    ? t.TryLoadOwning(item.Reference, offset, out var child)
                    : t.TryLoadOwningPin(item.Pins[0], offset, out child);
                Assert.AreEqual(M1HandleStatus.Success, status);
                Assert.IsNull(child.Owner);
                item.Children[offset] = child.Word;
                if (child != default)
                {
                    Assert.AreEqual(M1HandleStatus.Success, t.TryInspect(child, out _, out _));
                    Visit(child);
                }
            }
            var read = item.Owners != 0
                ? t.TryReadWord(item.Reference, 2, out var scalar)
                : t.TryReadPin(item.Pins[0], 2, out scalar);
            Assert.AreEqual(M1HandleStatus.Success, read);
            item.Scalar = scalar;
        }
        Assert.HasCount(t.BackingCount, observed);
        string ledger = FormattableString.Invariant($"{t.LiveCount},{t.TotalOwners},{t.RetiredCount},{t.AvailableSlots},{t.BackingCount},{t.BackingWords},{t.PinCount},{t.NonzeroWords},{t.ReclaimedCount},{t.OwningFieldCount},{t.OwningEdgeCount}");
        return ledger + "|" + string.Join(';', observed.Values.Select(item =>
            FormattableString.Invariant($"{item.Descriptor.Base}:{item.Reference.Word}:{item.Owners}:{item.Pins.Count}:{item.Children[0]}:{item.Children[1]}:{item.Scalar}")));
    }
    /// <summary>Verifies independent root and edge count oracle matches every transaction behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IndependentRootAndEdgeCountOracleMatchesEveryTransaction()
    {
        M1LocalHandleTable? table = null;
        List<M1ReferenceWord> refs = [];
        List<M1KernelPin?> pins = [];
        int rows = 0;
        // Executes a local helper step used by the surrounding test scenario.
                void Finish()
        {
            if (table is not { } t) return;
            t.Close();
            t.ValidateInvariants();
            Assert.AreEqual(0, t.BackingCount);
            Assert.AreEqual(0, t.OwningEdgeCount);
            Assert.AreEqual(0, t.OwningFieldCount);
            Assert.AreEqual(0L, t.TotalOwners);
            Assert.AreEqual(0, t.PinCount);
        }
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "m1e-c-vectors.tsv")))
        {
            var f = line.Split('\t');
            // Executes a local helper step used by the surrounding test scenario.
                        int I(int i) => int.Parse(f[i], CultureInfo.InvariantCulture);
            // Executes a local helper step used by the surrounding test scenario.
                        long L(int i) => long.Parse(f[i], CultureInfo.InvariantCulture);
            if (I(1) == 0)
            {
                Finish();
                table = new(new M1Incarnation(I(0)+1), 5, 4, 0, 21, 3);
                refs = [default];
                pins = [null];
            }
            var t = table!;
            int a = I(3), b = I(4);
            var result = default(M1ReferenceWord);
            long value = 0;
            M1HandleStatus status;
            switch (f[2])
            {
                case "alloc": status = t.TryInstall(new(1,a,3,3), [0,1], out result); break;
                case "numeric": status = M1HandleStatus.Success; result = M1ReferenceWord.Numeric(refs[a].Word); break;
                case "borrow": status = t.TryBorrow(refs[a], out result); break;
                case "retain": status = t.TryRetain(refs[a], out result); break;
                case "release":
                    var r = refs[a];
                    var old = r;
                    status = t.TryRelease(ref r, out var final);
                    refs[a] = r;
                    if (status != M1HandleStatus.Success) Assert.AreEqual(old, r, line);
                    value = final is { } dd ? dd.Base+1 : 0;
                    break;
                case "store": status = t.TryStoreOwning(refs[a],b,refs[I(5)]); break;
                case "batch": status = t.TryStoreOwning(refs[a], [new(b,refs[I(5)]),new(I(6),refs[I(7)])]); break;
                case "load": status = t.TryLoadOwning(refs[a],b,out result); break;
                case "pload": status = t.TryLoadOwningPin(pins[a],b,out result); break;
                case "pin": status = t.TryPin(refs[a],out var pin); pins.Add(pin); value = pin is null ? 0 : 1; break;
                case "unpin": status = t.TryUnpin(pins[a]); break;
                case "read": status = t.TryReadWord(refs[a],b,out value); break;
                case "write": status = t.TryWriteWord(refs[a],b,L(5)); break;
                case "pread": status = t.TryReadPin(pins[a],b,out value); break;
                case "pwrite": status = t.TryWritePin(pins[a],b,L(5)); break;
                case "relocate": status = t.TryRelocate(refs[a],b); break;
                default: throw new InvalidOperationException(f[2]);
            }
            if (f[2] is "alloc" or "numeric" or "borrow" or "retain" or "load" or "pload")
            {
                refs.Add(result);
                value = result.Word;
                if (status != M1HandleStatus.Success) Assert.AreEqual(default, result, line);
            }
            Assert.AreEqual(f[8], status.ToString(), line);
            Assert.AreEqual(L(9), value, line);
            t.ValidateInvariants();
            Assert.AreEqual(f[10], State(t,refs,pins), line);
            rows++;
        }
        Finish();
        Assert.AreEqual(3600, rows);
    }
}
