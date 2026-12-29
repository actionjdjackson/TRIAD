using System.Globalization;
using Triad.Architecture;
using Triad.TernaryVm.M1;

namespace TernaryVm.Tests;

[TestClass]
public sealed class M1StackReplayTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    private const int Top = ExpandedMemoryGeometry.LogicalWords;

    private static string State(M1MemoryKernel k,M1ContextMemory c)
    {
        int size = Top-c.StackPointer, pages = (size+W-1)/W;
        Assert.AreEqual(Top-(pages+1)*W,c.GuardBase);
        Assert.AreEqual(M1MemoryStatus.UnmappedAddress,c.TryObserve(c.GuardBase!.Value,out _));
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryRead(c.GuardBase.Value,out _));
        if (size % W != 0)
            Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryRead(c.StackPointer-1,out _));
        var resident = new List<int>();
        for (int p = 1; p <= pages; p++)
        {
            Assert.AreEqual(M1MemoryStatus.Success,c.TryObserve(Top-p*W,out var observation));
            Assert.AreEqual(M1PageKind.Stack,observation.Kind);
            Assert.AreEqual(M1DataRights.ReadWrite,observation.Rights);
            Assert.IsFalse(observation.Executable);
            if (observation.Resident) resident.Add(p);
        }
        var payload = new List<string>();
        for (int i = 0; i < size; i++)
        {
            Assert.AreEqual(M1MemoryStatus.Success,c.TryReadStack(i,out long value));
            if (value != 0) payload.Add(FormattableString.Invariant($"{i}={value}"));
        }
        bool blocker = c.TryObserve(Top-5*W,out var raw) == M1MemoryStatus.Success;
        if (blocker)
        {
            Assert.AreEqual(M1PageKind.Raw,raw.Kind);
            Assert.AreEqual(M1DataRights.ReadWrite,raw.Rights);
            Assert.IsFalse(raw.Resident);
        }
        Assert.AreEqual(2+pages+(blocker?1:0),c.MappedPages);
        Assert.AreEqual(2+resident.Count,c.ResidentPages);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryFetch(0,out long code));
        Assert.AreEqual(1L,code);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryFetch(W,out code));
        Assert.AreEqual(1L,code);
        Assert.AreEqual(0,c.StackTagCount);
        return FormattableString.Invariant($"{size}|{k.CommittedPages}|{k.ResidentPages}|{(blocker?1:0)}|{string.Join(',',resident)}|{string.Join(',',payload)}");
    }

    [TestMethod]
    public void IndependentDenseStackOracleMatchesGuardAndEveryLiveWord()
    {
        M1MemoryKernel? kernel = null;
        M1ContextMemory? context = null;
        M1PageExtent? blocker = null;
        void Finish()
        {
            if (kernel is null) return;
            kernel.Exit(1,context!);
            kernel.ValidateInvariants();
            Assert.AreEqual(0,kernel.CommittedPages);
            Assert.AreEqual(0,kernel.ResidentPages);
        }
        int rows = 0;
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory,"m1f-b2-vectors.tsv")))
        {
            string[] f = line.Split('\t');
            long L(int i) => long.Parse(f[i],CultureInfo.InvariantCulture);
            if (L(1) == 0)
            {
                Finish();
                kernel = new(6*W);
                context = M1StackLoaderTests.Load(kernel,W+1);
                blocker = null;
            }
            var k = kernel!;
            var c = context!;
            long a = L(3), b = L(4), n = L(5), result = 0;
            M1MemoryStatus status;
            switch (f[2])
            {
                case "resize": status = c.TryResizeStack(Top-a); break;
                case "map":
                    status = c.TryReserve(Top-5*W,1,M1DataRights.ReadWrite,false,out var receipt);
                    if (status == M1MemoryStatus.Success) blocker = receipt;
                    break;
                case "release":
                    status = c.TryRelease(blocker);
                    if (status == M1MemoryStatus.Success) blocker = null;
                    break;
                case "fail": k.Frames.FailAfter((int)a); status = M1MemoryStatus.Success; break;
                case "read": status = c.TryReadStack(a,out result); break;
                case "write": status = c.TryWriteStack(a,b); break;
                case "copy": status = c.TryCopyStack(a,b,n); break;
                default: throw new InvalidOperationException(f[2]);
            }
            Assert.AreEqual(f[6],status.ToString(),line);
            Assert.AreEqual(L(7),result,line);
            k.ValidateInvariants();
            Assert.AreEqual(f[8],State(k,c),line);
            rows++;
        }
        Finish();
        Assert.AreEqual(1440,rows);
    }
}
