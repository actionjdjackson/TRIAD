using System.Globalization;
using Triad.Architecture;
using Triad.TernaryVm.M1;
using static Triad.TernaryVm.M1.M1MetadataCodec;

namespace TernaryVm.Tests;
/// <summary>Contains m1 metadata behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1MetadataTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    private const int N = ExpandedMemoryGeometry.LogicalWords;
    private const long Max = M1LocalHandle.MaximumWord;
    /// <summary>Verifies independent digit vectors match both directions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IndependentDigitVectorsMatchBothDirections()
    {
        int pages = 0, objects = 0;
        var path = Path.Combine(AppContext.BaseDirectory,"m1j-a-vectors.tsv");
        foreach (var line in File.ReadLines(path))
        {
            var row = line.Split('\t');
            var v = row.Skip(1).Select(s => long.Parse(s,CultureInfo.InvariantCulture)).ToArray();
            if (row[0] == "P")
            {
                var entry = new M1PageEntry(v[0],(int)v[1],(int)v[2],(M1PageKind)v[3],(M1DataRights)v[4]);
                var words = new long[2];
                Assert.IsTrue(TryPackPage(entry,words));
                CollectionAssert.AreEqual(v[5..],words);
                Assert.IsTrue(TryUnpackPage(v.AsSpan(5),out var decoded));
                Assert.AreEqual(entry,decoded);
                pages++;
            }
            else
            {
                Assert.AreEqual("O",row[0]);
                var descriptor = new M1ObjectDescriptor((int)v[0],(int)v[1],(int)v[2],(int)v[3]);
                var words = new long[3];
                Assert.IsTrue(TryPackObject(descriptor,words));
                CollectionAssert.AreEqual(v[4..],words);
                Assert.IsTrue(TryUnpackObject(v.AsSpan(4),out var decoded));
                Assert.AreEqual(descriptor,decoded);
                objects++;
            }
        }
        Assert.AreEqual((73,192),(pages,objects));
    }
    /// <summary>Verifies malformed page fields cannot mint entries behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MalformedPageFieldsCannotMintEntries()
    {
        var page = new M1PageEntry(1,0,0,M1PageKind.Raw,M1DataRights.ReadOnly);
        long[] words = [11,12];
        foreach (var invalid in new[] { page with { BackingId = 0 }, page with { BackingId = Max+1 },
            page with { StartPage = W*W }, page with { StartPage = -1 }, page with { ManagedUsers = 1 },
            page with { Kind = M1PageKind.Managed, ManagedUsers = W+1, Rights = M1DataRights.ReadWrite },
            page with { Kind = M1PageKind.Code, StartPage = 1 }, page with { Kind = M1PageKind.Stack },
            page with { Kind = M1PageKind.Shared, Rights = M1DataRights.None },
            page with { Kind = (M1PageKind)5 }, page with { Rights = (M1DataRights)2 } })
            Assert.IsFalse(TryPackPage(invalid,words));
        CollectionAssert.AreEqual(new long[]{11,12},words);
        const long marker = 31_381_059_609L; // 3^22
        foreach (long[] raw in new long[][] { [], [0,0], [1,0], [1,2*marker], [1,Max+1], [0,marker],
            [1,marker+W*W], [1,marker-marker/27], [1,marker+marker/9+730L*W*W] })
        {
            Assert.IsFalse(TryUnpackPage(raw,out var entry));
            Assert.AreEqual(default(M1PageEntry),entry);
        }
    }
    /// <summary>Verifies rejects invalid descriptors and noncanonical full length behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RejectsInvalidDescriptorsAndNoncanonicalFullLength()
    {
        long[] words = [10,11,12];
        foreach (var invalid in new M1ObjectDescriptor[] { new(0,0,1,1), new(1,-1,1,0),
            new(1,N-1,2,0), new(1,0,0,0), new(1,0,1,-1), new(1,0,1,2), new(1,int.MaxValue,1,1) })
            Assert.IsFalse(TryPackObject(invalid,words));
        CollectionAssert.AreEqual(new long[]{10,11,12},words);
        foreach (long[] raw in new long[][] { [], [1,2], [0,0,0], [N,0,0], [N,0,18L*N],
            [N,-1,18L*N+1], [N,0,9L*N+2], [0,0,9L*N], [N,0,6L*N], [N,0,27L*N],
            [long.MinValue,0,9L*N], [N,Max+1,9L*N] })
            Assert.IsFalse(TryUnpackObject(raw,out _));
    }
    /// <summary>Verifies sparse typed records cross blocks and read from stored words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SparseTypedRecordsCrossBlocksAndReadFromStoredWords()
    {
        var store = new M1MetadataStore(Max,true);
        var obj = new M1ObjectDescriptor(int.MaxValue,0,N,N);
        var page = new M1PageEntry(Max,W*W-1,W,M1PageKind.Managed,M1DataRights.ReadWrite);
        Assert.IsTrue(store.TryWriteObject(W-1,obj));
        Assert.IsTrue(store.TryWritePage(Max-2,page));
        Assert.IsTrue(store.TryReadPage(Max-2,out var p));
        Assert.AreEqual(page,p);
        Assert.IsTrue(store.TryReadObject(W-1,out var d));
        Assert.AreEqual(obj,d);
        Assert.AreEqual(new M1MetadataUsage(Max,5,5,3*W,3*W,5,5),store.Usage);
        Assert.IsTrue(store.TryWrite(W+1,[0]));
        Assert.IsFalse(store.TryReadObject(W-1,out _));
        Assert.IsTrue(store.TryClear(W-1,3));
        Assert.AreEqual((2L,(long)W),(store.Usage.ActiveWords,store.Usage.AllocatedBlockWords));
        Assert.IsTrue(store.TryClear(Max-2,2));
        Assert.AreEqual(new M1MetadataUsage(Max,0,5,0,3*W,8,11),store.Usage);
    }
    /// <summary>Verifies rejected spans preserve words counters and read destination behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RejectedSpansPreserveWordsCountersAndReadDestination()
    {
        var s = new M1MetadataStore(W+1,true);
        Assert.IsTrue(s.TryWrite(W-1,[Max,-Max]));
        var before = s.Usage;
        long[] destination = [9,8];
        foreach (long address in new long[]{long.MinValue,-1,W,long.MaxValue})
        {
            Assert.IsFalse(s.TryWrite(address,[1,2]));
            Assert.IsFalse(s.TryRead(address,destination));
            Assert.IsFalse(s.TryClear(address,2));
        }
        Assert.IsFalse(s.TryWrite(W-1,[0,-Max-1]));
        Assert.IsFalse(s.TryWrite(W-1,[0,Max+1]));
        Assert.IsFalse(s.TryWrite(0,[]));
        Assert.IsFalse(s.TryClear(0,-1));
        Assert.IsFalse(s.TryWriteObject(0,new(1,0,1,2)));
        Assert.AreEqual(before,s.Usage);
        CollectionAssert.AreEqual(new long[]{9,8},destination);
        Assert.IsTrue(s.TryRead(W-1,destination));
        CollectionAssert.AreEqual(new long[]{Max,-Max},destination);
    }
    /// <summary>Verifies profiled and unprofiled stores match dense reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ProfiledAndUnprofiledStoresMatchDenseReference()
    {
        const int size = 4*W+17;
        var dense = new long?[size];
        var on = new M1MetadataStore(size,true);
        var off = new M1MetadataStore(size,false);
        var random = new Random(20261228);
        long reads=0, writes=0, peak=0, peakBlocks=0;
        for (int i=0;i<2000;i++)
        {
            int start = random.Next(size), count = random.Next(1,Math.Min(50,size-start)+1);
            switch (random.Next(3))
            {
                case 0:
                    long[] words = Enumerable.Range(0,count).Select(_ => (long)random.Next(-1,2)).ToArray();
                    Assert.IsTrue(on.TryWrite(start,words));
                    Assert.IsTrue(off.TryWrite(start,words));
                    for (int j=0;j<count;j++) dense[start+j]=words[j];
                    writes+=count;
                    break;
                case 1:
                    Assert.IsTrue(on.TryClear(start,count));
                    Assert.IsTrue(off.TryClear(start,count));
                    Array.Clear(dense,start,count);
                    writes+=count;
                    break;
                default:
                    var expected = dense[start..(start+count)].Select(n => n ?? 0).ToArray();
                    foreach (var store in new[]{on,off})
                    {
                        var actual = new long[count];
                        Assert.IsTrue(store.TryRead(start,actual));
                        CollectionAssert.AreEqual(expected,actual);
                    }
                    reads+=count;
                    break;
            }
            long active = dense.Count(n => n.HasValue);
            long blocks = W*dense.Chunk(W).Count(chunk => chunk.Any(n => n.HasValue));
            peak = Math.Max(peak,active);
            peakBlocks = Math.Max(peakBlocks,blocks);
            Assert.AreEqual(new M1MetadataUsage(size,active,peak,blocks,peakBlocks,reads,writes),on.Usage);
            Assert.AreEqual(on.Usage with { Reads=null, Writes=null },off.Usage);
        }
    }
    /// <summary>Verifies seeded object round trips cover all type limbs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SeededObjectRoundTripsCoverAllTypeLimbs()
    {
        var random = new Random(270018);
        long[] words = new long[3];
        for (int i=0;i<20000;i++)
        {
            int start = random.Next(N), extent = random.Next(1,N-start+1);
            var d = new M1ObjectDescriptor(random.Next(1,int.MaxValue),start,extent,random.Next(extent+1));
            Assert.IsTrue(TryPackObject(d,words));
            Assert.IsTrue(TryUnpackObject(words,out var decoded));
            Assert.AreEqual(d,decoded);
        }
    }
}
