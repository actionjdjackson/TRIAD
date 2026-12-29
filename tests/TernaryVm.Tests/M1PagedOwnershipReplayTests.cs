using System.Globalization;
using Triad.Architecture;
using Triad.TernaryVm.M1;

namespace TernaryVm.Tests;

[TestClass]
public sealed class M1PagedOwnershipReplayTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    private static readonly int[] PageIds = [0,1,2,3,728,729,W*W-1];

    private sealed class View(M1ObjectDescriptor descriptor)
    {
        internal M1ObjectDescriptor Descriptor { get; } = descriptor;
        internal M1ReferenceWord Reference { get; set; }
        internal long Count { get; set; }
        internal List<M1KernelPin> Pins { get; } = [];
        internal long Child { get; set; }
        internal long[] Words { get; } = new long[2];
    }

    private static string State(M1MemoryKernel k,M1ContextMemory c,List<M1ReferenceWord> refs,List<M1KernelPin?> pins)
    {
        var t=c.Handles;
        var views=new SortedDictionary<int,View>();
        var pending=new Queue<View>();
        View At(M1ObjectDescriptor d)
        {
            if (!views.TryGetValue(d.Base,out var item))
            {
                views.Add(d.Base,item=new(d));
                pending.Enqueue(item);
            }
            Assert.AreEqual(item.Descriptor,d);
            return item;
        }
        void Visit(M1ReferenceWord r)
        {
            if (t.TryInspect(r,out var d,out long n)!=M1HandleStatus.Success) return;
            var item=At(d);
            if (item.Count!=0) Assert.AreEqual(item.Count,n);
            item.Reference=r;
            item.Count=n;
        }
        foreach (var r in refs) Visit(r);
        foreach (var pin in pins)
            if (t.TryInspectPin(pin,out var d)==M1HandleStatus.Success) At(d).Pins.Add(pin!);
        while (pending.TryDequeue(out var item))
        {
            var load=item.Count!=0 ? t.TryLoadOwning(item.Reference,0,out var child) :
                t.TryLoadOwningPin(item.Pins[0],0,out child);
            Assert.AreEqual(M1HandleStatus.Success,load);
            Assert.IsNull(child.Owner);
            item.Child=child.Word;
            if (child!=default) Visit(child);
            for (int offset=1;offset<=2;offset++)
            {
                var read=item.Count!=0 ? t.TryReadWord(item.Reference,offset,out long word) :
                    t.TryReadPin(item.Pins[0],offset,out word);
                Assert.AreEqual(M1HandleStatus.Success,read);
                item.Words[offset-1]=word;
            }
        }
        Assert.HasCount(t.BackingCount,views);
        var pages=new List<string>();
        foreach (int p in PageIds)
        {
            var status=c.TryObserve(p*W,out var page);
            if (status==M1MemoryStatus.UnmappedAddress) continue;
            Assert.AreEqual(M1MemoryStatus.Success,status);
            Assert.AreEqual(M1PageKind.Managed,page.Kind);
            Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryRead(p*W,out _));
            pages.Add(FormattableString.Invariant($"{p}:{(page.Resident?1:0)}"));
        }
        Assert.HasCount(c.MappedPages,pages);
        string ledger=FormattableString.Invariant($"{k.CommittedPages},{k.ResidentPages},{c.RegionCount},{t.LiveCount},{t.TotalOwners},{t.BackingCount},{t.BackingWords},{t.PinCount},{t.ReclaimedCount},{t.NonzeroWords},{t.OwningEdgeCount}");
        return ledger+"|"+string.Join(',',pages)+"|"+string.Join(';',views.Values.Select(item =>
            FormattableString.Invariant($"{item.Descriptor.Base}:{item.Reference.Word}:{item.Count}:{item.Pins.Count}:{item.Child}:{item.Words[0]}:{item.Words[1]}")));
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void IndependentGraphAndPageOracleMatchesAllTransactions(bool modeled, bool profile)
    {
        M1MemoryKernel? kernel=null;
        M1ContextMemory? context=null;
        List<M1ReferenceWord> refs=[];
        List<M1KernelPin?> pins=[];
        void Finish()
        {
            if (kernel is null) return;
            kernel.Exit(1,context!);
            kernel.ValidateInvariants();
            Assert.AreEqual(0,kernel.CommittedPages);
            Assert.AreEqual(0,kernel.ResidentPages);
            Assert.AreEqual(0,context!.Handles.BackingCount);
            if (modeled)
            {
                var usage = context.HandleMap!.Store.Usage;
                Assert.AreEqual(0L, usage.ActiveWords);
                Assert.AreEqual(0L, usage.AllocatedBlockWords);
                Assert.AreEqual(profile, usage.Reads.HasValue);
            }
            else Assert.IsNull(context.HandleMap);
        }
        int rows=0;
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory,"m1f-b1-vectors.tsv")))
        {
            var f=line.Split('\t');
            int I(int i)=>int.Parse(f[i],CultureInfo.InvariantCulture);
            long L(int i)=>long.Parse(f[i],CultureInfo.InvariantCulture);
            if (I(1)==0)
            {
                Finish();
                kernel=new M1MemoryKernel(4*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
                context=kernel.Create(1);
                refs=[default];
                pins=[null];
            }
            var k=kernel!;
            var t=context!.Handles;
            int a=I(3), b=I(4);
            var result=default(M1ReferenceWord);
            long value=0;
            M1HandleStatus status;
            switch (f[2])
            {
                case "alloc": status=t.TryInstall(new(1,a,3,3),[0],out result); break;
                case "fail": k.Frames.FailAfter(a); status=M1HandleStatus.Success; break;
                case "borrow": status=t.TryBorrow(refs[a],out result); break;
                case "retain": status=t.TryRetain(refs[a],out result); break;
                case "release":
                    var r=refs[a]; var old=r;
                    status=t.TryRelease(ref r,out _);
                    if (status!=M1HandleStatus.Success) Assert.AreEqual(old,r,line);
                    refs[a]=r;
                    break;
                case "pin": status=t.TryPin(refs[a],out var pin); pins.Add(pin); value=pin is null?0:1; break;
                case "unpin": status=t.TryUnpin(pins[a]); break;
                case "store": status=t.TryStoreOwning(refs[a],0,refs[b]); break;
                case "load": status=t.TryLoadOwning(refs[a],b,out result); break;
                case "pload": status=t.TryLoadOwningPin(pins[a],b,out result); break;
                case "read": status=t.TryReadWord(refs[a],b,out value); break;
                case "write": status=t.TryWriteWord(refs[a],b,L(5)); break;
                case "pread": status=t.TryReadPin(pins[a],b,out value); break;
                case "pwrite": status=t.TryWritePin(pins[a],b,L(5)); break;
                case "move": status=t.TryRelocate(refs[a],b); break;
                default: throw new InvalidOperationException(f[2]);
            }
            if (f[2] is "alloc" or "borrow" or "retain" or "load" or "pload")
            {
                refs.Add(result);
                value=result.Word;
                if (status!=M1HandleStatus.Success) Assert.AreEqual(default,result,line);
            }
            Assert.AreEqual(f[6],status.ToString(),line);
            Assert.AreEqual(L(7),value,line);
            k.ValidateInvariants();
            Assert.AreEqual(f[8],State(k,context,refs,pins),line);
            rows++;
        }
        Finish();
        Assert.AreEqual(1760,rows);
    }
}
