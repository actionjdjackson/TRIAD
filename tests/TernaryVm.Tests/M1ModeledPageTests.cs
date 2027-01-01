using Triad.Architecture;
using Triad.TernaryVm.M1;
using static TernaryVm.Tests.M1FloatExecutionTests;
using static Triad.TernaryVm.TernaryVmOpcode;
using static Triad.TernaryVm.M1.M1MemoryStatus;
using static Triad.TernaryVm.M1.M1DataRights;

namespace TernaryVm.Tests;
/// <summary>Contains m1 modeled page behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1ModeledPageTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    private const int Boundary = W*W;
    /// <summary>Verifies ok behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="s">The s the scenario value supplied by this test or contract helper.</param>
        private static void Ok(M1MemoryStatus s) => Assert.AreEqual(Success,s);
    /// <summary>Verifies handle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="s">The s the scenario value supplied by this test or contract helper.</param>
        private static void Handle(M1HandleStatus s) => Assert.AreEqual(M1HandleStatus.Success,s);
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="at">The at the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
        private static void Read(M1ContextMemory c,int at,long expected)
    {
        Ok(c.TryRead(at,out long actual));
        Assert.AreEqual(expected,actual);
    }
    /// <summary>Verifies backing encoding and region occupancy cover full range behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BackingEncodingAndRegionOccupancyCoverFullRange()
    {
        long[] words = new long[2];
        foreach (long count in new[]{1L,847288609442L,847288609443L,M1BackingState.Limit})
        foreach (int frame in new[]{0,1,ExpandedMemoryGeometry.LogicalPages})
        {
            var state = new M1BackingState(frame,count);
            state.Encode(words);
            Assert.IsTrue(words.All(x => x >= -M1LocalHandle.MaximumWord && x <= M1LocalHandle.MaximumWord));
            Assert.AreEqual(state,M1BackingState.Decode(words));
        }
        Assert.ThrowsExactly<InvalidOperationException>(() => M1BackingState.Decode([0,0]));
        Assert.ThrowsExactly<InvalidOperationException>(() => M1BackingState.Decode([0,847288609443]));
        Assert.ThrowsExactly<InvalidOperationException>(() => M1BackingState.Decode([long.MaxValue,0]));
        var k = new M1MemoryKernel(W*W,M1PageMode.Modeled);
        var c = k.Create(1);
        Ok(c.TryReserve(ExpandedMemoryGeometry.LogicalWords-Boundary,W,ReadWrite,false,out var extent));
        Assert.AreEqual(W,c.Map!.Region(W-1));
        Read(c,ExpandedMemoryGeometry.LogicalWords-1,0);
        k.ValidateInvariants();
        Ok(c.TryRelease(extent));
        Assert.AreEqual(0L,c.Map.Store.Usage.ActiveWords);
        Assert.AreEqual(0L,k.Backings!.Store.Usage.ActiveWords);
        k.ValidateInvariants();
    }
    /// <summary>Verifies translation reads protected words and fails closed on damage behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TranslationReadsProtectedWordsAndFailsClosedOnDamage()
    {
        var k = new M1MemoryKernel(2*W,M1PageMode.Modeled,true);
        var c = k.Create(1);
        Ok(c.TryReserve(0,1,ReadWrite,false,out _));
        var store = c.Map!.Store;
        var backing = k.Backings!.Store;
        var before = (store.Usage.Reads,backing.Usage.Reads);
        Read(c,0,0);
        Assert.AreEqual((before.Item1+3,before.Item2+2),(store.Usage.Reads,backing.Usage.Reads));
        Assert.IsTrue(store.TryWrite(0,[W+1]));
        Assert.ThrowsExactly<InvalidOperationException>(() => c.TryRead(0,out _));
        Assert.IsTrue(store.TryWrite(0,[1]));
        Assert.IsTrue(store.TryReadPage(W,out var page));
        Assert.IsTrue(store.TryWritePage(W,page with { Rights = ReadOnly }));
        Assert.ThrowsExactly<InvalidOperationException>(() => c.TryWrite(0,1));
        Assert.IsTrue(store.TryWritePage(W,page));
        Assert.IsTrue(backing.TryWrite(1,[0]));
        Assert.ThrowsExactly<InvalidOperationException>(() => c.TryRead(0,out _));
        Assert.AreEqual(0,k.ResidentPages);
    }
    /// <summary>Verifies cross region copy failure and shared exit orders behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CrossRegionCopyFailureAndSharedExitOrders()
    {
        foreach (bool writerFirst in new[]{true,false})
        {
            var k = new M1MemoryKernel(3*W,M1PageMode.Modeled,true);
            var a = k.Create(1);
            var b = k.Create(2);
            Ok(a.TryCreateShared(Boundary-W,2,ReadWrite,out var owner));
            Ok(a.TryGrantShared(owner,b,0,ReadWrite,out _,out _));
            Ok(b.TryReserve(2*W,1,ReadWrite,false,out _));
            Ok(b.TryWrite(2*W,18));
            Ok(b.TryWrite(2*W+1,19));
            Assert.AreEqual((2,1,3,1),(a.RegionCount,b.RegionCount,k.CommittedPages,k.ResidentPages));
            var backing = k.Backings!;
            Assert.AreEqual(2L,backing.Read(1).Mappings);
            k.Frames.FailAfter(1);
            Assert.AreEqual(MemoryLimitExceeded,b.TryCopy(2*W,W-1,2));
            Read(a,Boundary-1,0);
            Read(a,Boundary,0);
            Assert.AreEqual(1,k.ResidentPages);
            k.ValidateInvariants();
            Ok(b.TryCopy(2*W,W-1,2));
            Read(a,Boundary-1,18);
            Read(a,Boundary,19);
            k.Exit(writerFirst ? 1 : 2,writerFirst ? a : b);
            Assert.AreEqual(1L,backing.Read(1).Mappings);
            Read(writerFirst ? b : a,writerFirst ? W : Boundary,19);
            k.ValidateInvariants();
            k.Exit(writerFirst ? 2 : 1,writerFirst ? b : a);
            Assert.AreEqual((0,0,0L),(k.ResidentPages,k.CommittedPages,backing.Store.Usage.ActiveWords));
            Assert.AreEqual(0L,a.Map!.Store.Usage.ActiveWords+b.Map!.Store.Usage.ActiveWords);
            k.ValidateInvariants();
        }
    }
    /// <summary>Verifies managed holds relocation and stack are live in protected words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ManagedHoldsRelocationAndStackAreLiveInProtectedWords()
    {
        var k = new M1MemoryKernel(8*W,M1PageMode.Modeled,true);
        var c = M1StackLoaderTests.Load(k);
        var t = c.Handles;
        Handle(t.TryInstall(new(27,W,2,2),out var a));
        Handle(t.TryInstall(new(27,W+2,2,2),out var b));
        Assert.AreEqual(2,c.Map!.Lookup(1)!.Value.ManagedUsers);
        Handle(t.TryWriteWord(a,1,-7));
        Handle(t.TryRelocate(a,Boundary-1));
        Assert.AreEqual(1,c.Map.Lookup(1)!.Value.ManagedUsers);
        Handle(t.TryReadWord(a,1,out var value));
        Assert.AreEqual(-7L,value);
        Assert.AreEqual(AccessDenied,c.TryRead(Boundary,out _));
        Ok(c.TryResizeStack(ExpandedMemoryGeometry.LogicalWords-W-1));
        Ok(c.TryWriteStack(0,42));
        k.ValidateInvariants();
        Ok(c.TryResizeStack(ExpandedMemoryGeometry.LogicalWords));
        Handle(t.TryRelease(ref b,out _));
        Handle(t.TryRelease(ref a,out _));
        Assert.AreEqual(3L,c.Map.Store.Usage.ActiveWords);
        k.ValidateInvariants();
        k.Exit(1,c);
        k.ValidateInvariants();
    }
    /// <summary>Verifies vector guest agrees across modes and profiling behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void VectorGuestAgreesAcrossModesAndProfiling()
    {
        const int n = 8192, first = Boundary-W, count = (3*n+W-1)/W;
        string image = Image([
            Encode(LoadImmediate,1,imm:first), Encode(LoadImmediate,2,imm:first+n),
            Encode(LoadImmediate,3,imm:first+2*n), Encode(LoadImmediate,4,imm:n),
            Encode(Load,5,1), Encode(Load,6,2), Encode(Add,7,5,6), Encode(Store,7,3),
            Encode(Add,0,0,7), Encode(AddImmediate,1,1,imm:1), Encode(AddImmediate,2,2,imm:1),
            Encode(AddImmediate,3,3,imm:1), Encode(AddImmediate,4,4,imm:-1),
            Encode(BranchPositive,a:4,imm:-10), Encode(Halt)
        ]);
        M1RegisterObservation[]? baseline = null;
        foreach (var mode in new[]{M1PageMode.Host,M1PageMode.Modeled})
        foreach (bool profile in new[]{false,true})
        {
            var k = new M1MemoryKernel((count+1)*W,mode,profile);
            Ok(k.TryLoad(1,image,out var c));
            Assert.IsNotNull(c);
            Ok(c.TryReserve(first,count,ReadWrite,false,out _));
            for (int i=0;i<n;i++)
            {
                Ok(c.TryWrite(first+i,i));
                Ok(c.TryWrite(first+n+i,n-1-i));
            }
            var cpu = k.Processor;
            Assert.AreEqual(M1ExecutionStatus.Success,cpu.TryRegister(c,M1ProcessorMode.User,1,100000));
            Assert.AreEqual(M1ExecutionStatus.Success,cpu.TrySchedule(c));
            var before = c.Map?.Store.Usage;
            var global = k.Backings?.Store.Usage;
            var walks = c.Map?.Walks;
            Assert.AreEqual(M1ExecutionStatus.Success,cpu.TryRun());
            var result = M1ProcessorTests.Observe(cpu,c);
            Assert.AreEqual(67_100_672L,result.Registers[0].Word);
            Assert.AreEqual(10L*n+5,result.Steps);
            baseline ??= result.Registers.ToArray();
            CollectionAssert.AreEqual(baseline,result.Registers.ToArray());
            Assert.AreEqual((count+1,count+1),(k.CommittedPages,k.ResidentPages));
            if (mode == M1PageMode.Modeled && profile)
            {
                var map = c.Map!;
                var usage = map.Store.Usage;
                var back = k.Backings!.Store.Usage;
                Console.WriteLine($"walks={map.Walks-walks} mapReads={usage.Reads-before!.Value.Reads} mapWrites={usage.Writes-before.Value.Writes} backingReads={back.Reads-global!.Value.Reads} backingWrites={back.Writes-global.Value.Writes} mapPeak={usage.PeakActiveWords} backingPeak={back.PeakActiveWords}");
                // Each taken branch checks its target. Each store checks the
                // frame before writing. First writes also publish a record.
                const long expectedWalks = 10L*n+5 + (n-1) + 3L*n;
                const long firstWrites = count - (2*n+W-1)/W;
                Assert.AreEqual(expectedWalks,map.Walks-walks);
                Assert.AreEqual(3*expectedWalks,usage.Reads-before.Value.Reads);
                Assert.AreEqual(2*(expectedWalks+n+firstWrites),back.Reads-global.Value.Reads);
                Assert.AreEqual(2*firstWrites,back.Writes-global.Value.Writes);
                Assert.AreEqual(0L,usage.Writes-before.Value.Writes);
                Assert.AreEqual(2L*(count+1)+2,usage.PeakActiveWords);
                Assert.AreEqual(2L*(count+1),back.PeakActiveWords);
            }
            else Assert.IsNull(c.Map?.Store.Usage.Reads);
            for (int i=0;i<n;i++) Read(c,first+2*n+i,n-1);
            k.ValidateInvariants();
            k.Exit(1,c);
            k.ValidateInvariants();
        }
    }
    /// <summary>Verifies seeded page trace matches host and independent values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SeededPageTraceMatchesHostAndIndependentValues()
    {
        var kernels = new[]{new M1MemoryKernel(16*W,M1PageMode.Host),
            new M1MemoryKernel(16*W,M1PageMode.Modeled,false),
            new M1MemoryKernel(16*W,M1PageMode.Modeled,true)};
        var contexts = kernels.Select(k => k.Create(1)).ToArray();
        var receipts = new M1PageExtent?[3,16];
        var values = new long[16];
        var live = new bool[16];
        var resident = new bool[16];
        var random = new Random(20261228);
        for (int i=0;i<2000;i++)
        {
            int p = random.Next(16), at = Boundary+(p-8)*W, op = random.Next(4);
            int next = random.Next(-999,1000);
            for (int j=0;j<3;j++)
            {
                var c = contexts[j];
                if (op==0)
                {
                    var status = c.TryReserve(at,1,ReadWrite,false,out var extent);
                    Assert.AreEqual(live[p]?ObjectBusy:Success,status);
                    if (!live[p]) receipts[j,p] = extent;
                }
                else if (op==1)
                {
                    Assert.AreEqual(live[p]?Success:InvalidHandle,c.TryRelease(receipts[j,p]));
                }
                else if (op==2) Assert.AreEqual(live[p]?Success:UnmappedAddress,c.TryWrite(at,next));
                else
                {
                    Assert.AreEqual(live[p]?Success:UnmappedAddress,c.TryRead(at,out long got));
                    Assert.AreEqual(values[p],got);
                }
            }
            if (op==0) live[p] = true;
            if (op==1) { live[p]=resident[p]=false; values[p]=0; }
            if (op==2 && live[p]) { resident[p]=true; values[p]=next; }
            foreach (var k in kernels)
            {
                Assert.AreEqual(live.Count(x => x),k.CommittedPages);
                Assert.AreEqual(resident.Count(x => x),k.ResidentPages);
                if (i%100==0) k.ValidateInvariants();
            }
        }
        for (int i=0;i<3;i++)
        {
            kernels[i].Exit(1,contexts[i]);
            kernels[i].ValidateInvariants();
        }
    }
    /// <summary>Verifies admission failure rolls back code and retry reuses scrubbed backing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AdmissionFailureRollsBackCodeAndRetryReusesScrubbedBacking()
    {
        var k = new M1MemoryKernel(2*W,M1PageMode.Modeled,true);
        k.Frames.FailAfter(1);
        Assert.AreEqual(MemoryLimitExceeded,k.TryLoad(1,M1StackLoaderTests.Image(W+1),out _));
        Assert.AreEqual((0,0,0L),(k.CommittedPages,k.ResidentPages,k.Backings!.Store.Usage.ActiveWords));
        var c = M1StackLoaderTests.Load(k,W+1);
        k.Exit(1,c);
        var fresh = k.Create(1);
        Ok(fresh.TryReserve(0,2,ReadWrite,false,out _));
        Ok(fresh.TryWrite(1,0));
        Read(fresh,0,0);
        Read(fresh,W,0);
        Assert.AreEqual(1,k.ResidentPages);
        k.ValidateInvariants();
    }
}
