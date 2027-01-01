using System.Globalization;
using Triad.TernaryVm.M1;
using Triad.Architecture;

namespace TernaryVm.Tests;
/// <summary>Contains m1 context memory replay behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1ContextMemoryReplayTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    private static readonly int[] Pages = [0,1,2,728,729,730,W*W-1];
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="contexts">The contexts the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static string State(M1MemoryKernel k, M1ContextMemory[] contexts)
    {
        var parts = new List<string> { FormattableString.Invariant($"{k.CommittedPages},{k.ResidentPages}") };
        foreach (var ctx in contexts)
        {
            parts.Add(FormattableString.Invariant($"{ctx.MappedPages},{ctx.ResidentPages},{ctx.RegionCount},{ctx.ExtentCount}"));
            var entries = new List<string>();
            foreach (int p in Pages)
            {
                var status = ctx.TryObserve(p*W,out var observed);
                if (status == M1MemoryStatus.UnmappedAddress) continue;
                Assert.AreEqual(M1MemoryStatus.Success,status);
                Assert.IsFalse(observed.Executable);
                var payload = new List<string>();
                if (observed.Kind == M1PageKind.Raw && observed.Rights != M1DataRights.None)
                {
                    for (int i = 0; i < W; i++)
                    {
                        Assert.AreEqual(M1MemoryStatus.Success,ctx.TryRead(p*W+i,out var value));
                        if (value != 0) payload.Add(FormattableString.Invariant($"{i}={value}"));
                    }
                }
                else
                {
                    Assert.IsFalse(observed.Resident);
                    Assert.AreEqual(M1MemoryStatus.AccessDenied,ctx.TryRead(p*W,out _));
                }
                entries.Add(FormattableString.Invariant($"{p}:{(int)observed.Rights}:{(observed.Kind == M1PageKind.Managed ? 1 : 0)}:{(observed.Resident ? 1 : 0)}:{string.Join(',',payload)}"));
            }
            Assert.HasCount(ctx.MappedPages,entries);
            parts.Add(string.Join(';',entries));
        }
        return string.Join('|',parts);
    }
    /// <summary>Verifies independent flat page oracle matches all private contexts and payloads behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IndependentFlatPageOracleMatchesAllPrivateContextsAndPayloads()
    {
        M1MemoryKernel? kernel = null;
        M1ContextMemory[] contexts = [];
        List<M1PageExtent?> receipts = [];
        // Executes a local helper step used by the surrounding test scenario.
                void Finish()
        {
            if (kernel is null) return;
            kernel.Exit(1,contexts[0]);
            kernel.Exit(2,contexts[1]);
            kernel.ValidateInvariants();
            Assert.AreEqual(0,kernel.CommittedPages);
            Assert.AreEqual(0,kernel.ResidentPages);
        }
        int rows = 0;
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory,"m1f-vectors.tsv")))
        {
            var f = line.Split('\t');
            // Executes a local helper step used by the surrounding test scenario.
                        int I(int i) => int.Parse(f[i],CultureInfo.InvariantCulture);
            // Executes a local helper step used by the surrounding test scenario.
                        long L(int i) => long.Parse(f[i],CultureInfo.InvariantCulture);
            if (I(1)==0)
            {
                Finish();
                kernel = new(6*W);
                contexts = [kernel.Create(1),kernel.Create(2)];
                receipts = [null];
            }
            var k = kernel!;
            var ctx = contexts[I(2)];
            long a = L(4), b = L(5), result = 0;
            M1MemoryStatus status;
            switch (f[3])
            {
                case "map":
                    status = ctx.TryReserve(a,b,(M1DataRights)I(6),I(7)!=0,out var extent);
                    receipts.Add(extent);
                    result = extent is null ? 0 : 1;
                    break;
                case "release": status = ctx.TryRelease(receipts[I(4)]); break;
                case "read": status = ctx.TryRead(a,out result); break;
                case "write": status = ctx.TryWrite(a,b); break;
                case "copy": status = ctx.TryCopy(a,b,L(6)); break;
                case "fail": k.Frames.FailAfter(I(4)); status = M1MemoryStatus.Success; break;
                default: throw new InvalidOperationException(f[3]);
            }
            Assert.AreEqual(f[8],status.ToString(),line);
            Assert.AreEqual(L(9),result,line);
            k.ValidateInvariants();
            Assert.AreEqual(f[10],State(k,contexts),line);
            rows++;
        }
        Finish();
        Assert.AreEqual(1600,rows);
    }
}
