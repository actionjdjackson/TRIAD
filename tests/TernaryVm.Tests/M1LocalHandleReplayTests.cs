using System.Globalization;
using Triad.TernaryVm.M1;

namespace TernaryVm.Tests;
/// <summary>Contains m1 local handle replay behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1LocalHandleReplayTests
{
    /// <summary>Verifies independent generated two context replay behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void IndependentGeneratedTwoContextReplay()
    {
        var descriptor = new M1ObjectDescriptor(1, 729, 6, 4);
        var references = new List<M1ReferenceWord>();
        M1LocalHandleTable[] tables = [];
        int rows = 0;
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "m1e-a-vectors.tsv")))
        {
            var f = line.Split('\t');
            // Executes a local helper step used by the surrounding test scenario.
                        int Int(int i) => int.Parse(f[i], CultureInfo.InvariantCulture);
            // Executes a local helper step used by the surrounding test scenario.
                        long Long(int i) => long.Parse(f[i], CultureInfo.InvariantCulture);
            if (Int(1) == 0)
            {
                if (tables.Length != 0)
                    foreach (var t in tables) { t.Close(); t.ValidateInvariants(); }
                references = [default];
                tables = [new(new M1Incarnation(1), 5, 3, Int(2)), new(new M1Incarnation(2), 5, 3, Int(2))];
            }
            var table = tables[Int(3)];
            int source = Int(5);
            var value = references[source];
            var original = value;
            var result = default(M1ReferenceWord);
            M1HandleStatus status;
            long observation = -1;
            bool append = true;
            switch (f[4])
            {
                case "install": status = table.TryInstall(descriptor, out result); break;
                case "borrow": status = table.TryBorrow(value, out result); break;
                case "retain": status = table.TryRetain(value, out result); break;
                case "move":
                    status = table.TryMove(ref value, out result);
                    references[source] = value;
                    break;
                case "release":
                    status = table.TryRelease(ref value, out var final);
                    if (status == M1HandleStatus.Success)
                    {
                        observation = final is null ? 0 : 1;
                        if (final is not null) Assert.AreEqual(descriptor, final.Value, line);
                    }
                    references[source] = value;
                    append = false;
                    break;
                case "inspect":
                    status = table.TryInspect(value, out var found, out var owners);
                    if (status == M1HandleStatus.Success)
                    {
                        Assert.AreEqual(descriptor, found, line);
                        observation = owners;
                    }
                    append = false;
                    break;
                case "numeric": status = M1HandleStatus.Success; result = M1ReferenceWord.Numeric(value.Word); break;
                case "duplicate": status = M1HandleStatus.Success; result = value; break;
                default: throw new InvalidOperationException(f[4]);
            }
            Assert.AreEqual(f[6], status.ToString(), line);
            if (status != M1HandleStatus.Success)
            {
                Assert.AreEqual(original, value, line);
                Assert.AreEqual(default, result, line);
            }
            Assert.AreEqual(Long(7), result.Word, line);
            Assert.AreEqual(Long(8), observation, line);
            if (append) references.Add(result);
            for (int i = 0; i < tables.Length; i++)
            {
                var t = tables[i];
                int start = 9 + 4 * i;
                Assert.AreEqual(Int(start), t.LiveCount, line);
                Assert.AreEqual(Long(start + 1), t.TotalOwners, line);
                Assert.AreEqual(Int(start + 2), t.RetiredCount, line);
                Assert.AreEqual(Int(start + 3), t.AvailableSlots, line);
                t.ValidateInvariants();
            }
            rows++;
        }
        foreach (var t in tables) { t.Close(); t.ValidateInvariants(); }
        Assert.AreEqual(2400, rows);
    }
}
