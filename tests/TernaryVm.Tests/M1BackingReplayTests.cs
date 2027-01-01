using System.Globalization;
using Triad.TernaryVm.M1;

namespace TernaryVm.Tests;
/// <summary>Contains m1 backing replay behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1BackingReplayTests
{
    /// <summary>Contains observation behavior and validates the documented test or verification contract.</summary>
    /// <param name="descriptor">The descriptor the scenario value supplied by this test or contract helper.</param>
        private sealed class Observation(M1ObjectDescriptor descriptor)
    {
        /// <summary>Gets or sets the descriptor value used by the surrounding test scenario.</summary>
                internal M1ObjectDescriptor Descriptor { get; } = descriptor;
        /// <summary>Gets or sets the owners value used by the surrounding test scenario.</summary>
                internal long Owners { get; set; }
        /// <summary>Gets or sets the reference value used by the surrounding test scenario.</summary>
                internal M1ReferenceWord Reference { get; set; }
        /// <summary>Gets or sets the pins value used by the surrounding test scenario.</summary>
                internal List<M1KernelPin> Pins { get; } = [];
    }
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="table">The table the scenario value supplied by this test or contract helper.</param>
    /// <param name="refs">The refs the scenario value supplied by this test or contract helper.</param>
    /// <param name="pins">The pins the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // Inspect every reachable extent and every cell through protected user
    // references or kernel pins, never through an unsafe diagnostic read.
    private static string State(M1LocalHandleTable table, List<M1ReferenceWord> refs, List<M1KernelPin?> pins)
    {
        var observed = new SortedDictionary<int, Observation>();
        // Executes a local helper step used by the surrounding test scenario.
                Observation At(M1ObjectDescriptor descriptor)
        {
            if (!observed.TryGetValue(descriptor.Base, out var entry))
                observed.Add(descriptor.Base, entry = new(descriptor));
            Assert.AreEqual(entry.Descriptor, descriptor);
            return entry;
        }

        foreach (var r in refs)
            if (table.TryInspect(r, out var d, out var owners) == M1HandleStatus.Success)
            {
                var entry = At(d);
                if (entry.Owners != 0) Assert.AreEqual(entry.Owners, owners);
                entry.Owners = owners;
                entry.Reference = r;
            }
        foreach (var pin in pins)
            if (table.TryInspectPin(pin, out var d) == M1HandleStatus.Success)
                At(d).Pins.Add(pin!);

        Assert.HasCount(table.BackingCount, observed);
        var items = new List<string>();
        foreach (var entry in observed.Values)
        {
            var d = entry.Descriptor;
            var values = new List<string>();
            for (int i = 0; i < d.ExtentWords; i++)
            {
                var status = entry.Owners > 0
                    ? table.TryReadWord(entry.Reference, i, out var word)
                    : table.TryReadPin(entry.Pins[0], i, out word);
                Assert.AreEqual(M1HandleStatus.Success, status);
                values.Add(word.ToString(CultureInfo.InvariantCulture));
            }
            items.Add(FormattableString.Invariant($"{d.Base}:{d.ExtentWords}:{entry.Owners}:{entry.Pins.Count}:{string.Join(',', values)}"));
        }
        string ledger = FormattableString.Invariant($"{table.LiveCount},{table.TotalOwners},{table.RetiredCount},{table.AvailableSlots},{table.BackingCount},{table.BackingWords},{table.PinCount},{table.NonzeroWords},{table.ReclaimedCount}");
        return ledger + "|" + string.Join(';', items);
    }
    /// <summary>Verifies independent dense memory trace checks every backing and pin after each operation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IndependentDenseMemoryTraceChecksEveryBackingAndPinAfterEachOperation()
    {
        M1LocalHandleTable[] tables = [];
        List<M1ReferenceWord> refs = [];
        List<M1KernelPin?> pins = [];
        int rows = 0;
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "m1e-b-vectors.tsv")))
        {
            var f = line.Split('\t');
            // Executes a local helper step used by the surrounding test scenario.
                        int I(int i) => int.Parse(f[i], CultureInfo.InvariantCulture);
            // Executes a local helper step used by the surrounding test scenario.
                        long L(int i) => long.Parse(f[i], CultureInfo.InvariantCulture);
            if (I(1) == 0)
            {
                foreach (var old in tables)
                {
                    old.Close();
                    old.ValidateInvariants();
                    Assert.AreEqual(0, old.BackingCount);
                    Assert.AreEqual(0, old.PinCount);
                }
                tables = [new(new M1Incarnation(1), 4, 3, I(2), 24, 3),
                          new(new M1Incarnation(2), 4, 3, I(2), 24, 3)];
                refs = [default];
                pins = [null];
            }
            var table = tables[I(3)];
            int ri = I(5), pi = I(6), arg = I(7);
            var reference = refs[ri];
            var original = reference;
            var pin = pins[pi];
            var result = default(M1ReferenceWord);
            M1KernelPin? newPin = null;
            long observed = 0;
            M1HandleStatus status;
            switch (f[4])
            {
                case "alloc": status = table.TryInstall(new(1, arg, I(8), I(8)), out result); break;
                case "numeric": status = M1HandleStatus.Success; result = M1ReferenceWord.Numeric(reference.Word); break;
                case "borrow": status = table.TryBorrow(reference, out result); break;
                case "retain": status = table.TryRetain(reference, out result); break;
                case "release":
                    status = table.TryRelease(ref reference, out var final);
                    observed = final is { } d ? d.Base + 1 : 0;
                    refs[ri] = reference;
                    break;
                case "pin": status = table.TryPin(reference, out newPin); pins.Add(newPin); observed = newPin is null ? 0 : 1; break;
                case "unpin": status = table.TryUnpin(pin); break;
                case "read": status = table.TryReadWord(reference, arg, out observed); break;
                case "write": status = table.TryWriteWord(reference, arg, L(9)); break;
                case "pread": status = table.TryReadPin(pin, arg, out observed); break;
                case "pwrite": status = table.TryWritePin(pin, arg, L(9)); break;
                case "relocate": status = table.TryRelocate(reference, arg); break;
                default: throw new InvalidOperationException(f[4]);
            }
            if (f[4] is "alloc" or "numeric" or "borrow" or "retain")
            {
                refs.Add(result);
                observed = result.Word;
            }
            Assert.AreEqual(f[10], status.ToString(), line);
            Assert.AreEqual(L(11), observed, line);
            if (status != M1HandleStatus.Success)
            {
                Assert.AreEqual(original, reference, line);
                Assert.AreEqual(default, result, line);
                Assert.IsNull(newPin, line);
            }
            for (int i = 0; i < tables.Length; i++)
            {
                tables[i].ValidateInvariants();
                Assert.AreEqual(f[12+i], State(tables[i], refs, pins), line);
            }
            rows++;
        }
        foreach (var table in tables)
        {
            table.Close();
            table.ValidateInvariants();
            Assert.AreEqual(0, table.BackingCount);
            Assert.AreEqual(0, table.PinCount);
        }
        Assert.AreEqual(2400, rows);
    }
}
